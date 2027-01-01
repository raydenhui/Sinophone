using System.Text;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Native;

namespace Sinophone.NativeUi;

/// <summary>
/// Inspects and compacts SeString descriptions while preserving color/edge macro envelopes verbatim.
/// </summary>
public static class SeStringCompact
{
    private static readonly byte[] FullWidthSpaceUtf8 = Encoding.UTF8.GetBytes("　");

    public static bool HasDynamicMacro(ReadOnlySpan<byte> utf8Bytes)
    {
        var span = TrimTrailingNull(utf8Bytes);
        if (span.IsEmpty || !NativeSeString.TryValidate(span, out _))
            return false;

        foreach (var payload in new ReadOnlySeStringSpan(span))
        {
            if (payload.Type != ReadOnlySePayloadType.Macro)
                continue;

            if (!IsBenignStaticCompactMacro(payload.MacroCode))
                return true;
        }

        return false;
    }

    private static bool IsBenignStaticCompactMacro(MacroCode code)
        => RawLookupHelpers.IsBenignFormattingMacro(code, allowNewLine: true)
           || code is MacroCode.Icon
               or MacroCode.Icon2
               or MacroCode.Ruby
               or MacroCode.Scale;

    public static bool HasIfMacro(ReadOnlySpan<byte> utf8Bytes)
    {
        var span = TrimTrailingNull(utf8Bytes);
        if (span.IsEmpty || !NativeSeString.TryValidate(span, out _))
            return false;

        foreach (var payload in new ReadOnlySeStringSpan(span))
        {
            if (payload.Type == ReadOnlySePayloadType.Macro && payload.MacroCode == MacroCode.If)
                return true;
        }

        return false;
    }

    public static bool HasIfOrSwitchMacro(ReadOnlySpan<byte> utf8Bytes)
    {
        var span = TrimTrailingNull(utf8Bytes);
        if (span.IsEmpty || !NativeSeString.TryValidate(span, out _))
            return false;

        foreach (var payload in new ReadOnlySeStringSpan(span))
        {
            if (payload.Type == ReadOnlySePayloadType.Macro
                && payload.MacroCode is MacroCode.If or MacroCode.Switch)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Collapses line breaks (<see cref="MacroCode.NewLine"/> and literal CR/LF) into full-width spaces
    /// while keeping all other SeString macro payloads intact. Always returns a null-terminated buffer.
    /// </summary>
    public static byte[] CollapseNewLines(ReadOnlySpan<byte> utf8Bytes)
    {
        var span = TrimTrailingNull(utf8Bytes);
        if (span.IsEmpty)
            return [0];

        if (!NativeSeString.TryValidate(span, out _))
        {
            var plain = Encoding.UTF8.GetString(span)
                .Replace("\r\n", "　", StringComparison.Ordinal)
                .Replace("\r", "　", StringComparison.Ordinal)
                .Replace("\n", "　", StringComparison.Ordinal);
            var count = Encoding.UTF8.GetByteCount(plain);
            var buf = new byte[count + 1];
            Encoding.UTF8.GetBytes(plain, buf);
            return buf;
        }

        var output = new List<byte>(span.Length + 16);
        Span<byte> envelopeBuf = stackalloc byte[256];
        Span<byte> textBuf = stackalloc byte[512];
        foreach (var payload in new ReadOnlySeStringSpan(span))
        {
            if (payload.Type == ReadOnlySePayloadType.Macro)
            {
                if (payload.MacroCode == MacroCode.NewLine)
                {
                    AppendSeparatorIfNeeded(output);
                }
                else
                {
                    var envLen = payload.EnvelopeByteLength;
                    var dest = envLen <= envelopeBuf.Length ? envelopeBuf : new byte[envLen];
                    var written = payload.WriteEnvelopeTo(dest);
                    for (var i = 0; i < written; i++)
                        output.Add(dest[i]);
                }

                continue;
            }

            if (payload.Type == ReadOnlySePayloadType.Text && !payload.Body.IsEmpty)
            {
                if (payload.Body.IndexOfAny((byte)'\r', (byte)'\n') < 0)
                {
                    foreach (var b in payload.Body)
                        output.Add(b);
                    continue;
                }

                var text = Encoding.UTF8.GetString(payload.Body)
                    .Replace("\r\n", "　", StringComparison.Ordinal)
                    .Replace("\r", "　", StringComparison.Ordinal)
                    .Replace("\n", "　", StringComparison.Ordinal);

                var byteLen = Encoding.UTF8.GetByteCount(text);
                var dest = byteLen <= textBuf.Length ? textBuf : new byte[byteLen];
                Encoding.UTF8.GetBytes(text, dest);
                for (var i = 0; i < byteLen; i++)
                    output.Add(dest[i]);
            }
        }

        output.Add(0);
        return output.ToArray();
    }

    private static ReadOnlySpan<byte> TrimTrailingNull(ReadOnlySpan<byte> bytes)
        => bytes.Length > 0 && bytes[^1] == 0 ? bytes[..^1] : bytes;

    private static void AppendSeparatorIfNeeded(List<byte> output)
    {
        if (output.Count == 0)
            return;

        if (output.Count >= FullWidthSpaceUtf8.Length)
        {
            var start = output.Count - FullWidthSpaceUtf8.Length;
            if (output[start] == FullWidthSpaceUtf8[0]
                && output[start + 1] == FullWidthSpaceUtf8[1]
                && output[start + 2] == FullWidthSpaceUtf8[2])
            {
                return;
            }
        }

        output.AddRange(FullWidthSpaceUtf8);
    }
}
