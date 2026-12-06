namespace Sinophone.Data;

/// <summary>
/// Root object of a generated <c>Sinophone.&lt;language&gt;.json.gz</c> artifact.
/// </summary>
/// <remarks>
/// Layout: <c>Sheets[sheetName][rowId][fieldName] = string[]</c>.
/// Row keys are row ids as strings. Field names mirror Lumina's row property names.
/// Empty slots are preserved as empty strings so indices stay aligned with the English sheet.
/// <para>
/// <c>Scripts</c> holds dialogue that has no Lumina row, keyed by the dump's text key.
/// The English text travels with the artifact because the game has no sheet to read it from.
/// </para>
/// </remarks>
public sealed class TranslationArtifact
{
    /// <summary>
    /// Artifact layout version. Version 2 adds the sheet and row id to each script entry; version 1
    /// is still accepted because the published data release has not been rebuilt yet.
    /// </summary>
    public int FormatVersion { get; set; } = 2;

    /// <summary>Human readable language tag, e.g. <c>CN</c> or <c>TC</c>.</summary>
    public string Language { get; set; } = string.Empty;

    public string GeneratedAt { get; set; } = string.Empty;

    public string GameVersion { get; set; } = string.Empty;

    public Dictionary<string, Dictionary<string, Dictionary<string, string[]>>> Sheets { get; set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Lines from the game's script dumps, keyed by text key, for example
    /// <c>TEXT_REGSEAAETHEGUID_00051_SUNDHIMAL_000_1</c>.
    /// </summary>
    public Dictionary<string, ScriptEntry> Scripts { get; set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Chinese <c>Addon</c> rows converted to macro strings, keyed by row id. The
    /// plugin evaluates one with the values the game passed instead of filling
    /// <c>IntegerParameter</c> by string replacement.
    /// </summary>
    public Dictionary<string, string> AddonTemplates { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>One line from a script dump, in both the game's language and the translated one.</summary>
public sealed class ScriptEntry
{
    /// <summary>The sheet the dump line came from, such as <c>custom/000/Test_00001</c>.</summary>
    public string Sheet { get; set; } = string.Empty;

    /// <summary>
    /// The row id the game's Lua text map uses for this line. Zero in an artifact
    /// built before the dumps carried it.
    /// </summary>
    public uint RowId { get; set; }

    /// <summary>The English text the game shows. This is the lookup key.</summary>
    public string English { get; set; } = string.Empty;

    /// <summary>All English branch strings extracted from a live SeString, when more than one exists.</summary>
    public string[]? EnglishVariants { get; set; }

    /// <summary>Match template built from dynamic spans (conditionals, placeholders) in the live script SeString.</summary>
    public string? Template { get; set; }

    /// <summary>The translated text to draw in the overlay.</summary>
    public string Text { get; set; } = string.Empty;
}
