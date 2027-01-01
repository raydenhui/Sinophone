using System.Globalization;

namespace Sinophone.Handlers;

/// <summary>
/// Parses dates, clock times, and weekdays from live rendered Addon prompts and substitutes the
/// <c>TopLevelParameter(215..222)</c> registers populated by <c>&lt;Time(...)/&gt;</c> macros.
/// </summary>
internal static partial class AddonTimeParser
{
    private readonly record struct ParsedDate(DateTime Date, bool HasYear);

    [GeneratedRegex(@"<\s*Time\([^<>]*\)\s*/>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex TimeSetterRegex();

    [GeneratedRegex(@"<(Value|TwoDigitValue)>TopLevelParameter\(([0-9]+)\)</\1>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex TimeValueRegex();

    [GeneratedRegex(@"TopLevelParameter\(([0-9]+)\)", RegexOptions.CultureInvariant)]
    private static partial Regex BareTopLevelParameterRegex();

    /// <summary>
    /// A numeric calendar date using a consistent separator: slash dates with or without a year
    /// (8/27, 27/8, 8/27/2026, 2026/8/27), or 3-part hyphen/dot dates with a 4-digit year
    /// (2026-08-27, 27.08.2026). Rejects 2-part version/decimal numbers (7.2), semver (7.2.1),
    /// and plain hyphen ranges (10-12).
    /// </summary>
    [GeneratedRegex(
        @"(?<![0-9/.-])(?:([0-9]{4})([/.-])([0-9]{1,2})\2([0-9]{1,2})|([0-9]{1,2})/([0-9]{1,2})(?:/([0-9]{4}|[0-9]{2}))?|([0-9]{1,2})([.-])([0-9]{1,2})\9([0-9]{4}))(?![0-9/-]|\.[0-9])",
        RegexOptions.CultureInvariant)]
    private static partial Regex NumericDateRegex();

    [GeneratedRegex(@"(?:([0-9]{4})年)?([0-9]{1,2})月([0-9]{1,2})日", RegexOptions.CultureInvariant)]
    private static partial Regex JapaneseDateRegex();

    [GeneratedRegex(
        @"(?<![0-9:：])(?:(?:(午前|午後)\s*)?([0-9]{1,2})(?:[:：]([0-9]{2})(?:[:：]([0-9]{2}))?|時(?!間)(?:([0-9]{1,2})分?)?)(?:\s*([aApP])\.?\s*[mM]\.?(?![A-Za-z]))?|([0-9]{1,2})\s*([aApP])\.?\s*[mM]\.?(?![A-Za-z])|([0-9]{1,2})\s*[hH]\s*([0-9]{2})(?![0-9A-Za-z])|([0-9]{1,2})(?:[:.]([0-9]{2}))?\s*Uhr(?![A-Za-z]))",
        RegexOptions.CultureInvariant)]
    private static partial Regex ClockValueRegex();

    [GeneratedRegex(
        @"\b(Sunday|Monday|Tuesday|Wednesday|Thursday|Friday|Saturday|Sonntag|Montag|Dienstag|Mittwoch|Donnerstag|Freitag|Samstag|dimanche|lundi|mardi|mercredi|jeudi|vendredi|samedi)\b|(日曜日|月曜日|火曜日|水曜日|木曜日|金曜日|土曜日)|[(（]([日月火水木金土])[)）]",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex WeekdayRegex();

    /// <summary>
    /// Converts Unicode fullwidth ASCII digits (<c>０-９</c>) to ASCII (<c>0-9</c>), returning the
    /// original string instance without allocating when no fullwidth digits are present.
    /// </summary>
    internal static string NormalizeFullwidthDigits(string text)
    {
        var first = -1;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] is >= '０' and <= '９')
            {
                first = i;
                break;
            }
        }

        if (first < 0)
            return text;

        var chars = text.ToCharArray();
        for (var i = first; i < chars.Length; i++)
        {
            if (chars[i] is >= '０' and <= '９')
                chars[i] = (char)('0' + (chars[i] - '０'));
        }

        return new string(chars);
    }

    /// <summary>
    /// Fills the date and time values a Chinese Addon row draws from one or more SetTime
    /// macros. Processes each <c>&lt;Time(...)/&gt;</c> segment sequentially so prompts with a
    /// start and end time fill both timestamps accurately. Returns false when a value the row
    /// needs is not in the live line, because a half-filled date reads worse than the source.
    /// </summary>
    internal static bool TryResolveTimeValues(
        string chinese,
        string liveEnglish,
        DateTime now,
        out string resolved,
        ClientLanguage clientLanguage = ClientLanguage.English)
    {
        if (!chinese.Contains("TopLevelParameter(", StringComparison.Ordinal))
        {
            resolved = TimeSetterRegex().Replace(chinese, string.Empty);
            return true;
        }

        var normalizedLive = NormalizeFullwidthDigits(liveEnglish);
        var dates = ReadAllDates(normalizedLive, now, clientLanguage);
        var clocks = ReadAllClocks(normalizedLive);
        var weekdays = ReadAllWeekdays(normalizedLive);

        var setterMatches = TimeSetterRegex().Matches(chinese);
        if (setterMatches.Count <= 1)
        {
            var stripped = TimeSetterRegex().Replace(chinese, string.Empty);
            var date = dates.Count > 0 ? dates[0] : (ParsedDate?)null;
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
                ParsedDate? date = idx < dates.Count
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
        ParsedDate? date,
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

    private static bool TryParseAsciiInt(string value, out int parsed)
        => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out parsed);

    private static List<ParsedDate> ReadAllDates(string text, DateTime now, ClientLanguage clientLanguage)
    {
        var result = new List<ParsedDate>(2);

        foreach (System.Text.RegularExpressions.Match japanese in JapaneseDateRegex().Matches(text))
        {
            var hasYear = japanese.Groups[1].Success;
            var year = now.Year;
            if (hasYear && !TryParseAsciiInt(japanese.Groups[1].Value, out year))
                continue;
            if (!TryParseAsciiInt(japanese.Groups[2].Value, out var month)
                || !TryParseAsciiInt(japanese.Groups[3].Value, out var day))
            {
                continue;
            }

            var built = BuildDate(year, month, day, hasYear, now);
            if (built.HasValue)
                result.Add(new ParsedDate(built.Value, hasYear));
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
            var isDot = false;

            if (yearFirst)
            {
                if (!TryParseAsciiInt(match.Groups[1].Value, out numericYear)
                    || !TryParseAsciiInt(match.Groups[3].Value, out first)
                    || !TryParseAsciiInt(match.Groups[4].Value, out second))
                {
                    continue;
                }

                numericHasYear = true;
            }
            else if (match.Groups[5].Success)
            {
                if (!TryParseAsciiInt(match.Groups[5].Value, out first)
                    || !TryParseAsciiInt(match.Groups[6].Value, out second))
                {
                    continue;
                }

                numericHasYear = match.Groups[7].Success;
                numericYear = now.Year;
                if (numericHasYear && !TryParseAsciiInt(match.Groups[7].Value, out numericYear))
                    continue;
                if (numericHasYear && numericYear < 100)
                    numericYear += 2000;
            }
            else
            {
                if (!TryParseAsciiInt(match.Groups[8].Value, out first)
                    || !TryParseAsciiInt(match.Groups[10].Value, out second)
                    || !TryParseAsciiInt(match.Groups[11].Value, out numericYear))
                {
                    continue;
                }

                isDot = string.Equals(match.Groups[9].Value, ".", StringComparison.Ordinal);
                numericHasYear = true;
            }

            var month = first;
            var day = second;
            if (!yearFirst)
            {
                var dayFirst = isDot || clientLanguage is ClientLanguage.German or ClientLanguage.French;
                if (dayFirst)
                {
                    month = second;
                    day = first;
                    if (second > 12 && first <= 12)
                    {
                        month = first;
                        day = second;
                    }
                }
                else if (first > 12)
                {
                    month = second;
                    day = first;
                }
            }

            var built = BuildDate(numericYear, month, day, numericHasYear, now);
            if (built.HasValue)
                result.Add(new ParsedDate(built.Value, numericHasYear));
        }

        return result;
    }

    private static DateTime? BuildDate(int year, int month, int day, bool hasYear, DateTime now)
    {
        if (year is < 1900 or > 2100 || month is < 1 or > 12 || day is < 1 or > 31)
            return null;

        if (!hasYear && month == 2 && day == 29)
        {
            for (var candidateYear = now.Year; candidateYear <= now.Year + 8; candidateYear++)
            {
                if (DateTime.IsLeapYear(candidateYear))
                {
                    var leapDate = new DateTime(candidateYear, 2, 29);
                    if (leapDate >= now.Date)
                        return leapDate;
                }
            }

            return null;
        }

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
            var minute = 0;
            var second = 0;
            var morning = false;
            var afternoon = false;
            var hasLatinMeridiem = false;
            var hasJapaneseMeridiem = false;

            if (match.Groups[7].Success)
            {
                if (!TryParseAsciiInt(match.Groups[7].Value, out hour))
                    continue;
                var meridiem = char.ToLowerInvariant(match.Groups[8].Value[0]);
                morning = meridiem == 'a';
                afternoon = meridiem == 'p';
                hasLatinMeridiem = true;
            }
            else if (match.Groups[9].Success)
            {
                if (!TryParseAsciiInt(match.Groups[9].Value, out hour)
                    || !TryParseAsciiInt(match.Groups[10].Value, out minute))
                {
                    continue;
                }
            }
            else if (match.Groups[11].Success)
            {
                if (!TryParseAsciiInt(match.Groups[11].Value, out hour))
                    continue;
                if (match.Groups[12].Success && !TryParseAsciiInt(match.Groups[12].Value, out minute))
                    continue;
            }
            else
            {
                if (!TryParseAsciiInt(match.Groups[2].Value, out hour))
                    continue;
                if (match.Groups[3].Success && !TryParseAsciiInt(match.Groups[3].Value, out minute))
                    continue;
                else if (match.Groups[5].Success && !TryParseAsciiInt(match.Groups[5].Value, out minute))
                    continue;
                if (match.Groups[4].Success && !TryParseAsciiInt(match.Groups[4].Value, out second))
                    continue;

                if (match.Groups[1].Success)
                {
                    hasJapaneseMeridiem = true;
                    morning = string.Equals(match.Groups[1].Value, "午前", StringComparison.Ordinal);
                    afternoon = string.Equals(match.Groups[1].Value, "午後", StringComparison.Ordinal);
                }
                else if (match.Groups[6].Success)
                {
                    hasLatinMeridiem = true;
                    var meridiem = char.ToLowerInvariant(match.Groups[6].Value[0]);
                    morning = meridiem == 'a';
                    afternoon = meridiem == 'p';
                }
            }

            if (hasLatinMeridiem && hour is < 1 or > 12)
                continue;
            if (hasJapaneseMeridiem && hour > 12)
                continue;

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
        foreach (System.Text.RegularExpressions.Match match in WeekdayRegex().Matches(text))
        {
            var token = match.Groups[1].Success
                ? match.Groups[1].Value.ToLowerInvariant()
                : match.Groups[2].Success
                    ? match.Groups[2].Value
                    : match.Groups[3].Value;

            var day = token switch
            {
                "sunday" or "sonntag" or "dimanche" or "日曜日" or "日" => 1,
                "monday" or "montag" or "lundi" or "月曜日" or "月" => 2,
                "tuesday" or "dienstag" or "mardi" or "火曜日" or "火" => 3,
                "wednesday" or "mittwoch" or "mercredi" or "水曜日" or "水" => 4,
                "thursday" or "donnerstag" or "jeudi" or "木曜日" or "木" => 5,
                "friday" or "freitag" or "vendredi" or "金曜日" or "金" => 6,
                "saturday" or "samstag" or "samedi" or "土曜日" or "土" => 7,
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
        ParsedDate? date,
        (int Hour, int Minute, int Second)? clock,
        int? weekday)
    {
        if (!TryParseAsciiInt(indexText, out var index))
            return null;

        if (index is 215 or 216 or 217 or 218)
        {
            if (clock is not { } clockTime)
                return null;

            return index switch
            {
                215 => "0",
                216 => clockTime.Second.ToString(CultureInfo.InvariantCulture),
                217 => clockTime.Minute.ToString(CultureInfo.InvariantCulture),
                _ => clockTime.Hour.ToString(CultureInfo.InvariantCulture),
            };
        }

        if (index == 220 && weekday is { } parsedWeekday && (date is null || !date.Value.HasYear))
            return parsedWeekday.ToString(CultureInfo.InvariantCulture);

        if (date is not { } parsedDate)
            return null;

        return index switch
        {
            219 => parsedDate.Date.Day.ToString(CultureInfo.InvariantCulture),
            220 => ((int)parsedDate.Date.DayOfWeek + 1).ToString(CultureInfo.InvariantCulture),
            221 => parsedDate.Date.Month.ToString(CultureInfo.InvariantCulture),
            222 => parsedDate.Date.Year.ToString(CultureInfo.InvariantCulture),
            _ => null,
        };
    }
}
