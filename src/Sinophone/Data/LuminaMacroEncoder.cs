using Lumina.Text;
using Lumina.Text.Parse;
using Sinophone.Native;

namespace Sinophone.Data;

/// <summary>
/// Turns datamining text with macros into SeString bytes.
/// </summary>
/// <remarks>
/// The datamining dumps use SaintCoinach notation, which Lumina does not parse directly.
/// <see cref="NativeMacroText"/> converts it to Lumina's macro string, and Lumina's builder
/// writes the payload bytes. Plain text and <c>&lt;hex:...&gt;</c> cells take the shorter path.
/// A macro the converter does not know stays English.
/// </remarks>
public static class LuminaMacroEncoder
{
    public static bool TryEncode(
        string text,
        out byte[] bytes,
        out NativeTextEncodeError error)
    {
        if (NativeTextEncoder.TryEncode(text, out bytes, out error))
            return true;

        if (error != NativeTextEncodeError.UnsupportedMacro)
            return false;

        if (!NativeMacroText.TryConvertToLumina(text, out var macroString))
            return false;

        try
        {
            var builder = new SeStringBuilder();
            builder.AppendMacroString(macroString, default(MacroStringParseOptions));
            var data = builder.ToArray();

            if (Array.IndexOf(data, (byte)0) >= 0
                || !NativeSeString.TryValidate(data, out _))
            {
                bytes = [];
                error = NativeTextEncodeError.InvalidPayload;
                return false;
            }

            bytes = data;
            error = NativeTextEncodeError.None;
            return true;
        }
        catch (Exception)
        {
            bytes = [];
            error = NativeTextEncodeError.InvalidPayload;
            return false;
        }
    }
}
