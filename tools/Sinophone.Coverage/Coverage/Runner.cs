using System.Text;
using System.Text.Json;
using Sinophone.Data;
using Sinophone.Handlers;

namespace Sinophone.Coverage;

/// <summary>What one case turned into.</summary>
internal enum Outcome
{
    Resolved,
    NoEnglish,
    Unresolved,
}

internal sealed record ScriptCandidate(string Key, string Chinese);

internal sealed record Miss(
    string Component,
    string Source,
    Outcome Outcome,
    string Tags,
    string English,
    string Reason = "");

/// <summary>One English row slot with no CN/TC text, kept for the data-gap report.</summary>
internal sealed record DialogueGap(
    string Component,
    string Sheet,
    string Field,
    uint RowId,
    int Slot,
    string English);

internal sealed class Tally
{
    public int Total;
    public int Resolved;
    public int ResolvedById;
    public int Unresolved;
    public int NoChinese;
    public int Exact;
    public int ExactTotal;
    public int ExactById;
    public int ExactByIdTotal;
    public readonly List<(string Expected, string Actual)> Differences = [];
    public readonly List<(string Expected, string Actual)> IdDifferences = [];
    public int Skipped;
    public readonly Dictionary<string, int> Reasons = new(StringComparer.Ordinal);
    public readonly Dictionary<string, int> ByTag = new(StringComparer.Ordinal);
    public readonly Dictionary<string, int> ResolvedByTag = new(StringComparer.Ordinal);
    public readonly List<Miss> Misses = [];
    public readonly List<DialogueGap> Gaps = [];
    public readonly Dictionary<string, SourceTally> BySource = new(StringComparer.Ordinal);

    /// <summary>Cases with English text and a Chinese source. Data gaps are counted apart.</summary>
    public int Translatable => Total - NoChinese;
}

/// <summary>Per-sheet counters, so the report can show where a component's misses live.</summary>
internal sealed class SourceTally
{
    public int Total;
    public int Resolved;
    public int NoChinese;
    public int Unresolved;
    public int Exact;
    public int ExactTotal;
    public int ExactById;
    public int ExactByIdTotal;
}

/// <summary>
/// Enumerates every English string a component can show and asks that component to translate it.
/// </summary>
internal sealed class Runner
{
    private readonly TranslationArtifact _artifact;
    private readonly Probes _probes;
    private readonly Dictionary<string, EnCsv> _csvs = new(StringComparer.Ordinal);
    private readonly string _enDirectory;
    private readonly string _language;

    public Runner(TranslationArtifact artifact, Probes probes, string enDirectory, string language = "en")
    {
        _artifact = artifact;
        _probes = probes;
        _enDirectory = enDirectory;
        _language = language;
    }

    /// <summary>Per component and per sheet: total, resolved, and the misses behind the number.</summary>
    public Dictionary<string, Tally> Run()
    {
        var result = new Dictionary<string, Tally>(StringComparer.Ordinal);

        foreach (var component in Sources.All.Where(source => source.Component.Length > 0)
                     .GroupBy(source => source.Component))
        {
            var tally = new Tally();
            foreach (var source in component)
                RunSource(source, tally);

            result[component.Key] = tally;
        }

        // Script dumps are paired with the English dump, so they are only measured there.
        if (_language == "en")
        {
            RunScripts(result);
            RunRuntime(result);
        }

        return result;
    }

