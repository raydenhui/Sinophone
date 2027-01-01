using Sinophone.Diagnostics;

namespace Sinophone.Data;

/// <summary>
/// Loads a generated translation artifact and resolves it against the live Lumina
/// sheets so English text read from the game can be mapped to Chinese text.
/// </summary>
/// <remarks>
/// Both variants are merged into a single lookup when fallback is enabled: the
/// configured variant is indexed first and always wins, and the other variant only
/// fills keys the primary variant does not cover.
/// </remarks>
public sealed partial class TranslationStore
{
    /// <summary>
    /// Version of the index this class builds. The index cache is keyed on it, so bump it when
    /// the entries change: a new sheet or field in <see cref="SheetCatalog"/>, a change to
    /// <see cref="MacroNormalizer.NormalizeKey"/>, the Addon templates, or the script indexes.
    /// </summary>
    /// <remarks>
    /// The assembly identity is deliberately not part of the key. It changes on every build, which
    /// threw the cache away after every plugin update and every dev reload, and a full reindex
    /// costs about 20 seconds.
    /// </remarks>
    public const int IndexFormatVersion = 25;

    /// <summary>
    /// Name sheets indexed specifically for selection options and Addon <c>&lt;Sheet(...)&gt;</c>
    /// macros. Kept out of the shared speaker/item <see cref="TryGetName"/> table so quests,
    /// places, and FC authorities never pollute nameplates or dialogue speakers and never lose
    /// collisions to BNpcName/Item entries (e.g. PlaceName "Mist" vs BNpcName "Mist").
    /// </summary>
    private static readonly string[] SelectionEntityNameSheets =
    [
        "PlaceName",
        "ContentFinderCondition",
        "Quest",
        "ClassJob",
        "GrandCompany",
        "FCAuthority",
        "GcArmyExpedition",
    ];

    private static readonly HashSet<string> SelectionEntityNameSheetSet =
        new(SelectionEntityNameSheets, StringComparer.Ordinal);

    [GeneratedRegex(@"<Sheet\(([^,]+),(\d+),\d+\)\s*/>", RegexOptions.CultureInvariant)]
    private static partial Regex SheetMacroPattern();

    private static bool IsSelectionEntityNameSheet(string sheet)
        => SelectionEntityNameSheetSet.Contains(sheet);

    private readonly DialogueTextIndex _dialogue = new();
    private readonly NameIndex _names = new();
    private readonly AddonIndex _addon = new();
    private readonly ScriptIndex _scripts = new();
    private readonly Dictionary<string, UiTextStyle> _styleLookup = new(StringComparer.Ordinal);

    /// <summary>
    /// Translations keyed by the sheet row the game says it is showing. This is the
    /// id-first path: it resolves a line even when the same English text appears in
    /// several rows. A sheet row is not a name and not a script line, so it stays here
    /// rather than in one of the indexes.
    /// </summary>
    private readonly Dictionary<(string Sheet, uint RowId, string Field), string[]> _rowLookup = new();

    private readonly Dictionary<(string Sheet, string Field), ISheetDescriptor> _descriptorByKey = new();

    private readonly Func<string, string> _displayResolver;

    /// <summary>
    /// The resolver used while indexing. The build can run on a worker task, so the
    /// plugin passes a copy that holds the player state read on the game thread.
    /// Lookups still use the live resolver.
    /// </summary>
    private readonly Func<string, string> _indexResolver;
    private readonly Func<string?>? _playerName;
    private readonly PluginLog _log;

    private TranslationStore(
        ChineseVariant primaryVariant,
        bool usedFallback,
        IReadOnlyList<ISheetDescriptor> descriptors,
        Func<string, string> displayResolver,
        Func<string, string>? indexResolver,
        Func<string?>? playerName,
        PluginLog log)
    {
        PrimaryVariant = primaryVariant;
        UsedFallback = usedFallback;
        _displayResolver = displayResolver;
        _indexResolver = indexResolver ?? displayResolver;
        _playerName = playerName;
        _log = log;

        foreach (var descriptor in descriptors)
            _descriptorByKey.TryAdd((descriptor.Name, descriptor.FieldName), descriptor);
    }

    /// <summary>The variant whose rows were indexed first.</summary>
    public ChineseVariant PrimaryVariant { get; }

    /// <summary>True when the other variant was merged in to cover missing keys.</summary>
    public bool UsedFallback { get; }

    public int TextEntryCount => _dialogue.Count;

    /// <summary>
    /// The English text of every sheet row, with the Chinese stored for it. Sorted, so a
    /// sample taken from it is the same on every run. The stored Chinese is the raw lookup
    /// value; the display may resolve conditionals or convert it. Used by the debug testing
    /// tab to sample lines, which then asks the store for the answer. The list is built per
    /// call, so a caller keeps the result instead of asking again.
    /// </summary>
    public IReadOnlyList<(string English, string Chinese)> SheetTextEntries => _dialogue.SheetEntries();

    public int NameEntryCount => _names.Count;

    /// <summary>Script-dump lines in the text lookup. Already counted in <see cref="TextEntryCount"/>.</summary>
    public int ScriptEntryCount => _dialogue.ScriptEntryCount;

    /// <summary>Script English keys that map to more than one Chinese line.</summary>
    internal int AmbiguousScriptKeyCount => _scripts.AmbiguousKeyCount;

    internal int AddonTemplateCount => _addon.TemplateCount;

    public bool TryGetDialogue(string? englishText, out string chineseText)
        => TryGetDialogue(englishText, default, null, out chineseText);

