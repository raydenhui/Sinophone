using System.Text;
using Lumina.Excel;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using Sinophone.Data;
using Sinophone.Native;

namespace Sinophone.NativeUi;

/// <summary>
/// Shared raw EXD cell reading, fallback/OpenCC conversion, text decoding, and macro inspection
/// helpers used by all compatible-native (<c>InGameText</c>) lookup tables.
/// </summary>
internal static class RawLookupHelpers
{
    public static bool TryReadRawCellBytes(
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRaw,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRaw,
        string sheet,
        uint rowId,
        int colIndex,
        ChineseConversion fallbackConversion,
        ChineseConversion outputConversion,
        out byte[] converted)
    {
        converted = [];
        byte[]? rawCell = null;
        var fromFallback = false;

        if (primaryRaw is not null
            && primaryRaw.TryGetValue(sheet, out var primarySheet)
            && primarySheet.TryGetValue(rowId, out var primaryCols)
            && (uint)colIndex < (uint)primaryCols.Length
            && primaryCols[colIndex].Length > 0)
        {
            var candidate = primaryCols[colIndex];
            if (!NativeTextScript.IsProbablyUntranslated(candidate))
                rawCell = candidate;
        }

        if (rawCell is null
            && fallbackRaw is not null
            && fallbackRaw.TryGetValue(sheet, out var fallbackSheet)
            && fallbackSheet.TryGetValue(rowId, out var fallbackCols)
            && (uint)colIndex < (uint)fallbackCols.Length
            && fallbackCols[colIndex].Length > 0)
        {
            var candidate = fallbackCols[colIndex];
            if (!NativeTextScript.IsProbablyUntranslated(candidate))
            {
                rawCell = candidate;
                fromFallback = true;
            }
        }

        if (rawCell is null)
            return false;

        var conversion = TextLanguageHelpers.EffectiveConversion(fromFallback, fallbackConversion, outputConversion);
        var bytes = conversion != ChineseConversion.None
            ? ConvertRawBytes(rawCell, conversion)
            : rawCell;

        if (bytes.Length == 0 || !NativeSeString.TryValidate(bytes, out _))
            return false;

        converted = bytes;
        return true;
    }

    public static byte[] ConvertRawBytes(byte[] bytes, ChineseConversion conversion)
    {
        if (Array.IndexOf(bytes, (byte)0x02) < 0)
            return Encoding.UTF8.GetBytes(ChineseConverter.Convert(Encoding.UTF8.GetString(bytes), conversion));

        return NativeTextScript.ConvertLiterals(bytes, s => ChineseConverter.Convert(s, conversion));
    }

    /// <summary>
    /// Reads a raw cell from primary/fallback sheets, converts it, decodes plain text, and
    /// filters out empty, reserved (<c>_rsv_</c>), or untranslated values.
    /// </summary>
    public static string? TryResolvePlainCell(
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRaw,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRaw,
        string sheet,
        uint rowId,
        int colIndex,
        ChineseConversion fallbackConversion,
        ChineseConversion outputConversion,
        bool rejectRuntimeMacros = false,
        bool allowNewLineMacro = true)
    {
        if (!TryReadRawCellBytes(
                primaryRaw,
                fallbackRaw,
                sheet,
                rowId,
                colIndex,
                fallbackConversion,
                outputConversion,
                out var converted))
        {
            return null;
        }

        if (rejectRuntimeMacros && ContainsRuntimeMacro(converted, allowNewLineMacro))
            return null;

        var clean = DecodeCleanText(converted);
        if (IsReservedOrEmpty(clean) || NativeTextScript.IsProbablyUntranslated(clean.AsSpan()))
            return null;

        return clean;
    }

    /// <summary>
    /// Reads a raw cell and cleans it through <see cref="SeStringTextConverter.ToStoreText"/> and
    /// <see cref="MacroNormalizer.CleanForDisplay"/> (used by quest/duty descriptions that may
    /// carry inline conditional or style macros).
    /// </summary>
    public static string? TryResolveDisplayCell(
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRaw,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRaw,
        string sheet,
        uint rowId,
        int colIndex,
        ChineseConversion fallbackConversion,
        ChineseConversion outputConversion)
    {
        if (!TryReadRawCellBytes(
                primaryRaw,
                fallbackRaw,
                sheet,
                rowId,
                colIndex,
                fallbackConversion,
                outputConversion,
                out var converted))
        {
            return null;
        }

        var clean = DecodeDisplayText(converted);
        if (IsReservedOrEmpty(clean) || NativeTextScript.IsProbablyUntranslated(clean.AsSpan()))
            return null;

        return clean;
    }

