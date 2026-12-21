namespace Sinophone.Handlers;

/// <summary>
/// Parses dates, clock times, and weekdays from live rendered Addon prompts and substitutes the
/// <c>TopLevelParameter(215..222)</c> registers populated by <c>&lt;Time(...)/&gt;</c> macros.
/// </summary>
internal static partial class AddonTimeParser
{
    [GeneratedRegex(@"<\s*Time\([^<>]*\)\s*/>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex TimeSetterRegex();

    [GeneratedRegex(@"<(Value|TwoDigitValue)>TopLevelParameter\((\d+)\)</\1>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex TimeValueRegex();

    [GeneratedRegex(@"TopLevelParameter\((\d+)\)", RegexOptions.CultureInvariant)]
    private static partial Regex BareTopLevelParameterRegex();

    /// <summary>
    /// A numeric calendar date using a consistent separator: slash dates with or without a year
    /// (8/27, 27/8, 8/27/2026, 2026/8/27), or 3-part hyphen/dot dates with a 4-digit year
    /// (2026-08-27, 27.08.2026). Rejects 2-part version/decimal numbers (7.2), semver (7.2.1),
    /// and plain hyphen ranges (10-12).
    /// </summary>
    [GeneratedRegex(
        @"(?<![\d/.-])(?:(\d{4})([/.-])(\d{1,2})\2(\d{1,2})|(\d{1,2})/(\d{1,2})(?:/(\d{4}|\d{2}))?|(\d{1,2})([.-])(\d{1,2})\9(\d{4}))(?![\d/-]|\.\d)",
        RegexOptions.CultureInvariant)]
    private static partial Regex NumericDateRegex();

    [GeneratedRegex(@"(?:(\d{4})年)?(\d{1,2})月(\d{1,2})日", RegexOptions.CultureInvariant)]
    private static partial Regex JapaneseDateRegex();

    [GeneratedRegex(
        @"(?<![\d:])(?:(?:(午前|午後)\s*)?(\d{1,2})(?::(\d{2})(?::(\d{2}))?|時(\d{1,2})?分?)(?:\s*([aApP])\.?\s*[mM]\.?(?![A-Za-z]))?|(\d{1,2})\s*([aApP])\.?\s*[mM]\.?(?![A-Za-z]))",
        RegexOptions.CultureInvariant)]
    private static partial Regex ClockValueRegex();

    [GeneratedRegex(@"\b(Sunday|Monday|Tuesday|Wednesday|Thursday|Friday|Saturday)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex EnglishWeekdayRegex();

    /// <summary>
    /// Fills the date and time values a Chinese Addon row draws from one or more SetTime
    /// macros. Processes each <c>&lt;Time(...)/&gt;</c> segment sequentially so prompts with a
    /// start and end time fill both timestamps accurately. Returns false when a value the row
    /// needs is not in the English line, because a half-filled date reads worse than the English.
    /// </summary>
    internal static bool TryResolveTimeValues(
        string chinese,
        string liveEnglish,
        DateTime now,
        out string resolved)
    {
        if (!chinese.Contains("TopLevelParameter(", StringComparison.Ordinal))
        {
            resolved = TimeSetterRegex().Replace(chinese, string.Empty);
            return true;
        }

        var dates = ReadAllDates(liveEnglish, now);
        var clocks = ReadAllClocks(liveEnglish);
        var weekdays = ReadAllWeekdays(liveEnglish);

        var setterMatches = TimeSetterRegex().Matches(chinese);
        if (setterMatches.Count <= 1)
        {
            var stripped = TimeSetterRegex().Replace(chinese, string.Empty);
            var date = dates.Count > 0 ? dates[0] : (DateTime?)null;
            var clock = clocks.Count > 0 ? clocks[0] : ((int, int, int)?)null;
            var weekday = weekdays.Count > 0 ? weekdays[0] : (int?)null;
            return TryResolveTimeSegment(stripped, date, clock, weekday, out resolved);
        }

        var builder = new StringBuilder(chinese.Length);
        var pos = 0;
        var segmentIndex = -1;

        for (var i = 0; i <= setterMatches.Count; i++)
        {
            var segEnd = i < setterMatches.Count ? setterMatches[i].Index : chinese.Length;
            var segment = chinese[pos..segEnd];

            if (segment.Contains("TopLevelParameter(", StringComparison.Ordinal))
            {
                var idx = Math.Max(0, segmentIndex);
                // Reuse the single date only for same-day multi-clock ranges ("8/27 10:00 - 12:00").
                // Never duplicate a missing clock or weekday onto a later timestamp segment.
                DateTime? date = idx < dates.Count
                    ? dates[idx]
                    : dates.Count == 1 && clocks.Count > 1 ? dates[0] : null;
                (int Hour, int Minute, int Second)? clock = idx < clocks.Count ? clocks[idx] : null;
                int? weekday = idx < weekdays.Count ? weekdays[idx] : null;
                if (!TryResolveTimeSegment(segment, date, clock, weekday, out var resolvedSegment))
                {
                    resolved = chinese;
                    return false;
                }

                builder.Append(resolvedSegment);
            }
            else
            {
                builder.Append(segment);
            }

            if (i < setterMatches.Count)
            {
                pos = setterMatches[i].Index + setterMatches[i].Length;
                segmentIndex++;
            }
        }

        resolved = builder.ToString();
        return true;
    }

    private static bool TryResolveTimeSegment(
        string segment,
        DateTime? date,
        (int Hour, int Minute, int Second)? clock,
        int? weekday,
        out string resolved)
    {
        var missing = false;
        resolved = TimeValueRegex().Replace(segment, match =>
        {
            var value = ReadTopLevelValue(match.Groups[2].Value, date, clock, weekday);
            if (value is null)
            {
                missing = true;
                return match.Value;
            }

            return string.Equals(match.Groups[1].Value, "TwoDigitValue", StringComparison.OrdinalIgnoreCase)
                ? value.PadLeft(2, '0')
                : value;
        });

        if (missing)
            return false;

        if (resolved.Contains("TopLevelParameter(", StringComparison.Ordinal))
        {
            resolved = BareTopLevelParameterRegex().Replace(resolved, match =>
            {
                var value = ReadTopLevelValue(match.Groups[1].Value, date, clock, weekday);
                if (value is null)
                {
                    missing = true;
                    return match.Value;
                }

                return value;
            });
        }

        return !missing;
    }

    private static List<DateTime> ReadAllDates(string text, DateTime now)
    {
        var result = new List<DateTime>(2);

        foreach (System.Text.RegularExpressions.Match japanese in JapaneseDateRegex().Matches(text))
        {
            var hasYear = japanese.Groups[1].Success;
            var year = hasYear ? int.Parse(japanese.Groups[1].Value) : now.Year;
            var built = BuildDate(
                year,
                int.Parse(japanese.Groups[2].Value),
                int.Parse(japanese.Groups[3].Value),
                hasYear,
                now);
            if (built.HasValue)
                result.Add(built.Value);
        }

        if (result.Count > 0)
            return result;

        foreach (System.Text.RegularExpressions.Match match in NumericDateRegex().Matches(text))
        {
            int numericYear;
            int first;
            int second;
            bool numericHasYear;
            var yearFirst = match.Groups[1].Success;

            if (yearFirst)
            {
                numericYear = int.Parse(match.Groups[1].Value);
                first = int.Parse(match.Groups[3].Value);
                second = int.Parse(match.Groups[4].Value);
                numericHasYear = true;
            }
            else if (match.Groups[5].Success)
            {
                first = int.Parse(match.Groups[5].Value);
                second = int.Parse(match.Groups[6].Value);
                numericHasYear = match.Groups[7].Success;
                numericYear = numericHasYear ? int.Parse(match.Groups[7].Value) : now.Year;
                if (numericHasYear && numericYear < 100)
                    numericYear += 2000;
            }
            else
            {
                first = int.Parse(match.Groups[8].Value);
                second = int.Parse(match.Groups[10].Value);
                numericYear = int.Parse(match.Groups[11].Value);
                numericHasYear = true;
            }

            // The English client writes the month first; a number above 12 marks day-first form.
            var month = first;
            var day = second;
            if (!yearFirst && first > 12)
            {
                month = second;
                day = first;
            }

            var built = BuildDate(numericYear, month, day, numericHasYear, now);
            if (built.HasValue)
                result.Add(built.Value);
        }

        return result;
    }

    private static DateTime? BuildDate(int year, int month, int day, bool hasYear, DateTime now)
    {
        if (year is < 1900 or > 2100 || month is < 1 or > 12 || day is < 1 or > 31)
            return null;

        if (day > DateTime.DaysInMonth(year, month))
            return null;

        var date = new DateTime(year, month, day);
        if (!hasYear && date < now.Date)
            date = date.AddYears(1);

        return date;
    }

    private static List<(int Hour, int Minute, int Second)> ReadAllClocks(string text)
    {
        var result = new List<(int Hour, int Minute, int Second)>(2);

        foreach (System.Text.RegularExpressions.Match match in ClockValueRegex().Matches(text))
        {
            int hour;
            int minute;
            int second;
            bool morning;
            bool afternoon;

            if (match.Groups[7].Success)
            {
                hour = int.Parse(match.Groups[7].Value);
                minute = 0;
                second = 0;
                var meridiem = char.ToLowerInvariant(match.Groups[8].Value[0]);
                morning = meridiem == 'a';
                afternoon = meridiem == 'p';
            }
            else
            {
                hour = int.Parse(match.Groups[2].Value);
                minute = match.Groups[3].Success
                    ? int.Parse(match.Groups[3].Value)
                    : match.Groups[5].Success ? int.Parse(match.Groups[5].Value) : 0;
                second = match.Groups[4].Success ? int.Parse(match.Groups[4].Value) : 0;

                morning = string.Equals(match.Groups[1].Value, "午前", StringComparison.Ordinal)
                          || (match.Groups[6].Success
                              && char.ToLowerInvariant(match.Groups[6].Value[0]) == 'a');
                afternoon = string.Equals(match.Groups[1].Value, "午後", StringComparison.Ordinal)
                            || (match.Groups[6].Success
                                && char.ToLowerInvariant(match.Groups[6].Value[0]) == 'p');
            }

            if (morning)
                hour %= 12;
            else if (afternoon)
                hour = (hour % 12) + 12;

            if (hour > 23 || minute > 59 || second > 59)
                continue;

            result.Add((hour, minute, second));
        }

        return result;
    }

    private static List<int> ReadAllWeekdays(string text)
    {
        var result = new List<int>(2);
        foreach (System.Text.RegularExpressions.Match match in EnglishWeekdayRegex().Matches(text))
        {
            var day = match.Groups[1].Value.ToLowerInvariant() switch
            {
                "sunday" => 1,
                "monday" => 2,
                "tuesday" => 3,
                "wednesday" => 4,
                "thursday" => 5,
                "friday" => 6,
                "saturday" => 7,
                _ => 0,
            };

            if (day > 0)
                result.Add(day);
        }

        return result;
    }

    /// <summary>
    /// Reads one date or clock value by its TopLevelParameter index. The SetTime
    /// macro sets 222 year, 221 month, 220 weekday, 219 day, 218 hour, 217 minute,
    /// 216 second and 215 millisecond.
    /// </summary>
    private static string? ReadTopLevelValue(
        string indexText,
        DateTime? date,
        (int Hour, int Minute, int Second)? clock,
        int? weekday)
    {
        if (!int.TryParse(indexText, out var index))
            return null;

        if (index is 215 or 216 or 217 or 218)
        {
            if (clock is not { } clockTime)
                return null;

            return index switch
            {
                215 => "0",
                216 => clockTime.Second.ToString(),
                217 => clockTime.Minute.ToString(),
                _ => clockTime.Hour.ToString(),
            };
        }

        if (index == 220 && date is null && weekday is { } parsedWeekday)
            return parsedWeekday.ToString();

        if (date is not { } parsedDate)
            return null;

        return index switch
        {
            219 => parsedDate.Day.ToString(),
            220 => ((int)parsedDate.DayOfWeek + 1).ToString(),
            221 => parsedDate.Month.ToString(),
            222 => parsedDate.Year.ToString(),
            _ => null,
        };
    }
}