    /// <summary>
    /// Resolves one line, trying the game's ids before the English text. A missing
    /// id or an old artifact simply falls through to the text lookup, so every
    /// surface keeps the previous behaviour as a fallback.
    /// </summary>
    public bool TryGetDialogue(string? englishText, in DialogueContext context, out string chineseText)
        => TryGetDialogue(englishText, in context, null, out chineseText);

    /// <summary>
    /// Resolves one line, trying the game's ids before the English text.
    /// <paramref name="speakerName"/> is optional and only used to choose between
    /// script lines that share one English key, such as a generic "You bastard!".
    /// </summary>
    public bool TryGetDialogue(
        string? englishText,
        in DialogueContext context,
        string? speakerName,
        out string chineseText,
        FailureTrace? trace = null)
    {
        trace?.Step("lookup", "enter");

        if (TryGetDialogueById(englishText, context, out chineseText, trace))
            return true;

        chineseText = string.Empty;

        var key = MacroNormalizer.NormalizeKey(englishText);
        if (key.Length == 0)
        {
            trace?.Step("text", "empty");
            return false;
        }

        trace?.Input("normalized", key);

        if (TryLookupAmbiguousScript(key, speakerName, in context, out chineseText, trace))
            return true;

        if (_dialogue.TryGetExact(key, out var stored))
        {
            trace?.Step("text.exact", "hit");
            return TryResolveDisplay(stored, out chineseText);
        }

        trace?.Step("text.exact", "miss");

        // Second chances, only after a miss so the common line stays one hit. The
        // game fills in the player's name where the dumps have a placeholder, and
        // script lines from the English dump hold one gender's wording.
        if (TryLookupPlayerNamePlaceholder(key, in context, speakerName, out chineseText))
        {
            trace?.Step("text.playerName", "hit", approximate: true);
            return true;
        }

        trace?.Step("text.playerName", "miss");

        if (TryLookupScriptTemplate(key, out chineseText))
        {
            trace?.Step("text.scriptTemplate", "hit", approximate: true);
            return true;
        }

        trace?.Step("text.scriptTemplate", "miss");

        if (!TryLookupBranchNeutral(key, speakerName, out var match))
        {
            trace?.Step("text.branchNeutral", "miss");
            return false;
        }

        trace?.Step("text.branchNeutral", "hit", approximate: true);
        return TryResolveDisplay(match, out chineseText);
    }

    /// <summary>
    /// The cutscene number every script line that holds this English text belongs to, or 0
    /// when the line is not from exactly one cutscene. A selection dialog's options all come
    /// from the cutscene it sits in, so one option can name the scene for another.
    /// </summary>
    public bool TryGetCutsceneId(string? englishText, out uint cutsceneId)
    {
        cutsceneId = 0;

        var key = MacroNormalizer.NormalizeKey(englishText);
        if (key.Length == 0)
            return false;

        return _scripts.TryGetCutsceneId(key, out cutsceneId);
    }

    /// <summary>
    /// Whether the line has a chocobo stand greeting variant. Only such a line needs the stand's
    /// unlock state, so the event reader skips the game-state read for every other line.
    /// </summary>
    public bool HasChocoboTaxiStandVariant(string? englishText)
        => !string.IsNullOrWhiteSpace(englishText)
           && _scripts.HasChocoboTaxiStandVariant(MacroNormalizer.NormalizeKey(englishText));

    /// <summary>
    /// Answers a key that several script lines share. The script index picks a candidate by the
    /// speaker, the cutscene, the chocobo stand state, or the script family; the store resolves
    /// the chosen line for display.
    /// </summary>
    private bool TryLookupAmbiguousScript(
        string key,
        string? speakerName,
        in DialogueContext context,
        out string chineseText,
        FailureTrace? trace = null)
    {
        if (!_scripts.TryLookupAmbiguous(
                key,
                speakerName,
                in context,
                _dialogue.Contains(key),
                _log,
                trace,
                out var stored))
        {
            chineseText = string.Empty;
            return false;
        }

        return TryResolveDisplay(stored, out chineseText);
    }

    /// <summary>The cutscene number in a <c>VOICEMAN</c> dump key. Zero for any other key.</summary>
    internal static uint CutsceneIdOf(string? scriptKey) => ScriptIndex.CutsceneIdOf(scriptKey);

    /// <summary>The script a dump key belongs to, without the line suffix.</summary>
    internal static string ScriptFamilyOf(string? key) => ScriptIndex.ScriptFamilyOf(key);

    /// <summary>Collapses every word the English dump may have resolved to another branch.</summary>
    private static string CollapseBranchWords(string key) => DialogueTextIndex.CollapseBranchWords(key);

    /// <summary>The name the store was given, for a log line that has to explain a miss.</summary>
    private string DescribePlayerName()
    {
        var name = _playerName?.Invoke();
        return string.IsNullOrWhiteSpace(name) ? "<empty>" : name;
    }

    /// <summary>
    /// Candidate keys with the player's name replaced by the single <c>Player</c> placeholder used
    /// by <see cref="SeStringVariants"/>, or empty when no name is known or the key does not hold
    /// it. Keeps individual full/first/last replacements separate from the combined form so a short
    /// family name never corrupts unrelated words when only the full name appeared in the line.
    /// </summary>
    private IReadOnlyList<string> PlayerNamePlaceholderKeys(string key)
        => PlayerNamePlaceholderKeys(key, _playerName?.Invoke()?.Trim());

