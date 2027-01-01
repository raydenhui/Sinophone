using Dalamud.Game.Text;
using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Pure gating, channel-safety, and timestamp rules for compatible-native (<c>InGameText</c>)
/// display-side <c>ChatLogPanel_0..3</c> translation.
/// </summary>
internal static class ChatLogTextPolicy
{
    public static readonly IReadOnlyList<string> PanelAddonNames =
    [
        "ChatLogPanel_0",
        "ChatLogPanel_1",
        "ChatLogPanel_2",
        "ChatLogPanel_3",
    ];

    /// <summary>
    /// True when <c>ChatLog</c> is active in compatible-native (<c>InGameText</c>) mode and not
    /// claimed by a serving <c>NativePage</c> route.
    /// </summary>
    public static bool IsChatLogInGameText(Configuration configuration)
        => configuration.Enabled
           && NativeUiPolicy.IsInGameText(configuration, TranslationSurface.ChatLog);

    /// <summary>
    /// True when <c>ChatLog</c> is configured for compatible-native (<c>InGameText</c>) mode,
    /// including while temporarily paused by quick-toggle so incoming lines stay cached for resume.
    /// </summary>
    public static bool ShouldObserveChatLog(Configuration configuration)
        => configuration.Enabled
           && NativeUiPolicy.ModeForIgnoringQuickToggle(configuration, TranslationSurface.ChatLog) == DisplayMode.InGameText;

    /// <summary>
    /// True for any player-authored, GM, or echo/debug chat channel that must NEVER be translated.
    /// </summary>
    public static bool IsExcludedChannel(XivChatType kind)
        => kind is XivChatType.None
            or XivChatType.Debug
            or XivChatType.Say
            or XivChatType.Shout
            or XivChatType.Yell
            or XivChatType.TellIncoming
            or XivChatType.TellOutgoing
            or XivChatType.Party
            or XivChatType.CrossParty
            or XivChatType.Alliance
            or XivChatType.FreeCompany
            or XivChatType.FreeCompanyAnnouncement
            or XivChatType.Ls1
            or XivChatType.Ls2
            or XivChatType.Ls3
            or XivChatType.Ls4
            or XivChatType.Ls5
            or XivChatType.Ls6
            or XivChatType.Ls7
            or XivChatType.Ls8
            or XivChatType.CrossLinkShell1
            or XivChatType.CrossLinkShell2
            or XivChatType.CrossLinkShell3
            or XivChatType.CrossLinkShell4
            or XivChatType.CrossLinkShell5
            or XivChatType.CrossLinkShell6
            or XivChatType.CrossLinkShell7
            or XivChatType.CrossLinkShell8
            or XivChatType.NoviceNetwork
            or XivChatType.CustomEmote
            or XivChatType.PvPTeam
            or XivChatType.PvpTeamAnnouncement
            or XivChatType.Echo
            or XivChatType.GmTell
            or XivChatType.GmSay
            or XivChatType.GmShout
            or XivChatType.GmYell
            or XivChatType.GmParty
            or XivChatType.GmFreeCompany
            or XivChatType.GmLinkshell1
            or XivChatType.GmLinkshell2
            or XivChatType.GmLinkshell3
            or XivChatType.GmLinkshell4
            or XivChatType.GmLinkshell5
            or XivChatType.GmLinkshell6
            or XivChatType.GmLinkshell7
            or XivChatType.GmLinkshell8
            or XivChatType.GmNoviceNetwork;

    /// <summary>True when a chat channel carries game-generated system/NPC/log text safe to index.</summary>
    public static bool IsTranslatableChannel(XivChatType kind)
        => !IsExcludedChannel(kind);

    /// <summary>
    /// Splits a leading chat timestamp prefix (e.g. <c>[12:34] </c>, <c>[12:34:56] </c>,
    /// <c>[1:23 AM] </c>, <c>[12:34 PM] </c>) from <paramref name="line"/> while preserving the
    /// exact prefix bytes/characters verbatim.
    /// </summary>
    public static bool SplitTimestampPrefix(string line, out string prefix, out string body)
    {
        prefix = string.Empty;
        body = line;

        if (string.IsNullOrEmpty(line) || line[0] != '[')
            return false;

        var close = line.IndexOf(']', 1);
        if (close <= 1 || close > 14)
            return false;

        var inner = line.AsSpan(1, close - 1);
        if (!IsClockTimestamp(inner))
            return false;

        var splitAt = close + 1;
        while (splitAt < line.Length && (line[splitAt] == ' ' || line[splitAt] == '\u3000'))
            splitAt++;

        prefix = line[..splitAt];
        body = line[splitAt..];
        return true;
    }

    /// <summary>Normalizes a rendered chat line for ring-buffer and static lookup keys.</summary>
    public static string NormalizeLineKey(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return string.Empty;

        if (line.AsSpan().IndexOfAny('\u00A0', '\r') < 0)
            return line.Trim();

        var normalized = line.Contains('\u00A0') ? line.Replace('\u00A0', ' ') : line;
        return normalized.Replace("\r\n", "\n", StringComparison.Ordinal)
                         .Replace('\r', '\n')
                         .Trim();
    }

    private static bool IsClockTimestamp(ReadOnlySpan<char> span)
    {
        // Strip optional trailing " AM" / " PM" / " a.m." / " p.m."
        var trimmed = span.Trim();
        if (trimmed.EndsWith("AM", StringComparison.OrdinalIgnoreCase)
            || trimmed.EndsWith("PM", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^2].TrimEnd();
        }
        else if (trimmed.EndsWith("a.m.", StringComparison.OrdinalIgnoreCase)
                 || trimmed.EndsWith("p.m.", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^4].TrimEnd();
        }

        // Expect H:MM, HH:MM, H:MM:SS, or HH:MM:SS
        var firstColon = trimmed.IndexOf(':');
        if (firstColon is < 1 or > 2)
            return false;

        if (!IsAllDigits(trimmed[..firstColon]))
            return false;

        var afterFirst = trimmed[(firstColon + 1)..];
        var secondColon = afterFirst.IndexOf(':');
        if (secondColon < 0)
            return afterFirst.Length == 2 && IsAllDigits(afterFirst);

        if (secondColon != 2 || !IsAllDigits(afterFirst[..2]))
            return false;

        var seconds = afterFirst[3..];
        return seconds.Length == 2 && IsAllDigits(seconds);
    }

    private static bool IsAllDigits(ReadOnlySpan<char> span)
    {
        if (span.IsEmpty)
            return false;

        for (var i = 0; i < span.Length; i++)
        {
            if (span[i] is < '0' or > '9')
                return false;
        }

        return true;
    }
}
