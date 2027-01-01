namespace Sinophone.Data;

/// <summary>
/// The four porter services a <c>ChocoboTaxiStand</c> script can describe. The dump keys carry
/// the service number in their first five digits, and the stand's speaker title names the service
/// in English, Japanese, German, or French. Some help lines are word-for-word the same across two
/// services, so the title is the only thing that says which Chinese line the game showed.
/// </summary>
internal static class ChocoboTaxiService
{
    internal const string ScriptPrefix = "TEXT_CHOCOBOTAXISTAND_";

    /// <summary>The service number in a dump key, or null when the key is not a stand line.</summary>
    internal static uint? FamilyOfScriptKey(string? scriptKey)
    {
        if (scriptKey is null || !scriptKey.StartsWith(ScriptPrefix, StringComparison.Ordinal))
            return null;

        var digits = scriptKey.AsSpan(ScriptPrefix.Length);
        if (digits.Length < 5 || !uint.TryParse(digits[..5], out var family))
            return null;

        return family;
    }

    /// <summary>
    /// The service the stand's speaker title names (EN, JA, DE, or FR), or null when the title
    /// names none of them.
    /// </summary>
    internal static uint? FamilyOfSpeaker(string? speakerName)
    {
        if (string.IsNullOrWhiteSpace(speakerName))
            return null;

        if (speakerName.Contains("chocobo", StringComparison.OrdinalIgnoreCase)
            || speakerName.Contains("チョコボ", StringComparison.Ordinal))
        {
            return 0;
        }

        if (speakerName.Contains("falcon", StringComparison.OrdinalIgnoreCase)
            || speakerName.Contains("kojin", StringComparison.OrdinalIgnoreCase)
            || speakerName.Contains("falke", StringComparison.OrdinalIgnoreCase)
            || speakerName.Contains("faucon", StringComparison.OrdinalIgnoreCase)
            || speakerName.Contains("ファルコン", StringComparison.Ordinal)
            || speakerName.Contains("コウジン", StringComparison.Ordinal))
        {
            return 100;
        }

        if (speakerName.Contains("amaro", StringComparison.OrdinalIgnoreCase)
            || speakerName.Contains("アマロ", StringComparison.Ordinal))
        {
            return 200;
        }

        if (speakerName.Contains("alpaca", StringComparison.OrdinalIgnoreCase)
            || speakerName.Contains("alpaka", StringComparison.OrdinalIgnoreCase)
            || speakerName.Contains("alpaga", StringComparison.OrdinalIgnoreCase)
            || speakerName.Contains("アルパカ", StringComparison.Ordinal))
        {
            return 300;
        }

        return null;
    }

    /// <summary>True when the dump key names the given service.</summary>
    internal static bool IsScriptKey(string scriptKey)
        => scriptKey.StartsWith(ScriptPrefix, StringComparison.Ordinal);

    /// <summary>True when one of the candidate keys names the given service.</summary>
    internal static bool HoldsFamily(string[] keys, uint family)
    {
        var prefix = $"{ScriptPrefix}{family:00000}_";
        return Array.Exists(keys, key => key.StartsWith(prefix, StringComparison.Ordinal));
    }
}
