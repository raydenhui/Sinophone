namespace Sinophone.NativeUi;

public sealed partial class NativeSurfaceLookup
{
    public bool TryResolveStatusTooltip(string? englishText, bool showEnglish, out string formatted)
        => TryResolveStatusTooltip(englishText, translateName: true, translateDescription: true, showEnglish, out formatted);

    public bool TryResolveStatusTooltip(
        string? englishText,
        bool translateName,
        bool translateDescription,
        bool showEnglish,
        out string formatted)
    {
        formatted = string.Empty;
        if (string.IsNullOrWhiteSpace(englishText) || (!translateName && !translateDescription))
            return false;

        var newlineIndex = englishText.IndexOfAny(['\r', '\n']);
        if (newlineIndex <= 0)
            return false;

        var rest = englishText[newlineIndex..];
        if (string.IsNullOrWhiteSpace(rest))
            return false;

        var title = englishText[..newlineIndex].Trim();
        if (title.Length == 0 || !TryLookupStatusTitle(title, rest, out var entry, out var englishTitle))
            return false;

        var titleText = translateName
            ? FormatBilingual(entry.ChineseName, englishTitle, showEnglish)
            : title;

        if (translateDescription && !string.IsNullOrWhiteSpace(entry.CleanDescription))
        {
            formatted = $"{titleText}\n{entry.CleanDescription}";
            return !string.Equals(formatted, englishText, StringComparison.Ordinal);
        }

        formatted = titleText + rest;
        return !string.Equals(formatted, englishText, StringComparison.Ordinal);
    }

    internal static string NormalizeStatusDescription(string? text)
        => WrappedTextNormalizer.NormalizeKey(text);

    private static Dictionary<string, StatusLookupEntry> BuildStatusByChineseName(
        IReadOnlyDictionary<string, StatusLookupEntry> statusByName)
    {
        var byChinese = new Dictionary<string, StatusLookupEntry>(statusByName.Count, StringComparer.Ordinal);
        foreach (var entry in statusByName.Values)
        {
            if (string.IsNullOrWhiteSpace(entry.ChineseName))
                continue;

            if (!byChinese.TryGetValue(entry.ChineseName, out var existing)
                || (string.IsNullOrEmpty(existing.CleanDescription) && !string.IsNullOrEmpty(entry.CleanDescription)))
            {
                byChinese[entry.ChineseName] = entry;
            }
        }

        return byChinese;
    }