    /// <summary>
    /// Enumerates distinct row IDs present in <paramref name="primaryRaw"/> and
    /// <paramref name="fallbackRaw"/> for <paramref name="sheet"/> (primary first).
    /// </summary>
    public static IEnumerable<uint> EnumerateRowIds(
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? primaryRaw,
        IReadOnlyDictionary<string, Dictionary<uint, byte[][]>>? fallbackRaw,
        string sheet,
        bool skipZero = true)
    {
        HashSet<uint>? seen = null;
        if (primaryRaw is not null && primaryRaw.TryGetValue(sheet, out var pMap))
        {
            seen = new HashSet<uint>(pMap.Count);
            foreach (var id in pMap.Keys)
            {
                if ((!skipZero || id != 0) && seen.Add(id))
                    yield return id;
            }
        }

        if (fallbackRaw is not null && fallbackRaw.TryGetValue(sheet, out var fMap))
        {
            seen ??= new HashSet<uint>(fMap.Count);
            foreach (var id in fMap.Keys)
            {
                if ((!skipZero || id != 0) && seen.Add(id))
                    yield return id;
            }
        }
    }

    private static readonly byte[] NewLineMacroBytes = [0x02, (byte)MacroCode.NewLine, 0x01, 0x03];

    public static string DecodeCleanText(ReadOnlySpan<byte> convertedBytes)
    {
        if (convertedBytes.IsEmpty)
            return string.Empty;

        var plain = DecodeSeStringPlainText(convertedBytes);
        return plain.Replace("\r\n", "\n", StringComparison.Ordinal)
                    .Replace('\r', '\n')
                    .Trim();
    }

    public static string DecodeSeStringPlainText(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
            return string.Empty;

        if (!bytes.Contains((byte)0x02) || !NativeSeString.TryValidate(bytes, out _))
        {
            var plain = Encoding.UTF8.GetString(bytes);
            return plain.Contains('\u00A0') ? plain.Replace('\u00A0', ' ') : plain;
        }

        var builder = new StringBuilder(bytes.Length);
        AppendPlainText(builder, new ReadOnlySeStringSpan(bytes));
        return builder.ToString();
    }

    /// <summary>
    /// Encodes a plain string containing <c>\r\n</c>, <c>\r</c>, or <c>\n</c> as a null-terminated
    /// byte buffer where every line break is binary SeString <c>NewLine</c> (<c>02 10 01 03</c>).
    /// </summary>
    public static byte[] EncodeSeStringWithNewLines(string text)
    {
        if (string.IsNullOrEmpty(text))
            return [0];

        var byteCount = MeasureTranslatedSeStringBytes(text);
        var output = new byte[byteCount + 1];
        WriteTranslatedSeStringBytes(text, output);
        return output;
    }

    /// <summary>
    /// Measures the UTF-8 byte length of <paramref name="text"/> with every <c>\r\n</c>,
    /// <c>\r</c>, or <c>\n</c> counted as a 4-byte binary SeString <c>NewLine</c> macro.
    /// </summary>
    public static int MeasureTranslatedSeStringBytes(string text)
    {
        if (text.IndexOfAny(['\r', '\n']) < 0)
            return Encoding.UTF8.GetByteCount(text);

        var bytes = 0;
        var pos = 0;
        while (pos < text.Length)
        {
            var nlRel = text.AsSpan(pos).IndexOfAny('\r', '\n');
            var segEnd = nlRel < 0 ? text.Length : pos + nlRel;
            if (segEnd > pos)
                bytes += Encoding.UTF8.GetByteCount(text.AsSpan(pos, segEnd - pos));

            if (segEnd >= text.Length)
                break;

            bytes += NewLineMacroBytes.Length;
            pos = text[segEnd] == '\r' && segEnd + 1 < text.Length && text[segEnd + 1] == '\n'
                ? segEnd + 2
                : segEnd + 1;
        }

        return bytes;
    }

