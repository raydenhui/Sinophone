using System.Text;

namespace Sinophone.Native;

/// <summary>Why a CSV cell was not turned into page bytes.</summary>
public delegate bool NativeTextEncodeDelegate(string text, out byte[] bytes, out NativeTextEncodeError error);

public enum NativeTextEncodeError
{
    None,

    /// <summary>The cell uses a textual macro such as <c>&lt;If(...)&gt;</c>.</summary>
    UnsupportedMacro,

    /// <summary>A <c>&lt;hex:...&gt;</c> tag is not an even run of hex digits.</summary>
    InvalidHex,

    /// <summary>A string cannot hold a NUL byte.</summary>
    EmbeddedNull,

    /// <summary>The decoded payload is not a well-formed SeString.</summary>
    InvalidPayload,
}

/// <summary>
/// Turns a datamining CSV string into the bytes stored in an EXD string pool.
/// </summary>
/// <remarks>
/// Phase A understands plain text and <c>&lt;hex:...&gt;</c> payloads. A textual macro is
/// skipped, not guessed. A wrong macro encoding would break the game's string walker, while a
/// skipped cell only leaves the game's English in place.
/// </remarks>
public static class NativeTextEncoder
{
    public static bool TryEncode(
        string? text,
        out byte[] bytes,
        out NativeTextEncodeError error)
    {
        bytes = [];
        error = NativeTextEncodeError.None;

        if (string.IsNullOrEmpty(text) || text.Trim() == "0")
            return true;

        var output = new List<byte>(text.Length);

        var position = 0;
        while (position < text.Length)
        {
            var open = text.IndexOf('<', position);
            if (open < 0)
            {
                output.AddRange(Encoding.UTF8.GetBytes(text[position..]));
                break;
            }

            if (!text.AsSpan(open).StartsWith("<hex:", StringComparison.OrdinalIgnoreCase))
            {
                error = NativeTextEncodeError.UnsupportedMacro;
                return false;
            }

            if (open > position)
                output.AddRange(Encoding.UTF8.GetBytes(text[position..open]));

            var close = text.IndexOf('>', open + 5);
            if (close < 0)
            {
                error = NativeTextEncodeError.UnsupportedMacro;
                return false;
            }

            var hex = text[(open + 5)..close];
            if (hex.Length == 0 || hex.Length % 2 != 0 || !IsHex(hex))
            {
                error = NativeTextEncodeError.InvalidHex;
                return false;
            }

            output.AddRange(Convert.FromHexString(hex));
            position = close + 1;
        }

        var data = output.ToArray();

        if (Array.IndexOf(data, (byte)0) >= 0)
        {
            error = NativeTextEncodeError.EmbeddedNull;
            return false;
        }

        if (!NativeSeString.TryValidate(data, out _))
        {
            error = NativeTextEncodeError.InvalidPayload;
            return false;
        }

        bytes = data;
        return true;
    }

    /// <summary>
    /// True when this phase can validate the cell, even if the bytes are made at page-build
    /// time. A textual macro is accepted when the converter can turn it into a Lumina macro
    /// string; the page encoder then builds the payload.
    /// </summary>
    public static bool CanEncodeAtRuntime(string? text, out NativeTextEncodeError error)
    {
        if (TryEncode(text, out _, out error))
            return true;

        if (error == NativeTextEncodeError.UnsupportedMacro
            && NativeMacroText.TryConvertToLumina(text ?? string.Empty, out _))
        {
            error = NativeTextEncodeError.None;
            return true;
        }

        return false;
    }

    private static bool IsHex(ReadOnlySpan<char> value)
    {
        foreach (var c in value)
        {
            if (!char.IsAsciiHexDigit(c))
                return false;
        }

        return true;
    }
}