    private IReadOnlyList<string> PlayerNamePlaceholderKeys(string key, string? fullName)
    {
        if (string.IsNullOrEmpty(fullName)
            || !MacroNormalizer.TrySplitPlayerName(fullName, out var firstName, out var lastName))
        {
            return [];
        }

        List<string>? forms = null;

        void AddSingle(string name)
        {
            var replaced = MacroNormalizer.RestoreSinglePlayerNamePlaceholder(key, name);
            if (ReferenceEquals(replaced, key))
                return;

            forms ??= new List<string>(4);
            if (!forms.Contains(replaced))
                forms.Add(replaced);
        }

        AddSingle(fullName);
        if (!string.Equals(firstName, fullName, StringComparison.Ordinal))
            AddSingle(firstName);
        if (lastName is not null)
            AddSingle(lastName);

        if (!string.Equals(firstName, fullName, StringComparison.Ordinal))
        {
            var combined = RestoreCombinedPlayerName(
                key,
                fullName,
                firstName,
                lastName,
                MacroNormalizer.SinglePlayerNamePlaceholder);
            if (!ReferenceEquals(combined, key))
            {
                forms ??= new List<string>(4);
                if (!forms.Contains(combined))
                    forms.Add(combined);
            }
        }

        return forms is null ? [] : forms;
    }

    /// <summary>
    /// The live line with every player-name placeholder shape a script dump or raw EXD sheet can
    /// use. A line can write <c>Player Player</c> for the full name, <c>Player</c> for one name,
    /// or mix full and split names in the same sentence.
    /// </summary>
    private List<string> ScriptKeyComparisonForms(string key)
    {
        var forms = new List<string>(8) { key };

        var fullName = _playerName?.Invoke()?.Trim();
        if (string.IsNullOrEmpty(fullName)
            || !MacroNormalizer.TrySplitPlayerName(fullName, out var firstName, out var lastName))
        {
            return forms;
        }

        AddForms(fullName);

        if (!string.Equals(firstName, fullName, StringComparison.Ordinal))
        {
            AddForms(firstName);
            if (lastName is not null)
                AddForms(lastName);

            // A line can hold both the full name and a given/family name in separate slots.
            // Try both the double-placeholder form ("Player Player" + "Player") and the
            // single-placeholder form ("Player" + "Player" from SeStringVariants).
            var combinedDouble = RestoreCombinedPlayerName(
                key,
                fullName,
                firstName,
                lastName,
                MacroNormalizer.PlayerNamePlaceholder);
            if (!ReferenceEquals(combinedDouble, key) && !forms.Contains(combinedDouble))
                forms.Add(combinedDouble);

            var combinedSingle = RestoreCombinedPlayerName(
                key,
                fullName,
                firstName,
                lastName,
                MacroNormalizer.SinglePlayerNamePlaceholder);
            if (!ReferenceEquals(combinedSingle, key) && !forms.Contains(combinedSingle))
                forms.Add(combinedSingle);
        }

        return forms;

        void AddForms(string name)
        {
            var single = MacroNormalizer.RestoreSinglePlayerNamePlaceholder(key, name);
            if (!ReferenceEquals(single, key) && !forms.Contains(single))
                forms.Add(single);

            var doubled = MacroNormalizer.RestorePlayerNamePlaceholder(key, name);
            if (!ReferenceEquals(doubled, key) && !forms.Contains(doubled))
                forms.Add(doubled);
        }
    }

    private bool TryLookupPlayerNamePlaceholder(
        string key,
        in DialogueContext context,
        string? speakerName,
        out string chineseText)
    {
        chineseText = string.Empty;

        var fullName = _playerName?.Invoke()?.Trim();
        if (string.IsNullOrEmpty(fullName)
            || !MacroNormalizer.TrySplitPlayerName(fullName, out var firstName, out var lastName))
        {
            return false;
        }

        if (TryPlayerNameVariant(key, fullName, in context, speakerName, out chineseText))
            return true;

        if (string.Equals(firstName, fullName, StringComparison.Ordinal))
            return false;

        if (TryPlayerNameVariant(key, firstName, in context, speakerName, out chineseText))
            return true;

        if (lastName is not null
            && TryPlayerNameVariant(key, lastName, in context, speakerName, out chineseText))
        {
            return true;
        }

        // A line can mix the full name and given/family name in separate slots. Try the
        // double-placeholder combined form first, then the single-placeholder combined form
        // produced by SeStringVariants for live SqPack rows.
        var combinedDouble = RestoreCombinedPlayerName(
            key,
            fullName,
            firstName,
            lastName,
            MacroNormalizer.PlayerNamePlaceholder);
        if (!ReferenceEquals(combinedDouble, key)
            && TryLookupWithGenderFallback(combinedDouble, in context, speakerName, out chineseText))
        {
            return true;
        }

        var combinedSingle = RestoreCombinedPlayerName(
            key,
            fullName,
            firstName,
            lastName,
            MacroNormalizer.SinglePlayerNamePlaceholder);
        return !ReferenceEquals(combinedSingle, key)
               && !string.Equals(combinedSingle, combinedDouble, StringComparison.Ordinal)
               && TryLookupWithGenderFallback(combinedSingle, in context, speakerName, out chineseText);
    }

    private static string RestoreCombinedPlayerName(
        string key,
        string fullName,
        string firstName,
        string? lastName,
        string fullNamePlaceholder)
    {
        // Use private-use sentinels so a short name part that is a substring of "Player"
        // (for example "Play" or "er") cannot corrupt an already-substituted placeholder.
        const string FullSentinel = "\uE001";
        const string PartSentinel = "\uE002";

        var result = key;
        var changed = false;

        if (!fullName.Contains(fullNamePlaceholder, StringComparison.Ordinal)
            && result.Contains(fullName, StringComparison.Ordinal))
        {
            result = result.Replace(fullName, FullSentinel, StringComparison.Ordinal);
            changed = true;
        }

        if (!firstName.Contains(MacroNormalizer.SinglePlayerNamePlaceholder, StringComparison.Ordinal)
            && result.Contains(firstName, StringComparison.Ordinal))
        {
            result = result.Replace(firstName, PartSentinel, StringComparison.Ordinal);
            changed = true;
        }

        if (lastName is not null
            && !lastName.Contains(MacroNormalizer.SinglePlayerNamePlaceholder, StringComparison.Ordinal)
            && result.Contains(lastName, StringComparison.Ordinal))
        {
            result = result.Replace(lastName, PartSentinel, StringComparison.Ordinal);
            changed = true;
        }

        if (!changed)
            return key;

        return result
            .Replace(FullSentinel, fullNamePlaceholder, StringComparison.Ordinal)
            .Replace(PartSentinel, MacroNormalizer.SinglePlayerNamePlaceholder, StringComparison.Ordinal);
    }