    /// <summary>
    /// Writes <paramref name="text"/> into <paramref name="destination"/>, encoding every
    /// <c>\r\n</c>, <c>\r</c>, or <c>\n</c> as binary SeString <c>NewLine</c> (<c>02 10 01 03</c>).
    /// </summary>
    public static int WriteTranslatedSeStringBytes(string text, Span<byte> destination)
    {
        if (text.IndexOfAny(['\r', '\n']) < 0)
            return Encoding.UTF8.GetBytes(text, destination);

        var cursor = 0;
        var pos = 0;
        while (pos < text.Length)
        {
            var nlRel = text.AsSpan(pos).IndexOfAny('\r', '\n');
            var segEnd = nlRel < 0 ? text.Length : pos + nlRel;
            if (segEnd > pos)
                cursor += Encoding.UTF8.GetBytes(text.AsSpan(pos, segEnd - pos), destination[cursor..]);

            if (segEnd >= text.Length)
                break;

            NewLineMacroBytes.CopyTo(destination[cursor..]);
            cursor += NewLineMacroBytes.Length;
            pos = text[segEnd] == '\r' && segEnd + 1 < text.Length && text[segEnd + 1] == '\n'
                ? segEnd + 2
                : segEnd + 1;
        }

        return cursor;
    }

    private static void AppendPlainText(StringBuilder builder, ReadOnlySeStringSpan span)
    {
        foreach (var payload in span)
        {
            if (payload.Type == ReadOnlySePayloadType.Text)
            {
                if (payload.Body.IsEmpty)
                    continue;

                var chunk = Encoding.UTF8.GetString(payload.Body);
                builder.Append(chunk.Contains('\u00A0') ? chunk.Replace('\u00A0', ' ') : chunk);
                continue;
            }

            if (payload.Type != ReadOnlySePayloadType.Macro)
                continue;

            switch (payload.MacroCode)
            {
                case MacroCode.NewLine:
                    builder.Append('\n');
                    break;
                case MacroCode.Hyphen:
                    builder.Append('-');
                    break;
                case MacroCode.NonBreakingSpace:
                    builder.Append(' ');
                    break;
                case MacroCode.SoftHyphen:
                    break;
                case MacroCode.Ruby:
                    if (payload.TryGetExpression(out var baseText, out _)
                        && baseText.TryGetString(out var nested))
                    {
                        AppendPlainText(builder, nested);
                    }
                    break;
            }
        }
    }

    public static string DecodeDisplayText(ReadOnlySpan<byte> seStringBytes)
    {
        var storeText = SeStringTextConverter.ToStoreText(seStringBytes);
        var clean = MacroNormalizer.CleanForDisplay(storeText).Trim();
        return clean.Contains('\u00A0') ? clean.Replace('\u00A0', ' ') : clean;
    }

    public static string DecodeSimplePlainText(ReadOnlySpan<byte> seStringBytes)
    {
        if (seStringBytes.IsEmpty)
            return string.Empty;

        if (!seStringBytes.Contains((byte)0x02))
            return Encoding.UTF8.GetString(seStringBytes);

        return new ReadOnlySeStringSpan(seStringBytes).ExtractText();
    }

    public static bool IsReservedOrEmpty(string value)
        => string.IsNullOrWhiteSpace(value)
           || value.StartsWith("_rsv_", StringComparison.OrdinalIgnoreCase);

