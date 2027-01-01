using System.Text.RegularExpressions;
using Sinophone.Diagnostics;

namespace Sinophone.Data;

/// <summary>
/// Addon-sheet prompts: the short label lookup, exact parameterized rows, the templates that match
/// a prompt with values the game fills at runtime, and the order to try them in.
/// </summary>
internal sealed partial class AddonIndex
{
    private const int MinUnanchoredLiteralLength = 10;
    private const int MinAnchoredLiteralLength = 6;
    private const string DoubleWildcard = "\uE000\uE000";

    [GeneratedRegex(@"(?<!\S)\?(?=$|\s)", RegexOptions.CultureInvariant)]
    private static partial Regex SpaceBeforeQuestionPlaceholder();

    [GeneratedRegex(@"(?<!\S)\.(?=$|\s)", RegexOptions.CultureInvariant)]
    private static partial Regex SpaceBeforePeriodPlaceholder();

    [GeneratedRegex(@"\b(?:2013[/.-]0?8[/.-]27|27[/.-]0?8(?:[/.-]2013)?|0?8[/.-]27(?:[/.-]2013)?)\b", RegexOptions.CultureInvariant)]
    private static partial Regex SampleDatePattern();

    [GeneratedRegex(@"\b8:00(?:\s*[ap]\.m\.)?", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SampleClockPattern();

    [GeneratedRegex(@"(?<!\d)0(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex StandaloneZeroPattern();

    private readonly Dictionary<string, string> _labels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<AddonTemplate>> _parameterizedExact = new(StringComparer.Ordinal);
    private readonly List<AddonTemplate> _templates = [];
    private readonly HashSet<(string Template, string Chinese)> _templateKeys = [];

    // Pre-bucketed views built from _templates for O(1) first-character dispatch without
    // allocating split arrays on every lookup. Both lists stay sorted in CompareTemplates order.
    private readonly Dictionary<char, List<AddonTemplate>> _prefixBuckets = [];
    private readonly List<AddonTemplate> _wildcardTemplates = [];
    private bool _bucketsDirty = true;

    public int TemplateCount => _templates.Count;

    /// <summary>
    /// True when the raw Chinese Addon string depends on runtime parameters or dynamic sheet/time
    /// macros that must be resolved against the live prompt rather than stripped at index time.
    /// </summary>
    public static bool HasRuntimeParameters(string? rawChinese)
    {
        if (string.IsNullOrEmpty(rawChinese))
            return false;

        return rawChinese.Contains("IntegerParameter(", StringComparison.Ordinal)
               || rawChinese.Contains("StringParameter(", StringComparison.Ordinal)
               || rawChinese.Contains("TopLevelParameter(", StringComparison.Ordinal)
               || rawChinese.Contains("<Format(", StringComparison.Ordinal)
               || rawChinese.Contains("<Digit(", StringComparison.Ordinal)
               || rawChinese.Contains("<Time(", StringComparison.OrdinalIgnoreCase);
    }

    public void AddLabel(string key, string display)
        => KanaText.TryAddPreferred(_labels, key, display);

    public bool TryGetLabel(string key, out string stored)
        => _labels.TryGetValue(key, out stored!);

    /// <summary>
    /// Records an exact-key Addon row whose Chinese text still carries runtime parameters. Stored
    /// raw so the selection resolver can fill parameters or fall back safely instead of showing a
    /// pre-stripped string with missing numbers or names.
    /// </summary>
    public void AddParameterizedExact(string key, string rawChinese, int[]? indices, string? macro)
    {
        if (key.Length == 0 || string.IsNullOrWhiteSpace(rawChinese))
            return;

        if (!_parameterizedExact.TryGetValue(key, out var list))
        {
            list = [];
            _parameterizedExact[key] = list;
        }

        foreach (var existing in list)
        {
            if (string.Equals(existing.Chinese, rawChinese, StringComparison.Ordinal))
                return;
        }

        list.Add(CreateTemplate(key, rawChinese, indices, macro));
    }

    /// <summary>
    /// Tries exact parameterized rows and then every matching template in specificity order,
    /// returning the first candidate that <paramref name="resolve"/> turns into a complete Chinese
    /// string. Prevents a broad or mismatched first match from blocking a later exact match.
    /// </summary>
    public bool TryResolveText(
        string key,
        FailureTrace? trace,
        Func<string, string[], int[]?, string?, string?> resolve,
        out string resolved)
    {
        resolved = string.Empty;

        if (key.Length == 0)
        {
            trace?.Step("addon.template", "empty");
            return false;
        }

        if (_parameterizedExact.TryGetValue(key, out var exactList))
        {
            foreach (var entry in exactList)
            {
                var candidate = resolve(entry.Chinese, [], entry.ParameterIndices, entry.MacroTemplate);
                if (!string.IsNullOrEmpty(candidate))
                {
                    trace?.Step("addon.paramExact", "hit");
                    resolved = candidate;
                    return true;
                }
            }
        }

        if (_templates.Count == 0)
        {
            trace?.Step("addon.template", "no-templates");
            return false;
        }

        EnsureBuckets();

        var matchedAny = false;
        var cursor = CreateCursor(key);
        while (cursor.TryNext(out var template))
        {
            if (!ScriptTextTemplate.TryMatchParts(template.Parts, key, out var captures))
            {
                continue;
            }

            matchedAny = true;
            var candidate = resolve(template.Chinese, captures, template.ParameterIndices, template.MacroTemplate);
            if (!string.IsNullOrEmpty(candidate))
            {
                trace?.Step("addon.template", "hit", template.Template);
                resolved = candidate;
                return true;
            }
        }

        trace?.Step("addon.template", matchedAny ? "unresolved" : "miss");
        return false;
    }

    /// <summary>
    /// True when an Addon row could hold this prompt: some template's literal prefix matches the
    /// start of the text. False means the dumps have no row for it at all, which is what a live
    /// client newer than the data looks like.
    /// </summary>
    public bool HasPromptLike(string key, int prefixLength)
    {
        if (prefixLength <= 0 || key.Length < prefixLength)
            return false;

        EnsureBuckets();
        if (!_prefixBuckets.TryGetValue(key[0], out var bucket))
            return false;

        var prefix = key.AsSpan(0, prefixLength);
        foreach (var template in bucket)
        {
            if (template.Template.AsSpan().StartsWith(prefix, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Adds the template built from the row's raw SeString, which keeps the parameter indices the
    /// game fills. Short unanchored templates are dropped because "Enter *" would match unrelated
    /// prompts; templates anchored on both ends (such as "Discard *?") are safe down to 6 chars.
    /// </summary>
    public void AddParameterized(AddonParameterTemplate template, string chinese, string? macro)
    {
        if (!MeetsLiteralThreshold(template.Template))
            return;

        AddTemplate(template.Template, chinese, template.ParameterIndices, macro);
    }

    /// <summary>
    /// Adds templates for an English Addon line whose values are blanks, <c>UNKNOWN</c>, literal
    /// <c>?</c>, sample dates, or sample zeros rather than raw SeString macros.
    /// </summary>
    public void AddPromptVariants(string english, string chinese, string? macro)
    {
        if (english.Contains("UNKNOWN", StringComparison.Ordinal))
        {
            var template = ScriptTextTemplate.BuildFromPlainText(english);
            if (ScriptTextTemplate.CanIdentify(template))
                AddTemplate(template, chinese, null, macro);

            var loose = ScriptTextTemplate.BuildLooseFromPlainText(english);
            if (ScriptTextTemplate.CanIdentify(loose)
                && !string.Equals(loose, template, StringComparison.Ordinal))
            {
                AddTemplate(loose, chinese, null, macro);
            }

            // A prompt with several lines can change which detail lines the game shows. Match
            // the first line and let the trailing wildcard cover the rest.
            var firstLineEnd = english.IndexOf('\n');
            if (firstLineEnd > 0 && firstLineEnd < english.Length - 1)
            {
                var firstLine = english[..firstLineEnd].Trim();
                var prefix = ScriptTextTemplate.BuildLooseFromPlainText(firstLine)
                             + ScriptTextTemplate.Wildcard;
                if (ScriptTextTemplate.CanIdentify(prefix))
                    AddTemplate(prefix, chinese, null, macro);
            }
        }

        // Blank placeholders in the English Addon row become double spaces. For rows without
        // runtime parameters, keep the word-gap template so single-space insertions still match.
        // For rows with runtime parameters, build one combined placeholder template below so each
        // dynamic span is captured cleanly without inflating the template count.
        var hasRuntimeParams = HasRuntimeParameters(chinese);
        if (!hasRuntimeParams && english.Contains("  ", StringComparison.Ordinal))
        {
            var wordTemplate = ScriptTextTemplate.BuildWordGapTemplate(english);
            if (ScriptTextTemplate.CanIdentify(wordTemplate))
                AddTemplate(wordTemplate, chinese, null, macro);
        }

        if (!hasRuntimeParams)
            return;

        // Build a single combined dump-placeholder template when English rows flattened macros into
        // blank gaps ("  "), literal " ?", sample dates/clocks, or standalone "0".
        var normalized = MacroNormalizer.NormalizeKey(english);
        if (normalized.Length == 0)
            return;

        var candidate = english.Contains("  ", StringComparison.Ordinal)
            ? ScriptTextTemplate.BuildBlankGapTemplate(english)
            : normalized;
        var changed = candidate.Contains(ScriptTextTemplate.Wildcard);

        if (candidate.Contains(" ?", StringComparison.Ordinal))
        {
            var replaced = SpaceBeforeQuestionPlaceholder().Replace(
                candidate,
                $"{ScriptTextTemplate.Wildcard}?");
            if (!string.Equals(replaced, candidate, StringComparison.Ordinal))
            {
                candidate = replaced;
                changed = true;
            }
        }

        if (candidate.Contains(" .", StringComparison.Ordinal))
        {
            var replaced = SpaceBeforePeriodPlaceholder().Replace(
                candidate,
                $"{ScriptTextTemplate.Wildcard}.");
            if (!string.Equals(replaced, candidate, StringComparison.Ordinal))
            {
                candidate = replaced;
                changed = true;
            }
        }

        if (candidate.Contains("“”", StringComparison.Ordinal))
        {
            candidate = candidate.Replace("“”", $"“{ScriptTextTemplate.Wildcard}”", StringComparison.Ordinal);
            changed = true;
        }

        if (chinese.Contains("<Time(", StringComparison.OrdinalIgnoreCase))
        {
            var replaced = SampleDatePattern().Replace(candidate, ScriptTextTemplate.WildcardString);
            replaced = SampleClockPattern().Replace(replaced, ScriptTextTemplate.WildcardString);
            if (!string.Equals(replaced, candidate, StringComparison.Ordinal))
            {
                candidate = replaced;
                changed = true;
            }
        }

        if (chinese.Contains("IntegerParameter(", StringComparison.Ordinal)
            || chinese.Contains("<Format(", StringComparison.Ordinal))
        {
            var replaced = StandaloneZeroPattern().Replace(candidate, ScriptTextTemplate.WildcardString);
            if (!string.Equals(replaced, candidate, StringComparison.Ordinal))
            {
                candidate = replaced;
                changed = true;
            }
        }

        if (changed)
        {
            candidate = CollapseAdjacentWildcards(candidate);
            if (MeetsLiteralThreshold(candidate))
                AddTemplate(candidate, chinese, null, macro);
        }
    }

    /// <summary>
    /// Orders templates from the most literal text to the least. A template with fewer wildcards
    /// wins a tie, because it allows less text to vary.
    /// </summary>
    public void SortTemplates()
    {
        _templates.Sort(CompareTemplates);
        RebuildBuckets();
    }

    private static bool MeetsLiteralThreshold(string template)
    {
        if (!ScriptTextTemplate.CanIdentify(template))
            return false;

        var literalLength = ScriptTextTemplate.LiteralLength(template);
        var anchoredBothEnds = template.Length >= 2
                               && template[0] != ScriptTextTemplate.Wildcard
                               && template[^1] != ScriptTextTemplate.Wildcard;
        return literalLength >= (anchoredBothEnds ? MinAnchoredLiteralLength : MinUnanchoredLiteralLength);
    }

    private static string CollapseAdjacentWildcards(string template)
    {
        while (template.Contains(DoubleWildcard, StringComparison.Ordinal))
            template = template.Replace(DoubleWildcard, ScriptTextTemplate.WildcardString, StringComparison.Ordinal);

        return template;
    }

    private void AddTemplate(string template, string chinese, int[]? indices, string? macro)
    {
        if (!ScriptTextTemplate.CanIdentify(template))
            return;

        if (_templateKeys.Add((template, chinese)))
        {
            _templates.Add(CreateTemplate(template, chinese, indices, macro));
            _bucketsDirty = true;
        }
    }

    private static AddonTemplate CreateTemplate(string template, string chinese, int[]? indices, string? macro)
    {
        var wildcards = CountWildcards(template);
        return new AddonTemplate(
            template,
            template.Split(ScriptTextTemplate.Wildcard),
            template.Length - wildcards,
            wildcards,
            chinese,
            indices,
            macro);
    }

    private void EnsureBuckets()
    {
        if (_bucketsDirty)
            SortTemplates();
    }

    private void RebuildBuckets()
    {
        _prefixBuckets.Clear();
        _wildcardTemplates.Clear();

        foreach (var template in _templates)
        {
            if (template.Template.Length == 0 || template.Template[0] == ScriptTextTemplate.Wildcard)
            {
                _wildcardTemplates.Add(template);
                continue;
            }

            var first = template.Template[0];
            if (!_prefixBuckets.TryGetValue(first, out var bucket))
            {
                bucket = [];
                _prefixBuckets[first] = bucket;
            }

            bucket.Add(template);
        }

        _bucketsDirty = false;
    }

    /// <summary>
    /// Creates a zero-allocation cursor that yields candidates from the matching first-character
    /// bucket merged with wildcard-leading templates in global <see cref="CompareTemplates"/> order.
    /// </summary>
    private CandidateCursor CreateCursor(string key)
    {
        _prefixBuckets.TryGetValue(key[0], out var bucket);
        return new CandidateCursor(bucket, _wildcardTemplates);
    }

    private ref struct CandidateCursor(List<AddonTemplate>? bucket, List<AddonTemplate> wildcards)
    {
        private readonly List<AddonTemplate>? _bucket = bucket;
        private readonly List<AddonTemplate> _wildcards = wildcards;
        private int _bucketIndex;
        private int _wildcardIndex;

        public bool TryNext(out AddonTemplate current)
        {
            var hasBucket = _bucket is not null && _bucketIndex < _bucket.Count;
            var hasWildcard = _wildcardIndex < _wildcards.Count;

            if (hasBucket && hasWildcard)
            {
                var left = _bucket![_bucketIndex];
                var right = _wildcards[_wildcardIndex];
                if (CompareTemplates(left, right) <= 0)
                {
                    _bucketIndex++;
                    current = left;
                }
                else
                {
                    _wildcardIndex++;
                    current = right;
                }

                return true;
            }

            if (hasBucket)
            {
                current = _bucket![_bucketIndex++];
                return true;
            }

            if (hasWildcard)
            {
                current = _wildcards[_wildcardIndex++];
                return true;
            }

            current = default;
            return false;
        }
    }

    private static int CompareTemplates(AddonTemplate left, AddonTemplate right)
    {
        var literal = right.LiteralLength.CompareTo(left.LiteralLength);
        if (literal != 0)
            return literal;

        var wildcards = left.WildcardCount.CompareTo(right.WildcardCount);
        if (wildcards != 0)
            return wildcards;

        var templateOrder = string.CompareOrdinal(left.Template, right.Template);
        return templateOrder != 0
            ? templateOrder
            : string.CompareOrdinal(left.Chinese, right.Chinese);
    }

    private static int CountWildcards(string template)
    {
        var count = 0;
        foreach (var character in template)
        {
            if (character == ScriptTextTemplate.Wildcard)
                count++;
        }

        return count;
    }

    public void WriteTo(BinaryWriter writer)
    {
        IndexCacheFormat.WriteStrings(writer, _labels);

        writer.Write(_templates.Count);
        foreach (var template in _templates)
            WriteTemplate(writer, template);

        writer.Write(_parameterizedExact.Count);
        foreach (var (key, list) in _parameterizedExact)
        {
            writer.Write(key);
            writer.Write(list.Count);
            foreach (var template in list)
                WriteTemplate(writer, template);
        }
    }

    public void ReadFrom(BinaryReader reader, Dictionary<string, string>? internPool = null)
    {
        IndexCacheFormat.ReadStrings(reader, _labels, internValues: internPool);

        var count = IndexCacheFormat.ReadCount(reader, IndexCacheFormat.MaxEntries, minBytesPerItem: 7);
        _templates.EnsureCapacity(_templates.Count + count);
        _templateKeys.EnsureCapacity(_templateKeys.Count + count);
        for (var i = 0; i < count; i++)
        {
            var template = ReadTemplate(reader);
            if (!ScriptTextTemplate.CanIdentify(template.Template))
                continue;

            _templates.Add(template);
            _templateKeys.Add((template.Template, template.Chinese));
        }

        var exactCount = IndexCacheFormat.ReadCount(reader, IndexCacheFormat.MaxEntries, minBytesPerItem: 5);
        _parameterizedExact.EnsureCapacity(_parameterizedExact.Count + exactCount);
        for (var i = 0; i < exactCount; i++)
        {
            var key = reader.ReadString();
            var listCount = IndexCacheFormat.ReadCount(reader, IndexCacheFormat.MaxSubItems, minBytesPerItem: 7);
            var list = new List<AddonTemplate>(listCount);
            for (var j = 0; j < listCount; j++)
                list.Add(ReadTemplate(reader));

            _parameterizedExact[key] = list;
        }

        RebuildBuckets();
    }

    private static void WriteTemplate(BinaryWriter writer, AddonTemplate template)
    {
        writer.Write(template.Template);
        writer.Write(template.Chinese);
        writer.Write(template.MacroTemplate is not null);
        if (template.MacroTemplate is not null)
            writer.Write(template.MacroTemplate);

        if (template.ParameterIndices is null)
        {
            writer.Write(-1);
            return;
        }

        writer.Write(template.ParameterIndices.Length);
        foreach (var index in template.ParameterIndices)
            writer.Write(index);
    }

    private static AddonTemplate ReadTemplate(BinaryReader reader)
    {
        var template = reader.ReadString();
        var chinese = reader.ReadString();
        var macro = reader.ReadBoolean() ? reader.ReadString() : null;
        var length = reader.ReadInt32();

        int[]? indices = null;
        if (length < -1 || length > IndexCacheFormat.MaxSubItems)
            throw new InvalidDataException($"Addon template parameter count {length} is out of bounds.");

        if (length >= 0)
        {
            if (reader.BaseStream.CanSeek)
            {
                var remaining = reader.BaseStream.Length - reader.BaseStream.Position;
                if ((long)length * sizeof(int) > remaining)
                    throw new InvalidDataException($"Addon template parameter count {length} exceeds remaining stream length ({remaining}).");
            }

            indices = new int[length];
            for (var j = 0; j < length; j++)
                indices[j] = reader.ReadInt32();
        }

        return CreateTemplate(template, chinese, indices, macro);
    }

    private readonly record struct AddonTemplate(
        string Template,
        string[] Parts,
        int LiteralLength,
        int WildcardCount,
        string Chinese,
        int[]? ParameterIndices,
        string? MacroTemplate);
}