    private static bool MatchesSheetKey(string sheetKey, string key, IReadOnlyList<string> nameKeys)
    {
        if (sheetKey == key)
            return true;

        for (var i = 0; i < nameKeys.Count; i++)
        {
            if (sheetKey == nameKeys[i])
                return true;
        }

        return false;
    }

    private bool TryPlayerNameVariant(
        string key,
        string playerName,
        in DialogueContext context,
        string? speakerName,
        out string chineseText)
    {
        chineseText = string.Empty;

        var doublePlaceholder = MacroNormalizer.RestorePlayerNamePlaceholder(key, playerName);
        if (!ReferenceEquals(doublePlaceholder, key)
            && TryLookupWithGenderFallback(doublePlaceholder, in context, speakerName, out chineseText))
        {
            return true;
        }

        var singlePlaceholder = MacroNormalizer.RestoreSinglePlayerNamePlaceholder(key, playerName);
        return !ReferenceEquals(singlePlaceholder, key)
               && !string.Equals(singlePlaceholder, doublePlaceholder, StringComparison.Ordinal)
               && TryLookupWithGenderFallback(singlePlaceholder, in context, speakerName, out chineseText);
    }

    private bool TryLookupScriptTemplate(string key, out string chineseText)
    {
        if (!_scripts.TryGetTemplate(key, out var stored))
        {
            chineseText = string.Empty;
            return false;
        }

        return TryResolveDisplay(stored, out chineseText);
    }

    private bool TryLookupWithGenderFallback(
        string key,
        in DialogueContext context,
        string? speakerName,
        out string chineseText)
    {
        chineseText = string.Empty;

        if (TryLookupAmbiguousScript(key, speakerName, in context, out chineseText))
            return true;

        if (_dialogue.TryGetExact(key, out var stored))
            return TryResolveDisplay(stored, out chineseText);

        if (!TryLookupBranchNeutral(key, speakerName, out var match))
            return false;

        return TryResolveDisplay(match, out chineseText);
    }