    public static bool IsPureNumericOrSymbol(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsLetter(text[i]))
                return false;
        }

        return true;
    }

    public static bool ContainsRuntimeMacro(ReadOnlySpan<byte> rawBytes, bool allowNewLine = true)
    {
        if (rawBytes.IsEmpty)
            return false;

        if (rawBytes.Contains((byte)0x02))
        {
            foreach (var payload in new ReadOnlySeStringSpan(rawBytes))
            {
                if (payload.Type != ReadOnlySePayloadType.Macro)
                    continue;

                if (!IsBenignFormattingMacro(payload.MacroCode, allowNewLine))
                    return true;
            }
        }

        if (rawBytes.IndexOf((byte)'<') >= 0)
        {
            var text = Encoding.UTF8.GetString(rawBytes);
            if (allowNewLine ? ContainsRuntimeMacroText(text) : ContainsRawMacroSyntax(text))
                return true;
        }

        return false;
    }

    public static bool IsBenignFormattingMacro(MacroCode code, bool allowNewLine = true)
        => (allowNewLine && code == MacroCode.NewLine)
           || code is MacroCode.SoftHyphen
               or MacroCode.Hyphen
               or MacroCode.NonBreakingSpace
               or MacroCode.Color
               or MacroCode.EdgeColor
               or MacroCode.ShadowColor
               or MacroCode.ColorType
               or MacroCode.EdgeColorType
               or MacroCode.Bold
               or MacroCode.Italic
               or MacroCode.Edge
               or MacroCode.Shadow;

    public static bool ContainsRuntimeMacroText(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf('<') < 0)
            return false;

        return text.Contains("<Format(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<IntegerParameter(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<StringParameter(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<PlayerParameter(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<ObjectParameter(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<TopLevelParameter(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<If(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<Switch(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<Sheet(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<SheetSub(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<Time(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<Digit(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<Num(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<Value(", StringComparison.OrdinalIgnoreCase);
    }

    public static bool ContainsRawMacroSyntax(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf('<') < 0)
            return false;

        return ContainsRuntimeMacroText(text)
               || text.Contains("<string(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<kilo(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<head(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<caps(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<lower(", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<enNoun", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<jaNoun", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<IfPc", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<IfSelf", StringComparison.OrdinalIgnoreCase)
               || text.Contains("<Else", StringComparison.OrdinalIgnoreCase)
               || text.Contains("</If>", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Shared Lumina Excel sheet extractors used by compatible-native lookup builders.</summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
internal static class ExcelSheetReader
{
    public static List<(uint Id, string Text)> ReadSingleCol<T>(
        IDataManager dataManager,
        Func<T, string> selector)
        where T : struct, IExcelRow<T>
    {
        var sheet = dataManager.GetExcelSheet<T>();
        if (sheet is null)
            return [];

        var list = new List<(uint, string)>(sheet.Count);
        foreach (var row in sheet)
        {
            var text = selector(row);
            if (!string.IsNullOrWhiteSpace(text))
                list.Add((row.RowId, text));
        }

        return list;
    }

    public static List<(uint Id, string Col0, string Col1)> ReadTwoCol<T>(
        IDataManager dataManager,
        Func<T, (string Col0, string Col1)> selector)
        where T : struct, IExcelRow<T>
    {
        var sheet = dataManager.GetExcelSheet<T>();
        if (sheet is null)
            return [];

        var list = new List<(uint, string, string)>(sheet.Count);
        foreach (var row in sheet)
        {
            var (c0, c1) = selector(row);
            if (!string.IsNullOrWhiteSpace(c0) || !string.IsNullOrWhiteSpace(c1))
                list.Add((row.RowId, c0, c1));
        }

        return list;
    }

    public static List<(uint Id, string Col0, string Col1, string Col2)> ReadThreeCol<T>(
        IDataManager dataManager,
        Func<T, (string Col0, string Col1, string Col2)> selector)
        where T : struct, IExcelRow<T>
    {
        var sheet = dataManager.GetExcelSheet<T>();
        if (sheet is null)
            return [];

        var list = new List<(uint, string, string, string)>(sheet.Count);
        foreach (var row in sheet)
        {
            var (c0, c1, c2) = selector(row);
            if (!string.IsNullOrWhiteSpace(c0) || !string.IsNullOrWhiteSpace(c1) || !string.IsNullOrWhiteSpace(c2))
                list.Add((row.RowId, c0, c1, c2));
        }

        return list;
    }

    public static List<(uint Id, string Col0, string Col1, string Col2, string Col3, string Col4)> ReadFiveCol<T>(
        IDataManager dataManager,
        Func<T, (string Col0, string Col1, string Col2, string Col3, string Col4)> selector)
        where T : struct, IExcelRow<T>
    {
        var sheet = dataManager.GetExcelSheet<T>();
        if (sheet is null)
            return [];

        var list = new List<(uint, string, string, string, string, string)>(sheet.Count);
        foreach (var row in sheet)
        {
            var (c0, c1, c2, c3, c4) = selector(row);
            if (!string.IsNullOrWhiteSpace(c0)
                || !string.IsNullOrWhiteSpace(c1)
                || !string.IsNullOrWhiteSpace(c2)
                || !string.IsNullOrWhiteSpace(c3)
                || !string.IsNullOrWhiteSpace(c4))
            {
                list.Add((row.RowId, c0, c1, c2, c3, c4));
            }
        }

        return list;
    }

    public static List<(uint Id, string Text)> ReadVariantTextList<T>(
        IDataManager dataManager,
        Func<T, ReadOnlySeString> selector)
        where T : struct, IExcelRow<T>
    {
        var sheet = dataManager.GetExcelSheet<T>();
        if (sheet is null)
            return [];

        var list = new List<(uint Id, string Text)>(sheet.Count);
        foreach (var row in sheet)
        {
            var variants = SeStringVariants.Extract(selector(row));
            for (var i = 0; i < variants.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(variants[i]))
                    list.Add((row.RowId, variants[i]));
            }
        }

        return list;
    }
}