    private void RunSource(Source source, Tally tally)
    {
        if (!_artifact.Sheets.TryGetValue(source.Sheet, out var rows))
            return;

        var csv = LoadCsv(source);
        if (csv is null)
            return;

        foreach (var (rowKey, fields) in rows)
        {
            if (!uint.TryParse(rowKey, out var rowId))
                continue;

            if (!fields.TryGetValue(source.Field, out var chineseSlots) || chineseSlots.Length == 0)
                continue;

            if (!csv.TryGetSlots(rowId, out var englishSlots))
                continue;

            var slots = Math.Min(chineseSlots.Length, englishSlots.Length);

            for (var slot = 0; slot < slots; slot++)
            {
                var english = englishSlots[slot];
                if (!HasWords(english))
                    continue;

                foreach (var variant in Variants(english))
                {
                    if (string.IsNullOrWhiteSpace(variant))
                        continue;

                    // The Addon sheet writes UNKNOWN where the game fills a value. The store's
                    // template matches any value there, so the probe asks with one in place.
                    // A placeholder-only label stays skipped: the client builds it, not the
                    // dictionary. Decide that from the original text, before the fill.
                    var runtimeLabel = Dynamic.IsRuntimeLabel(variant);
                    var probe = source.Kind == SourceKind.SelectionAddon
                        ? Dynamic.FillUnknownPlaceholders(variant)
                        : variant;

                    Record(
                        tally,
                        source,
                        rowId,
                        slot,
                        probe,
                        !string.IsNullOrWhiteSpace(chineseSlots[slot]),
                        runtimeLabel);
                }
            }
        }
    }

    /// <summary>
    /// A label with no letters cannot carry meaning to translate: numbers, punctuation, and empty
    /// rows are skipped so the percentage stays about text.
    /// </summary>
    private static bool HasWords(string text)
    {
        foreach (var ch in text)
        {
            if (char.IsLetter(ch))
                return true;
        }

        return false;
    }

    /// <summary>One case per conditional branch the game can show.</summary>
    private static IEnumerable<string> Variants(string english)
    {
        if (!ConditionalText.HasConditional(english))
            return [english];

        var first = ConditionalText.Resolve(english, _ => true);
        var second = ConditionalText.Resolve(english, _ => false);
        return string.Equals(first, second, StringComparison.Ordinal) ? [first] : [first, second];
    }

    private void Record(
        Tally tally,
        Source source,
        uint rowId,
        int slot,
        string english,
        bool hasChinese,
        bool runtimeLabel)
    {
        if (runtimeLabel)
        {
            tally.Skipped++;
            return;
        }

        tally.Total++;
        var sourceKey = source.ToString();
        var sourceTally = SourceTallyOf(tally, sourceKey);
        sourceTally.Total++;

        var tags = Dynamic.Tags(english);
        var tagKey = tags.Length == 0 ? "plain" : string.Join("+", tags);
        tally.ByTag[tagKey] = tally.ByTag.GetValueOrDefault(tagKey) + 1;

        if (!hasChinese)
        {
            // The artifact has no Chinese for this row: data lag, not a matcher miss.
            tally.NoChinese++;
            sourceTally.NoChinese++;
            AddGap(tally, source, rowId, slot, english);
            AddMiss(tally, new Miss(source.Component, source.ToString(), Outcome.NoEnglish, tagKey, english));
            return;
        }

        // Text alone is the worst case; the game often also names the row, which is the id path.
        var chinese = SafeResolve(source, rowId, slot, english, useId: false);
        var chineseById = HasId(source) ? SafeResolve(source, rowId, slot, english, useId: true) : chinese;

        if (!string.IsNullOrWhiteSpace(chineseById))
        {
            tally.ResolvedById++;
            CheckExact(tally, sourceKey, source, rowId, slot, english, chineseById, byId: true);
        }

        if (!string.IsNullOrWhiteSpace(chinese))
        {
            tally.Resolved++;
            sourceTally.Resolved++;
            tally.ResolvedByTag[tagKey] = tally.ResolvedByTag.GetValueOrDefault(tagKey) + 1;
            CheckExact(tally, sourceKey, source, rowId, slot, english, chinese, byId: false);
            return;
        }

        tally.Unresolved++;
        sourceTally.Unresolved++;
        AddMiss(tally, new Miss(source.Component, source.ToString(), Outcome.Unresolved, tagKey, english));
    }