    private bool TryLookupStatusTitle(
        string title,
        string rest,
        out StatusLookupEntry entry,
        out string? englishTitle)
    {
        var hasCandidates = _statusCandidatesByEnglish.Count > 0 || _statusCandidatesByChinese.Count > 0;
        string normRest = string.Empty;
        var hasSoftHyphenRest = false;
        string softHyphenRest = string.Empty;
        if (hasCandidates)
        {
            normRest = WrappedTextNormalizer.NormalizeKey(rest);
            if (normRest.Length == 0)
            {
                entry = default;
                englishTitle = null;
                return false;
            }

            hasSoftHyphenRest = WrappedTextNormalizer.TryNormalizeWithoutSoftHyphenWraps(rest, normRest, out softHyphenRest);

            if (_statusCandidatesByEnglish.TryGetValue(title, out var enCandidates)
                && TrySelectStatusCandidate(enCandidates, normRest, hasSoftHyphenRest, softHyphenRest, requiredChineseName: null, out entry))
            {
                englishTitle = string.Equals(title, entry.ChineseName, StringComparison.Ordinal)
                    ? null
                    : title;
                return true;
            }

            if (_statusCandidatesByChinese.TryGetValue(title, out var cnCandidates)
                && TrySelectStatusCandidate(cnCandidates, normRest, hasSoftHyphenRest, softHyphenRest, requiredChineseName: null, out entry))
            {
                englishTitle = null;
                return true;
            }
        }
        else
        {
            if (StatusByName.TryGetValue(title, out entry))
            {
                englishTitle = string.Equals(title, entry.ChineseName, StringComparison.Ordinal)
                    ? null
                    : title;
                return true;
            }

            if (_statusByChineseName.TryGetValue(title, out entry))
            {
                englishTitle = null;
                return true;
            }
        }

        // Mixed mode (StatusNames = NativePage bilingual + StatusDescriptions = InGameText):
        // the live tooltip title is already formatted as "中文 (English)" by the native page.
        if (title.Length >= 5 && title[^1] == ')')
        {
            var hasChineseFallback = false;
            StatusLookupEntry fallbackEntry = default;
            string? fallbackEnglish = null;

            var searchFrom = 0;
            while (searchFrom < title.Length)
            {
                var openIdx = title.IndexOf(" (", searchFrom, StringComparison.Ordinal);
                if (openIdx <= 0)
                    break;

                var prefix = title[..openIdx].Trim();
                var suffix = title[(openIdx + 2)..^1].Trim();
                if (prefix.Length > 0 && suffix.Length > 0)
                {
                    if (hasCandidates)
                    {
                        if (_statusCandidatesByEnglish.TryGetValue(suffix, out var byEnglishCandidates)
                            && TrySelectStatusCandidate(byEnglishCandidates, normRest, hasSoftHyphenRest, softHyphenRest, requiredChineseName: prefix, out var byEnglish))
                        {
                            entry = byEnglish;
                            englishTitle = suffix;
                            return true;
                        }

                        if (_statusCandidatesByChinese.TryGetValue(prefix, out var byChineseCandidates)
                            && ContainsCjk(prefix)
                            && TrySelectStatusCandidate(byChineseCandidates, normRest, hasSoftHyphenRest, softHyphenRest, requiredChineseName: null, out var byChinese))
                        {
                            hasChineseFallback = true;
                            fallbackEntry = byChinese;
                            fallbackEnglish = suffix;
                        }
                    }
                    else
                    {
                        if (StatusByName.TryGetValue(suffix, out var byEnglish)
                            && string.Equals(prefix, byEnglish.ChineseName, StringComparison.Ordinal))
                        {
                            entry = byEnglish;
                            englishTitle = suffix;
                            return true;
                        }

                        // Keep scanning so a later split can match an exact (Chinese, English) pair;
                        // overwriting retains the longest Chinese prefix if we fall back after the loop.
                        if (_statusByChineseName.TryGetValue(prefix, out var byChinese)
                            && ContainsCjk(prefix))
                        {
                            hasChineseFallback = true;
                            fallbackEntry = byChinese;
                            fallbackEnglish = suffix;
                        }
                    }
                }

                searchFrom = openIdx + 2;
            }

            if (hasChineseFallback)
            {
                entry = fallbackEntry;
                englishTitle = fallbackEnglish;
                return true;
            }
        }

        entry = default;
        englishTitle = null;
        return false;
    }

    private static bool TrySelectStatusCandidate(
        StatusCandidate[] candidates,
        string normRest,
        bool hasSoftHyphenRest,
        string softHyphenRest,
        string? requiredChineseName,
        out StatusLookupEntry entry)
    {
        entry = default;
        var hasMatch = false;
        StatusLookupEntry bestMatch = default;

        foreach (var candidate in candidates)
        {
            if (requiredChineseName is not null
                && !string.Equals(candidate.ChineseName, requiredChineseName, StringComparison.Ordinal))
            {
                continue;
            }

            var matchesEnglish = candidate.NormalizedEnglishDescription.Length > 0
                && (string.Equals(candidate.NormalizedEnglishDescription, normRest, StringComparison.Ordinal)
                    || (hasSoftHyphenRest
                        && string.Equals(candidate.NormalizedEnglishDescription, softHyphenRest, StringComparison.Ordinal)));
            var matchesChinese = !matchesEnglish
                && candidate.NormalizedChineseDescription.Length > 0
                && (string.Equals(candidate.NormalizedChineseDescription, normRest, StringComparison.Ordinal)
                    || (hasSoftHyphenRest
                        && string.Equals(candidate.NormalizedChineseDescription, softHyphenRest, StringComparison.Ordinal)));

            if (!matchesEnglish && !matchesChinese)
                continue;

            var matched = new StatusLookupEntry(candidate.ChineseName, candidate.CleanDescription);
            if (!hasMatch || (string.IsNullOrEmpty(bestMatch.CleanDescription) && !string.IsNullOrEmpty(matched.CleanDescription)))
            {
                bestMatch = matched;
                hasMatch = true;
                if (!string.IsNullOrEmpty(bestMatch.CleanDescription))
                    break;
            }
        }

        if (!hasMatch)
            return false;

        entry = bestMatch;
        return true;
    }

    private static bool ContainsCjk(string text)
    {
        foreach (var ch in text)
        {
            if (ch is (>= '\u4E00' and <= '\u9FFF') or (>= '\u3400' and <= '\u4DBF'))
                return true;
        }

        return false;
    }
}
