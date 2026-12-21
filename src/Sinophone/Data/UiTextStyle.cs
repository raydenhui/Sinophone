using System.Globalization;
using System.Text.RegularExpressions;

namespace Sinophone.Data;

/// <summary>
/// Foreground and glow colors carried by UIForeground / UIGlow markup. The game
/// applies these to the native text node; the plain displayed string does not keep
/// the tags.
/// </summary>
public readonly partial record struct UiTextStyle(ushort? ForegroundKey, ushort? GlowKey)
{
    [GeneratedRegex(@"<UIForeground>([0-9A-Fa-f]{4,8})</UIForeground>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ForegroundPattern();

    [GeneratedRegex(@"<UIGlow>([0-9A-Fa-f]{4,8})</UIGlow>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex GlowPattern();

    public static bool TryParse(string? text, out UiTextStyle style)
    {
        style = default;

        if (string.IsNullOrEmpty(text)
            || text.IndexOf("<UI", StringComparison.OrdinalIgnoreCase) < 0)
        {
            return false;
        }

        var foreground = ForegroundPattern().Match(text);
        var glow = GlowPattern().Match(text);

        ushort? foregroundKey = foreground.Success
            ? (ushort)(uint.Parse(foreground.Groups[1].ValueSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture) & 0xFFFF)
            : null;
        ushort? glowKey = glow.Success
            ? (ushort)(uint.Parse(glow.Groups[1].ValueSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture) & 0xFFFF)
            : null;

        if (foregroundKey is null && glowKey is null)
            return false;

        style = new UiTextStyle(foregroundKey, glowKey);
        return true;
    }
}