    private static SourceTally SourceTallyOf(Tally tally, string sourceKey)
    {
        if (!tally.BySource.TryGetValue(sourceKey, out var sourceTally))
        {
            sourceTally = new SourceTally();
            tally.BySource[sourceKey] = sourceTally;
        }

        return sourceTally;
    }

    /// <summary>True for a kind the game can reach with a row id, not only with the text.</summary>
    private static bool HasId(Source source)
        => source.Kind is SourceKind.TalkRow or SourceKind.Yell or SourceKind.BattleTalkRow or SourceKind.Item;

    private string? SafeResolve(Source source, uint rowId, int slot, string english, bool useId)
    {
        try
        {
            return _probes.Resolve(source, rowId, slot, english, useId: useId);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"!! {source} row {rowId}: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Compares what the plugin produced with the Chinese the data holds for that row. Values the
    /// game fills at run time (numbers, names) are ignored on both sides, because the harness
    /// chose them; everything else has to match exactly, which is what catches a wrong line, a
    /// dropped clause, or a macro left in the text.
    /// </summary>
    private void CheckExact(
        Tally tally,
        string sourceKey,
        Source source,
        uint rowId,
        int slot,
        string english,
        string actual,
        bool byId)
    {
        var expected = Expected(source, rowId, slot);
        if (expected.Length == 0)
            return;

        var sourceTally = SourceTallyOf(tally, sourceKey);

        if (byId)
        {
            tally.ExactByIdTotal++;
            sourceTally.ExactByIdTotal++;
        }
        else
        {
            tally.ExactTotal++;
            sourceTally.ExactTotal++;
        }

        if (string.Equals(TextOnly(expected), TextOnly(actual), StringComparison.Ordinal))
        {
            if (byId)
            {
                tally.ExactById++;
                sourceTally.ExactById++;
            }
            else
            {
                tally.Exact++;
                sourceTally.Exact++;
            }

            return;
        }

        var differences = byId ? tally.IdDifferences : tally.Differences;
        if (differences.Count < 200)
            differences.Add((expected, actual));
    }

    /// <summary>The Chinese the data holds for a case, before any runtime value is filled in.</summary>
    private string Expected(Source source, uint rowId, int slot)
    {
        // A script case is identified by its dump key, which the source carries as its sheet name.
        if (_artifact.Scripts.TryGetValue(source.Sheet, out var script))
            return script.Text ?? string.Empty;

        if (!_artifact.Sheets.TryGetValue(source.Sheet, out var rows)
            || !rows.TryGetValue(rowId.ToString(), out var fields)
            || !fields.TryGetValue(source.Field, out var slots)
            || slot >= slots.Length)
        {
            return string.Empty;
        }

        return slots[slot] ?? string.Empty;
    }

    /// <summary>
    /// Text with macros removed and runtime values normalised away, so two renderings of the same
    /// line compare equal: digits and names differ only because the harness picked them.
    /// </summary>
    internal static string TextOnly(string text)
    {
        var cleaned = MacroNormalizer.NormalizeKey(MacroNormalizer.CleanForDisplay(text));

        var builder = new System.Text.StringBuilder(cleaned.Length);
        foreach (var character in cleaned)
        {
            if (char.IsDigit(character) || character is ',' or '，')
                continue;

            builder.Append(character);
        }

        return builder.ToString();
    }

    private static void AddMiss(Tally tally, Miss miss)
    {
        if (tally.Misses.Count >= 200)
            return;

        tally.Misses.Add(miss);
    }

    private static void AddGap(Tally tally, Source source, uint rowId, int slot, string english)
    {
        tally.Gaps.Add(new DialogueGap(
            source.Component,
            source.Sheet,
            source.Field,
            rowId,
            slot,
            english));
    }

    /// <summary>
    /// Script-dump lines: one case per key, with the speaker the key names, which is what the game
    /// shows the handler when it has no id.
    /// </summary>
    private void RunScripts(Dictionary<string, Tally> result)
    {
        var component = GetTally(result, "Talk (scripts)");
        var groups = ScriptGroups();

        foreach (var (key, entry) in _artifact.Scripts)
        {
            // The dump writes the speaker alias into the English line, and the game draws it in
            // the name node instead, so the alias is the speaker and not part of the text.
            var alias = MacroNormalizer.ExtractSpeakerPrefix(entry.English);
            var english = MacroNormalizer.StripSpeakerPrefix(entry.English);
            if (string.IsNullOrWhiteSpace(english))
                continue;

            foreach (var variant in Variants(english))
            {
                if (string.IsNullOrWhiteSpace(variant) || Dynamic.IsRuntimeLabel(variant))
                {
                    if (!string.IsNullOrWhiteSpace(variant))
                        component.Skipped++;

                    continue;
                }

                component.Total++;
                var scriptKey = "Talk (scripts)";
                var scriptTally = SourceTallyOf(component, scriptKey);
                scriptTally.Total++;
                var scriptSource = new Source("Talk (scripts)", key, "Text", false, SourceKind.TalkRow);

                var tags = Dynamic.Tags(variant);
                var tagKey = tags.Length == 0 ? "plain" : string.Join("+", tags);
                component.ByTag[tagKey] = component.ByTag.GetValueOrDefault(tagKey) + 1;

                var speaker = alias.Length > 0 ? alias : SpeakerOf(key);
                var chinese = TalkHandler.Resolve(
                    _probes.Store, Probes.Configuration, variant, speaker)?.ChineseText;

                // The game also names the cutscene a VOICEMAN line belongs to, so the id column
                // measures that narrowing too instead of copying the text column.
                var cutsceneId = CutsceneOf(key);
                var chineseById = cutsceneId == 0
                    ? chinese
                    : TalkHandler.Resolve(
                        _probes.Store,
                        Probes.Configuration,
                        variant,
                        speaker,
                        new DialogueContext(null, null, cutsceneId))?.ChineseText;

                if (!string.IsNullOrWhiteSpace(chineseById))
                {
                    component.ResolvedById++;
                    CheckExact(component, scriptKey, scriptSource, 0, 0, variant, chineseById, byId: true);
                }

                if (!string.IsNullOrWhiteSpace(chinese))
                {
                    component.Resolved++;
                    scriptTally.Resolved++;
                    component.ResolvedByTag[tagKey] = component.ResolvedByTag.GetValueOrDefault(tagKey) + 1;
                    CheckExact(component, scriptKey, scriptSource, 0, 0, variant, chinese, byId: false);
                    continue;
                }

                component.Unresolved++;
                scriptTally.Unresolved++;
                var reason = Classify(groups, variant);
                component.Reasons[reason] = component.Reasons.GetValueOrDefault(reason) + 1;
                AddMiss(component, new Miss("Talk (scripts)", key, Outcome.Unresolved, tagKey, variant, reason));
            }
        }
    }

    /// <summary>
    /// Why a shared script line was not answered, from the artifact's own candidates. It tells the
    /// reader which of these the game can still resolve at run time: a speaker it names, or the
    /// cutscene the line belongs to.
    /// </summary>
    private static string Classify(Dictionary<string, List<ScriptCandidate>> groups, string english)
    {
        if (!groups.TryGetValue(MacroNormalizer.NormalizeKey(english), out var candidates))
            return "not indexed";

        if (candidates.Select(candidate => candidate.Chinese).Distinct(StringComparer.Ordinal).Count() == 1)
            return "not indexed";

        if (candidates.All(candidate => CutsceneOf(candidate.Key) != 0))
            return "ambiguous: cutscene";

        var speakers = candidates
            .Select(candidate => LastToken(candidate.Key))
            .Where(token => token.Length >= 4 && !token.Any(char.IsDigit))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return speakers.Count switch
        {
            0 => "ambiguous: no speaker",
            1 => "ambiguous: one speaker",
            _ => "ambiguous: several speakers",
        };
    }

    private Dictionary<string, List<ScriptCandidate>>? _scriptGroups;

    private Dictionary<string, List<ScriptCandidate>> ScriptGroups()
    {
        if (_scriptGroups is not null)
            return _scriptGroups;

        _scriptGroups = new Dictionary<string, List<ScriptCandidate>>(StringComparer.Ordinal);
        foreach (var (key, entry) in _artifact.Scripts)
        {
            var english = entry.English;
            if (string.IsNullOrWhiteSpace(english))
                continue;

            var normalized = MacroNormalizer.NormalizeKey(MacroNormalizer.StripSpeakerPrefix(english));
            if (normalized.Length == 0)
                continue;

            if (!_scriptGroups.TryGetValue(normalized, out var list))
            {
                list = [];
                _scriptGroups[normalized] = list;
            }

            list.Add(new ScriptCandidate(key, entry.Text));
        }

        return _scriptGroups;
    }

    private static string LastToken(string key)
    {
        var index = key.LastIndexOf('_');
        return index < 0 ? string.Empty : key[(index + 1)..];
    }

    /// <summary>The cutscene number in a VOICEMAN key, or 0.</summary>
    private static uint CutsceneOf(string key)
        => TranslationStore.CutsceneIdOf(key);

    /// <summary>The outcome of one runtime-built case, for the report.</summary>
    public readonly record struct RuntimeOutcome(RuntimeCase Case, bool Translated);

    public readonly List<RuntimeOutcome> Runtime = [];

    /// <summary>
    /// Runs the hardcoded runtime cases: text the game assembles, with values chosen in
    /// <see cref="RuntimeCases"/>. A case marked <c>MustTranslate</c> counts as a miss when it stays
    /// English; one that is not only records that the plugin leaves a client-built label alone.
    /// </summary>
    private void RunRuntime(Dictionary<string, Tally> result)
    {
        var component = GetTally(result, "Runtime text");

        // Real rows whose English carries a placeholder, with the runtime value put in.
        foreach (var (key, entry) in _artifact.Scripts)
        {
            var english = MacroNormalizer.StripSpeakerPrefix(entry.English);
            if (string.IsNullOrWhiteSpace(english))
                continue;

            if (english.Contains("Player Player", StringComparison.Ordinal))
            {
                AddRuntimeCase(component, new RuntimeCase(
                    "Talk", RuntimeCases.WithPlayerName(english), "player-name", true));
            }

            if (english.Contains("  ", StringComparison.Ordinal))
            {
                AddRuntimeCase(component, new RuntimeCase(
                    "Talk", RuntimeCases.WithGapValue(english), "blank-gap", true));
            }
        }

        // Addon prompts that splice a value into a gap: the armoire prompt is the shape that was
        // missed in game, so it is measured with an item name in the gap.
        foreach (var source in Sources.All.Where(entry => entry.Kind == SourceKind.SelectionAddon))
        {
            if (!_artifact.Sheets.TryGetValue(source.Sheet, out var rows))
                continue;

            var csv = LoadCsv(source);
            if (csv is null)
                continue;

            foreach (var (rowKey, fields) in rows.Take(400))
            {
                if (!uint.TryParse(rowKey, out var rowId)
                    || !fields.TryGetValue(source.Field, out var chineseSlots)
                    || chineseSlots.Length == 0
                    || string.IsNullOrWhiteSpace(chineseSlots[0])
                    || !csv.TryGetSlots(rowId, out var englishSlots)
                    || englishSlots.Length == 0)
                {
                    continue;
                }

                var english = englishSlots[0];
                if (!english.Contains("  ", StringComparison.Ordinal))
                    continue;

                AddRuntimeCase(component, new RuntimeCase(
                    "Selection",
                    RuntimeCases.WithGapValue(english),
                    "addon-gap",
                    true));
            }
        }

        foreach (var label in RuntimeCases.Labels)
            AddRuntimeCase(component, label);
    }

    /// <summary>Runs one runtime case and records it, keeping the outcome for the report.</summary>
    private void AddRuntimeCase(Tally component, RuntimeCase runtimeCase)
    {
        var kind = runtimeCase.Component == "Selection" ? SourceKind.SelectionAddon : SourceKind.TalkRow;
        var source = new Source(runtimeCase.Component, "runtime", runtimeCase.Category, false, kind);
        var chinese = SafeResolve(source, 0, 0, runtimeCase.English, useId: false);
        var translated = !string.IsNullOrWhiteSpace(chinese);

        Runtime.Add(new RuntimeOutcome(runtimeCase, translated));

        if (!runtimeCase.MustTranslate)
        {
            // A label the client builds itself: English is the expected answer. It is neither
            // a miss nor part of the translatable denominator, so it only counts as skipped.
            component.Skipped++;
            return;
        }

        component.Total++;
        component.ByTag[runtimeCase.Category] = component.ByTag.GetValueOrDefault(runtimeCase.Category) + 1;

        if (translated)
        {
            component.Resolved++;
            component.ResolvedByTag[runtimeCase.Category] =
                component.ResolvedByTag.GetValueOrDefault(runtimeCase.Category) + 1;
            return;
        }

        component.Unresolved++;
        component.Reasons[runtimeCase.Category] = component.Reasons.GetValueOrDefault(runtimeCase.Category) + 1;
        AddMiss(component, new Miss(
            runtimeCase.Component,
            "runtime:" + runtimeCase.Category,
            Outcome.Unresolved,
            runtimeCase.Category,
            runtimeCase.English,
            runtimeCase.Category));
    }

    private static Tally GetTally(Dictionary<string, Tally> result, string component)
    {
        if (!result.TryGetValue(component, out var tally))
        {
            tally = new Tally();
            result[component] = tally;
        }

        return tally;
    }

    /// <summary>The speaker a dump key names, such as "Thancred" from <c>..._THANCRED</c>.</summary>
    internal static string? SpeakerOf(string key)
    {
        var parts = key.Split('_');
        if (parts.Length == 0)
            return null;

        var last = parts[^1];
        // A key suffix such as HELP5 or TYPE5 is a row/voice type, not a speaker. A real speaker
        // token is letters, an apostrophe, or a hyphen; a digit means the tool should not invent
        // a name and pretend it can narrow the line.
        if (last.Length < 4 || last.Any(char.IsDigit) || last is "SYSTEM" or "VOICE" or "NONE")
            return null;

        var words = last.Split(['-'], StringSplitOptions.RemoveEmptyEntries);
        var builder = new StringBuilder(last.Length);
        foreach (var word in words)
            builder.Append(char.ToUpperInvariant(word[0])).Append(word[1..].ToLowerInvariant());

        return builder.ToString();
    }

    private EnCsv? LoadCsv(Source source)
    {
        if (_csvs.TryGetValue(source.ToString(), out var ready))
            return ready;

        var path = Path.Combine(_enDirectory, source.Sheet + ".csv");
        if (!File.Exists(path))
        {
            Console.Error.WriteLine($"!! missing English dump: {path}");
            return null;
        }

        try
        {
            var csv = EnCsv.Load(path, source.EnColumn);
            _csvs[source.ToString()] = csv;
            return csv;
        }
        catch (InvalidDataException ex)
        {
            Console.Error.WriteLine($"!! {ex.Message}");
            return null;
        }
    }

    /// <summary>Reads the artifact the plugin itself would download.</summary>
    public static TranslationArtifact ReadArtifact(string path)
    {
        using var file = File.OpenRead(path);
        using var gzip = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionMode.Decompress);
        return JsonSerializer.Deserialize<TranslationArtifact>(gzip)
               ?? throw new InvalidDataException($"{path} is not a translation artifact.");
    }
}
