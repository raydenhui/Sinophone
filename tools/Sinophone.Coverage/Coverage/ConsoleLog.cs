using System.Globalization;
using System.Text.RegularExpressions;
using Dalamud.Plugin.Services;
using Serilog;
using Serilog.Events;

namespace Sinophone.Coverage;

/// <summary>
/// Prints the store's warnings and errors. Debug and info are dropped: the coverage run reads
/// thousands of lines and the store logs one per sheet.
/// </summary>
internal sealed partial class ConsoleLog : IPluginLog
{
    [GeneratedRegex(@"\{[^}]+\}", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderPattern();

    public ILogger Logger { get; } = Serilog.Core.Logger.None;

    public LogEventLevel MinimumLogLevel { get; set; } = LogEventLevel.Warning;

    public void Fatal(string messageTemplate, params object[] values) => Print(LogEventLevel.Fatal, messageTemplate, values);
    public void Fatal(Exception? exception, string messageTemplate, params object[] values) => Print(LogEventLevel.Fatal, messageTemplate, values, exception);
    public void Error(string messageTemplate, params object[] values) => Print(LogEventLevel.Error, messageTemplate, values);
    public void Error(Exception? exception, string messageTemplate, params object[] values) => Print(LogEventLevel.Error, messageTemplate, values, exception);
    public void Warning(string messageTemplate, params object[] values) => Print(LogEventLevel.Warning, messageTemplate, values);
    public void Warning(Exception? exception, string messageTemplate, params object[] values) => Print(LogEventLevel.Warning, messageTemplate, values, exception);
    public void Information(string messageTemplate, params object[] values) { }
    public void Information(Exception? exception, string messageTemplate, params object[] values) { }
    public void Info(string messageTemplate, params object[] values) { }
    public void Info(Exception? exception, string messageTemplate, params object[] values) { }
    public void Debug(string messageTemplate, params object[] values) { }
    public void Debug(Exception? exception, string messageTemplate, params object[] values) { }
    public void Verbose(string messageTemplate, params object[] values) { }
    public void Verbose(Exception? exception, string messageTemplate, params object[] values) { }
    public void Write(LogEventLevel level, Exception? exception, string messageTemplate, params object[] values)
        => Print(level, messageTemplate, values, exception);

    internal static string Format(string template, object[] values)
    {
        if (values.Length == 0)
            return template;

        var index = 0;
        return PlaceholderPattern().Replace(template, match =>
            index < values.Length
                ? Convert.ToString(values[index++], CultureInfo.InvariantCulture) ?? string.Empty
                : match.Value);
    }

    private static void Print(LogEventLevel level, string template, object[] values, Exception? exception = null)
    {
        var message = Format(template, values);
        Console.Error.WriteLine($"{level,-7} {message}{(exception is null ? "" : $" ({exception.Message})")}");
    }
}
