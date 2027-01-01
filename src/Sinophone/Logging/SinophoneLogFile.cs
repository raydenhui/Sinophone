using System.Globalization;
using System.Threading.Channels;

namespace Sinophone;

/// <summary>
/// A dev-build file log owned by Sinophone. Other plugins never write here.
/// </summary>
/// <remarks>
/// Messages are queued on a background channel, so a game callback never waits for disk I/O.
/// The file is separate from Dalamud's own log, so a manual test can read one session without
/// other plugins' lines mixed in.
/// </remarks>
internal static class SinophoneLogFile
{
    private static readonly object Gate = new();

    private static Channel<LogEntry>? _channel;
    private static Task? _writerTask;
    private static string _path = string.Empty;

    public static string Path
    {
        get
        {
            lock (Gate)
                return _path;
        }
    }

    public static bool IsEnabled => Volatile.Read(ref _channel) is not null;

    /// <summary>Starts a session log and returns its path. Call only in a dev build.</summary>
    public static string Start(string directory, string header)
    {
        lock (Gate)
        {
            StopLocked();

            Directory.CreateDirectory(directory);
            _path = System.IO.Path.Combine(directory, $"sinophone-{DateTime.Now:yyyyMMdd-HHmmss}.log");
            var writer = new StreamWriter(_path, append: false) { AutoFlush = false };
            var channel = Channel.CreateBounded<LogEntry>(new BoundedChannelOptions(4096)
            {
                FullMode = BoundedChannelFullMode.DropWrite,
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false,
            });
            Volatile.Write(ref _channel, channel);
            // Run the single session writer on a dedicated thread so ThreadPool pressure never
            // delays flushing or leaves the log file handle open across Stop().
            _writerTask = Task.Factory.StartNew(
                () =>
                {
                    try
                    {
                        writer.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [SYSTEM] {header}");
                        writer.Flush();
                        while (channel.Reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
                        {
                            while (channel.Reader.TryRead(out var entry))
                                writer.WriteLine(entry.Format());
                            writer.Flush();
                        }
                    }
                    finally
                    {
                        try
                        {
                            writer.Flush();
                        }
                        finally
                        {
                            writer.Dispose();
                        }
                    }
                },
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);

            return _path;
        }
    }

    public static void Write(LogCategory category, string level, string template, object[] values)
        => Write(category, level, template, values, null);

    public static void Write(
        LogCategory category,
        string level,
        string template,
        object[] values,
        Exception? exception)
    {
        var channel = Volatile.Read(ref _channel);
        if (channel is null)
            return;

        var message = Format(template, values);
        if (exception is not null)
            message += $" | {exception}";

        channel.Writer.TryWrite(new LogEntry(DateTime.Now, category, level, message));
    }

    /// <summary>Stops the writer and waits for queued messages. Safe to call twice.</summary>
    public static void Stop()
    {
        lock (Gate)
            StopLocked();
    }

    internal static string Format(string template, object[] values)
    {
        if (values.Length == 0 || !template.Contains('{'))
            return template;

        var span = template.AsSpan();
        var builder = new StringBuilder(template.Length + values.Length * 8);
        var position = 0;
        var valueIndex = 0;

        while (position < span.Length)
        {
            var open = span[position..].IndexOf('{');
            if (open < 0)
            {
                builder.Append(span[position..]);
                break;
            }

            builder.Append(span.Slice(position, open));
            position += open;

            var closeRel = span[(position + 1)..].IndexOf('}');
            if (closeRel < 0)
            {
                builder.Append(span[position..]);
                break;
            }

            var tokenSpan = span.Slice(position, closeRel + 2);
            var inner = span.Slice(position + 1, closeRel);
            if (inner.IsEmpty || valueIndex >= values.Length)
            {
                builder.Append(tokenSpan);
            }
            else
            {
                var value = values[valueIndex++];
                var colon = inner.IndexOf(':');
                if (colon >= 0 && value is IFormattable formattable)
                {
                    var fmt = inner[(colon + 1)..].ToString();
                    builder.Append(formattable.ToString(fmt, CultureInfo.InvariantCulture));
                }
                else if (value is IFormattable invariantValue)
                {
                    builder.Append(invariantValue.ToString(null, CultureInfo.InvariantCulture));
                }
                else
                {
                    builder.Append(value?.ToString() ?? string.Empty);
                }
            }

            position += closeRel + 2;
        }

        return builder.ToString();
    }

    private static void StopLocked()
    {
        var channel = Interlocked.Exchange(ref _channel, null);
        var task = _writerTask;
        _writerTask = null;

        if (channel is null)
            return;

        channel.Writer.TryComplete();
        try
        {
            task?.Wait(TimeSpan.FromSeconds(5));
        }
        catch (AggregateException)
        {
            // A failed log write must never take down the plugin.
        }
    }

    private readonly record struct LogEntry(DateTime Timestamp, LogCategory Category, string Level, string Message)
    {
        public string Format()
            => $"[{Timestamp:yyyy-MM-dd HH:mm:ss.fff}] [{Category}] [{Level}] {Message}";
    }
}