    /// <summary>
    /// True when two lines are close enough to be the same dump line. The game can substitute a
    /// race, class, or other player word that the dump resolved to one value; those lines share a
    /// long prefix or suffix (at least 6 characters when both lines contain CJK text, and 12
    /// otherwise). A reused menu key names a completely different line and shares neither.
    /// </summary>
    internal static bool IsCloseEnough(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.Ordinal))
            return true;

        var minMatch = ContainsCjk(a) && ContainsCjk(b) ? 6 : 12;
        var length = Math.Min(a.Length, b.Length);
        if (length < minMatch)
            return false;

        var prefix = 0;
        while (prefix < length && a[prefix] == b[prefix])
            prefix++;

        if (prefix >= minMatch)
            return true;

        var suffix = 0;
        while (suffix < length && a[a.Length - 1 - suffix] == b[b.Length - 1 - suffix])
            suffix++;

        return suffix >= minMatch;
    }

    private static bool ContainsCjk(string text)
    {
        foreach (var ch in text)
        {
            if (IsCjkChar(ch))
                return true;
        }

        return false;
    }

    private static bool IsCjkChar(char ch)
        => ch is (>= '\u3000' and <= '\u30FF')
            or (>= '\u3400' and <= '\u4DBF')
            or (>= '\u4E00' and <= '\u9FFF')
            or (>= '\uF900' and <= '\uFAFF')
            or (>= '\uFF65' and <= '\uFF9F');

    internal bool TryGetDialogueById(
        string? englishText,
        in DialogueContext context,
        out string chineseText,
        FailureTrace? trace = null)
    {
        chineseText = string.Empty;

        // A cutscene subtitle or another script line the game names by sheet row.
        if (context.ScriptRow is { } scriptRow)
        {
            if (_scripts.TryGetRowText(scriptRow.Sheet, scriptRow.RowId, out var rowText)
                && TryResolveDisplay(rowText, out chineseText))
            {
                if (trace is not null)
                    trace.Step("id.scriptRow", "hit", $"{scriptRow.Sheet} row {scriptRow.RowId}");
                _log.Debug(
                    "Dialogue matched by {Sheet} row {RowId}.",
                    scriptRow.Sheet, scriptRow.RowId);
                return true;
            }

            if (trace is not null)
                trace.Step("id.scriptRow", "miss", $"{scriptRow.Sheet} row {scriptRow.RowId}");
        }

        if (context.ScriptKeys is not null)
        {
            var liveKey = MacroNormalizer.NormalizeKey(englishText);
            foreach (var scriptKey in context.ScriptKeys)
            {
                if (string.IsNullOrWhiteSpace(scriptKey))
                    continue;

                var trimmed = scriptKey.Trim();
                if (!_scripts.TryGetText(trimmed, out var script))
                {
                    trace?.Step("id.scriptKey", "not-indexed", trimmed);
                    continue;
                }

                // The live Lua text map can reuse a key for another line. The live row
                // id is the same id the dump wrote for the line, so a match needs no
                // text comparison and works in any client language.
                if (context.ScriptRowIds is not null
                    && context.ScriptRowIds.TryGetValue(trimmed, out var liveRowId)
                    && _scripts.TryGetRowId(trimmed, out var artifactRowId))
                {
                    if (artifactRowId != liveRowId)
                    {
                        _log.Debug(
                            "Dialogue ignored script key {ScriptKey}: the live row {LiveRow} is not {DumpRow}.",
                            trimmed, liveRowId, artifactRowId);
                        if (trace is not null)
                        {
                            trace.Step(
                                "id.scriptKey",
                                "row-mismatch",
                                $"{trimmed}: live row {liveRowId} vs dump row {artifactRowId}");
                        }

                        continue;
                    }

                    if (TryResolveDisplay(script, out chineseText))
                    {
                        if (trace is not null)
                            trace.Step("id.scriptKey", "hit", $"{trimmed} row {liveRowId}");
                        _log.Debug(
                            "Dialogue matched by script key {ScriptKey} and row {RowId}.",
                            scriptKey, liveRowId);
                        return true;
                    }
                }

                // Without a live row id, trust the key only when the dump paired it with
                // the same English line. Put the player name back and collapse gender/time
                // wording first, because those differences are expected.
                if (_scripts.TryGetPairedEnglish(trimmed, out var pairedKey))
                {
                    var liveForms = ScriptKeyComparisonForms(liveKey);
                    var liveForCompare = liveForms[0];
                    var pairedCollapsed = CollapseBranchWords(pairedKey);
                    var sameLine = false;

                    foreach (var form in liveForms)
                    {
                        if (!string.Equals(CollapseBranchWords(form), pairedCollapsed, StringComparison.Ordinal)
                            && !IsCloseEnough(form, pairedKey))
                        {
                            continue;
                        }

                        sameLine = true;
                        liveForCompare = form;
                        break;
                    }

                    // The game's own Lua value marks the spans that vary, such as a gender
                    // branch. When the live template could have drawn the dump's wording,
                    // the dump line is this key's other branch even though no word list
                    // knew the words. A reused key still fails: its template belongs to
                    // the other line, which the dump does not match outside the spans.
                    // A template that is only a wildcard matches every line, so it cannot
                    // prove this one.
                    if (!sameLine
                        && context.ScriptTemplates is { } templates
                        && templates.TryGetValue(trimmed, out var template)
                        && ScriptTextTemplate.CanIdentify(template))
                    {
                        foreach (var form in liveForms)
                        {
                            if (!ScriptTextTemplate.Matches(template, form)
                                || !ScriptTextTemplate.Matches(template, pairedKey))
                            {
                                continue;
                            }

                            sameLine = true;
                            liveForCompare = form;
                            break;
                        }

                        if (sameLine)
                        {
                            trace?.Step("id.scriptKey", "template", trimmed);
                            _log.Debug(
                                "Dialogue accepted script key {ScriptKey} through the live template; " +
                                "the dump says {Paired}.",
                                trimmed, pairedKey);
                        }
                    }

                    if (!sameLine)
                    {
                        _log.Debug(
                            "Dialogue ignored script key {ScriptKey}: it names {Paired}, not {Live}.",
                            trimmed, pairedKey, liveKey);
                        if (trace is not null)
                        {
                            trace.Step(
                                "id.scriptKey",
                                "rejected",
                                $"{trimmed}: live \"{liveForCompare}\" vs dump \"{pairedKey}\"");
                        }

                        continue;
                    }
                }

                if (TryResolveDisplay(script, out chineseText))
                {
                    trace?.Step("id.scriptKey", "hit", trimmed);
                    _log.Debug("Dialogue matched by script key {ScriptKey}.", scriptKey);
                    return true;
                }
            }
        }

        if (context.Row is not { } row)
        {
            trace?.Step("id.sheetRow", "none");
            return false;
        }

        if (!_rowLookup.TryGetValue((row.Sheet, row.RowId, row.Field), out var slots))
        {
            if (trace is not null)
                trace.Step("id.sheetRow", "missing", $"{row.Sheet} row {row.RowId} {row.Field}");
            return false;
        }

        if (row.Slot >= 0)
        {
            if (row.Slot >= slots.Length || string.IsNullOrEmpty(slots[row.Slot]))
            {
                if (trace is not null)
                    trace.Step("id.sheetRow", "empty-slot", $"{row.Sheet} row {row.RowId} slot {row.Slot}");
                return false;
            }

            if (!TryResolveRowSlotDisplay(row.Sheet, slots[row.Slot], out chineseText))
                return false;

            trace?.Step("id.sheetRow", "hit", $"{row.Sheet} row {row.RowId} slot {row.Slot}");
            _log.Debug("Dialogue matched by {Sheet} row {RowId} slot {Slot}.",
                row.Sheet, row.RowId, row.Slot);
            return true;
        }

        if (TrySelectRowSlot(row, englishText, slots, out var selected, out var compared, trace))
        {
            if (!TryResolveRowSlotDisplay(row.Sheet, slots[selected], out chineseText))
                return false;

            if (trace is not null)
                trace.Step("id.sheetRow", "hit", $"{row.Sheet} row {row.RowId} slot {selected}");
            _log.Debug("Dialogue matched by {Sheet} row {RowId} after selecting slot {Slot}.",
                row.Sheet, row.RowId, selected);
            return true;
        }

        // The row's own English was readable and holds no slot for this line, so
        // the row is not where the line came from. Guessing the only translated
        // slot here showed one page's Chinese on the next page as well.
        if (compared)
        {
            _log.Debug("Dialogue did not match any slot of {Sheet} row {RowId}; using the text fallback.",
                row.Sheet, row.RowId);
            if (trace is not null)
            {
                trace.Step(
                    "id.sheetRow",
                    "slot-mismatch",
                    $"{row.Sheet} row {row.RowId} {row.Field}");
            }

            return false;
        }

        // A row with one translated slot needs no text to choose between slots.
        var onlySlot = -1;
        for (var i = 0; i < slots.Length; i++)
        {
            if (string.IsNullOrEmpty(slots[i]))
                continue;

            if (onlySlot >= 0)
            {
                if (trace is not null)
                    trace.Step("id.sheetRow", "several-slots", $"{row.Sheet} row {row.RowId}");
                return false;
            }

            onlySlot = i;
        }

        if (onlySlot < 0)
        {
            if (trace is not null)
                trace.Step("id.sheetRow", "no-slot", $"{row.Sheet} row {row.RowId}");
            return false;
        }

        if (!TryResolveRowSlotDisplay(row.Sheet, slots[onlySlot], out chineseText))
            return false;

        trace?.Step("id.sheetRow", "only-slot", $"{row.Sheet} row {row.RowId} slot {onlySlot}", approximate: true);
        _log.Debug("Dialogue matched by {Sheet} row {RowId}, the only translated slot.",
            row.Sheet, row.RowId);
        return true;
    }

    /// <summary>
    /// Picks the translated slot whose own English matches the line on screen.
    /// </summary>
    /// <param name="compared">
    /// True when the row's own English slots were read and compared with the line.
    /// False when there was nothing to compare against, so a single translated slot
    /// is still a safe answer.
    /// </param>
    private bool TrySelectRowSlot(
        DialogueRowId row,
        string? englishText,
        string[] slots,
        out int selected,
        out bool compared,
        FailureTrace? trace = null)
    {
        selected = -1;
        compared = false;

        if (string.IsNullOrWhiteSpace(englishText)
            || !_descriptorByKey.TryGetValue((row.Sheet, row.Field), out var descriptor)
            || !descriptor.TryExtract(row.RowId, out var englishSlots))
        {
            trace?.Step("id.sheetRow.compare", "no-live-text");
            return false;
        }

        var key = MacroNormalizer.NormalizeKey(englishText);
        if (key.Length == 0)
        {
            trace?.Step("id.sheetRow.compare", "empty-key");
            return false;
        }

        // The sheet writes "Player" where the game inserts the character's name, so the live line
        // never equals the sheet's wording. Put the placeholder back before comparing, or every row
        // that names the player looks like a slot that does not match.
        var playerName = _playerName?.Invoke()?.Trim();
        var nameKeys = PlayerNamePlaceholderKeys(key, playerName);
        if (string.IsNullOrEmpty(playerName))
        {
            _log.Debug(
                "Row {Sheet} {RowId}: the slot compare had no player name to put back (<empty>), " +
                "so the sheet's Player placeholder could not match.",
                row.Sheet, row.RowId);
        }

        compared = true;

        for (var i = 0; i < slots.Length && i < englishSlots.Count; i++)
        {
            if (string.IsNullOrEmpty(slots[i]))
                continue;

            foreach (var variant in englishSlots[i])
            {
                var sheetKey = MacroNormalizer.NormalizeKey(variant);
                if (!MatchesSheetKey(sheetKey, key, nameKeys))
                    continue;

                selected = i;
                return true;
            }
        }

        if (slots.Length == 1
            && !string.IsNullOrEmpty(slots[0])
            && TryMatchRowTemplate(row, englishText, out _, out _))
        {
            selected = 0;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Matches a script line that the English dump wrote for another branch of a
    /// gender or time conditional.
    /// </summary>
    private bool TryLookupBranchNeutral(string key, string? speakerName, out string stored)
    {
        if (!_dialogue.TryGetBranchNeutral(key, speakerName, out stored))
            return false;

        _log.Debug("Line matched after collapsing the branch words.");
        return true;
    }

    /// <summary>
    /// Looks up a short Addon-sheet label such as "Yes.", "No.", or "Skip cutscene?".
    /// The separate lookup keeps a same-text NpcYell or script row from winning.
    /// </summary>
    public bool TryGetAddonLabel(string? englishText, out string chineseText, FailureTrace? trace = null)
    {
        chineseText = string.Empty;

        var key = MacroNormalizer.NormalizeKey(englishText);
        if (key.Length == 0)
        {
            trace?.Step("addon.label", "empty");
            return false;
        }

        if (!_addon.TryGetLabel(key, out var stored))
        {
            trace?.Step("addon.label", "miss");
            return false;
        }

        trace?.Step("addon.label", "hit");
        return TryResolveDisplay(stored, out chineseText);
    }

    /// <summary>
    /// True when an Addon row in the data could hold this prompt: some template's literal prefix
    /// matches the start of the text. False means the dumps have no row for it at all, which is
    /// what a live client newer than the data looks like.
    /// </summary>
    public bool HasAddonPromptLike(string? englishText, int prefixLength = 8)
        => _addon.HasPromptLike(MacroNormalizer.NormalizeKey(englishText), prefixLength);

    /// <summary>
    /// Tries exact parameterized Addon rows and every matching Addon template in specificity order,
    /// returning the first candidate that <paramref name="resolve"/> turns into a complete Chinese
    /// string.
    /// </summary>
    internal bool TryResolveAddonText(
        string? englishText,
        Func<string, string[], int[]?, string?, string?> resolve,
        out string resolved,
        FailureTrace? trace = null)
    {
        var key = MacroNormalizer.NormalizeKey(englishText);
        if (key.Length == 0)
        {
            resolved = string.Empty;
            trace?.Step("addon.template", "empty");
            return false;
        }

        return _addon.TryResolveText(key, trace, resolve, out resolved);
    }

    /// <summary>True when the stored line carried UI text colors.</summary>
    public bool TryGetStyle(string? displayText, out UiTextStyle style)
    {
        style = default;
        return !string.IsNullOrEmpty(displayText) && _styleLookup.TryGetValue(displayText, out style);
    }

    /// <summary>
    /// Resolves a name by the sheet row the game names, without reading the live
    /// text. The item tooltip knows its row id, so this works on every client
    /// language and cannot pick another row that shares the same name.
    /// </summary>
    public bool TryGetNameById(
        string sheet,
        uint rowId,
        out string chineseName,
        FailureTrace? trace = null)
    {
        chineseName = string.Empty;

        if (!_names.TryGetRow(sheet, rowId, out var stored))
        {
            if (trace is not null)
                trace.Step("name.id", "miss", $"{sheet} row {rowId}");
            return false;
        }

        trace?.Step("name.id", "hit", $"{sheet} row {rowId}");
        chineseName = ResolveDisplay(stored);
        return chineseName.Length > 0;
    }

    public bool TryGetName(string? englishName, out string chineseName, FailureTrace? trace = null)
    {
        chineseName = string.Empty;

        var key = MacroNormalizer.NormalizeKey(englishName);
        if (key.Length == 0)
        {
            trace?.Step("name", "empty");
            return false;
        }

        return TryGetNameByNormalizedKey(key, out chineseName, trace);
    }

    private bool TryGetNameByNormalizedKey(string key, out string chineseName, FailureTrace? trace)
    {
        chineseName = string.Empty;
        trace?.Input("name", key);

        var match = _names.Match(key, out var stored, out var matchedKey);

        if (match == NameMatch.Exact)
        {
            trace?.Step("name.exact", "hit");
            return TryResolveDisplay(stored, out chineseName);
        }

        if (match == NameMatch.None)
        {
            trace?.Step("name.exact", "miss");
            return false;
        }

        trace?.Step("name.trimmed", "hit", matchedKey, approximate: true);
        return TryResolveDisplay(stored, out chineseName);
    }

    /// <summary>
    /// Resolves a Chinese NPC/speaker name back to its unambiguous English name, used when a
    /// game-page Talk box already holds Chinese and <c>Show English</c> is enabled.
    /// </summary>
    public bool TryGetEnglishSpeakerName(string? chineseName, out string englishName)
    {
        englishName = string.Empty;
        if (string.IsNullOrWhiteSpace(chineseName))
            return false;

        return _names.TryGetEnglishSpeakerName(chineseName.Trim(), out englishName);
    }

    /// <summary>
    /// True when the store has a sheet-scoped name lookup for <paramref name="sheet"/> (or its
    /// alias such as <c>Town</c> -> <c>PlaceName</c>).
    /// </summary>
    internal bool HasNameSheet(string sheet)
    {
        if (string.IsNullOrEmpty(sheet))
            return false;

        if (_names.HasSheetText(sheet))
            return true;

        return ResolveSheetAlias(sheet) is { } alias && _names.HasSheetText(alias);
    }

    private static string? ResolveSheetAlias(string sheet)
        => sheet switch
        {
            "Item" => "EventItem",
            "Town" or "WeatherPlaceName" => "PlaceName",
            "EObj" => "EObjName",
            "ENpc" => "ENpcResident",
            "BNpc" => "BNpcName",
            _ => null,
        };

    /// <summary>
    /// Looks up a name within a specific indexed sheet (with safe aliases such as
    /// <c>Item</c> -> <c>EventItem</c> and <c>Town</c> -> <c>PlaceName</c>), preventing
    /// cross-sheet collisions like <c>BNpcName</c> shadowing <c>PlaceName</c> or
    /// <c>GrandCompany</c>.
    /// </summary>
    internal bool TryGetNameInSheet(
        string sheet,
        string? englishName,
        out string chineseName,
        FailureTrace? trace = null)
    {
        chineseName = string.Empty;

        var key = MacroNormalizer.NormalizeKey(englishName);
        if (string.IsNullOrEmpty(sheet) || key.Length == 0)
            return false;

        if (_names.TryGetSheetText(sheet, key, out var stored)
            && TryResolveDisplay(stored, out chineseName))
        {
            trace?.Step("name.sheet", "hit", sheet);
            return true;
        }

        var alias = ResolveSheetAlias(sheet);

        if (alias is not null
            && _names.TryGetSheetText(alias, key, out stored)
            && TryResolveDisplay(stored, out chineseName))
        {
            trace?.Step("name.sheet", "hit", alias);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Looks up a selection option name across the selection entity sheets (places, duties,
    /// quests, jobs, Grand Companies, FC authorities, squadron expeditions) before falling back
    /// to general NPC/item names.
    /// </summary>
    internal bool TryGetSelectionEntityName(
        string? englishName,
        out string chineseName,
        FailureTrace? trace = null)
    {
        chineseName = string.Empty;

        var key = MacroNormalizer.NormalizeKey(englishName);
        if (key.Length == 0)
            return false;

        foreach (var sheet in SelectionEntityNameSheets)
        {
            if (_names.TryGetSheetText(sheet, key, out var stored)
                && TryResolveDisplay(stored, out chineseName))
            {
                trace?.Step("name.selectionEntity", "hit", sheet);
                return true;
            }
        }

        return TryGetNameByNormalizedKey(key, out chineseName, trace);
    }

    /// <summary>
    /// Verifies whether <paramref name="liveText"/> matches the live client sheet's text for
    /// <paramref name="row"/>. Used before trusting an <see cref="DialogueRowId"/> on selection
    /// menus so misaligned or filtered selector options never show a neighbor's Chinese text.
    /// </summary>
    internal RowTextMatch VerifyRowText(DialogueRowId row, string? liveText)
    {
        if (string.IsNullOrWhiteSpace(liveText)
            || !_descriptorByKey.TryGetValue((row.Sheet, row.Field), out var descriptor)
            || !descriptor.TryExtract(row.RowId, out var slots))
        {
            return RowTextMatch.Unavailable;
        }

        var key = MacroNormalizer.NormalizeKey(liveText);
        if (key.Length == 0)
            return RowTextMatch.Unavailable;

        var nameKeys = PlayerNamePlaceholderKeys(key);
        var startSlot = row.Slot >= 0 ? row.Slot : 0;
        var endSlot = row.Slot >= 0 ? Math.Min(row.Slot + 1, slots.Count) : slots.Count;

        for (var i = startSlot; i < endSlot; i++)
        {
            foreach (var variant in slots[i])
            {
                var sheetKey = MacroNormalizer.NormalizeKey(variant);
                if (MatchesSheetKey(sheetKey, key, nameKeys))
                    return RowTextMatch.Matched;
            }
        }

        if (row.Slot <= 0 && TryMatchRowTemplate(row, liveText, out _, out _))
            return RowTextMatch.Matched;

        return RowTextMatch.Mismatch;
    }

    /// <summary>
    /// Matches <paramref name="liveText"/> against a parameterized row's SeString template when
    /// the descriptor supports templates and the template keeps enough literal text to identify
    /// the row.
    /// </summary>
    internal bool TryMatchRowTemplate(
        DialogueRowId row,
        string? liveText,
        out string[] captures,
        out int[] parameterIndices)
    {
        captures = [];
        parameterIndices = [];

        if (string.IsNullOrWhiteSpace(liveText)
            || !_descriptorByKey.TryGetValue((row.Sheet, row.Field), out var descriptor)
            || descriptor is not IParameterizedTemplateDescriptor templateDescriptor
            || !templateDescriptor.TryBuildTemplate(row.RowId, out var template)
            || !ScriptTextTemplate.CanIdentify(template.Template))
        {
            return false;
        }

        var key = MacroNormalizer.NormalizeKey(liveText);
        if (key.Length == 0 || !ScriptTextTemplate.TryMatch(template.Template, key, out captures))
            return false;

        parameterIndices = template.ParameterIndices;
        return true;
    }

    /// <summary>
    /// The speaker alias attached to this exact script line, if it has one. A generic alias such
    /// as "All" is used by several different groups with different Chinese labels, so the line's
    /// own alias is the only one that names the speaker correctly.
    /// </summary>
    public bool TryGetLineSpeakerAlias(string? englishText, out string englishName, out string chineseName)
    {
        englishName = string.Empty;
        chineseName = string.Empty;

        var key = MacroNormalizer.NormalizeKey(englishText);
        if (key.Length == 0 || !_dialogue.TryGetAlias(key, out var alias))
            return false;

        if (!TryResolveDisplay(alias.Chinese, out chineseName))
            return false;

        englishName = alias.English;
        return chineseName.Length > 0;
    }

    /// <summary>
    /// Resolves text now when nothing in it depends on the player, so a lookup stays a
    /// dictionary hit. Conditionals and <c>ObjectParameter</c> text are kept raw and
    /// resolved per lookup. Such lines are rare.
    /// </summary>
    private string PrepareDisplay(string rawText)
        => NeedsLateResolution(rawText) ? rawText : ResolveWith(_indexResolver, rawText);

    private string ResolveDisplay(string stored)
        => NeedsLateResolution(stored) ? ResolveWith(_displayResolver, stored) : stored;

    /// <summary>
    /// Resolves a stored line and rejects an empty result. A line that only held a player
    /// parameter can resolve to nothing when no character name is available. Reporting it as
    /// a hit would blank the overlay instead of leaving the English line up.
    /// </summary>
    private bool TryResolveRowSlotDisplay(string sheet, string stored, out string display)
    {
        if (IsPromptTemplateSheet(sheet)
            && AddonIndex.HasRuntimeParameters(stored))
        {
            display = ResolveSheetMacros(stored);
            return display.Length > 0;
        }

        return TryResolveDisplay(stored, out display);
    }

    private bool TryResolveDisplay(string stored, out string display)
    {
        display = ResolveDisplay(stored);
        return display.Length > 0;
    }

    private string ResolveWith(Func<string, string> resolver, string text)
        => resolver(ResolveSheetMacros(text));

    private string ResolveSheetMacros(string text)
    {
        if (!text.Contains("<Sheet(", StringComparison.Ordinal))
            return text;

        return SheetMacroPattern().Replace(text, match =>
        {
            if (!uint.TryParse(match.Groups[2].ValueSpan, out var rowId))
                return match.Value;

            var sheet = match.Groups[1].Value.Trim();
            var lookupSheet = ResolveSheetAlias(sheet) ?? sheet;
            if (string.Equals(sheet, "Item", StringComparison.Ordinal))
                lookupSheet = "Item";

            return _names.TryGetRow(lookupSheet, rowId, out var name)
                ? name
                : match.Value;
        });
    }

    /// <summary>
    /// Text whose display depends on the player, so it cannot be resolved at load.
    /// Both checks are cheaper than the work they guard against.
    /// </summary>
    private static bool NeedsLateResolution(string text)
        => ConditionalText.HasConditional(text) || MacroNormalizer.HasObjectParameter(text);
}

internal enum RowTextMatch
{
    Unavailable,
    Matched,
    Mismatch,
}
