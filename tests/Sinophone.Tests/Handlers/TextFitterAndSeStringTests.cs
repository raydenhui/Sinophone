using System.Text;
using Sinophone.Data;
using Sinophone.Handlers;
using Sinophone.Native;

namespace Sinophone.Tests;

public unsafe class TextFitterAndSeStringTests : IDisposable
{
    private readonly AtkNodeFixture _atk = new();

    public void Dispose() => _atk.Dispose();

    [Fact]
    public void TextFitter_HandlesEmptyZeroBudgetAndAlreadyFittingText()
    {
        static int Measure(string s) => s.Length * 10;

        Assert.Equal(string.Empty, TextFitter.TruncateToFit(string.Empty, 100, Measure));
        Assert.Equal("abc", TextFitter.TruncateToFit("abc", 0, Measure));
        Assert.Equal("abc", TextFitter.TruncateToFit("abc", -5, Measure));
        Assert.Equal("藥水", TextFitter.TruncateToFit("藥水", 20, Measure));
        Assert.Equal("a", TextFitter.TruncateToFit("a", 5, Measure));
    }

    [Fact]
    public void TextFitter_TrimsEnglishInBilingualLabelBeforeDroppingEnglishOrTrimmingChinese()
    {
        static int Measure(string s) => s.Length * 10;

        // Fits trimmed English inside parentheses (>= 3 English chars kept).
        var trimmedEnglish = TextFitter.TruncateToFit("恢復藥水 (Super Healing Potion)", 130, Measure);
        Assert.Equal("恢復藥水 (Super…)", trimmedEnglish);

        // Too narrow for >= 3 English chars + ellipsis, but Chinese alone fits.
        var chineseOnly = TextFitter.TruncateToFit("恢復藥水 (Super Healing Potion)", 50, Measure);
        Assert.Equal("恢復藥水", chineseOnly);

        // Even Chinese alone overflows: truncates plain string with ellipsis, or single char floor.
        var trimmedChinese = TextFitter.TruncateToFit("超級無敵恢復藥水", 40, Measure);
        Assert.Equal("超級無…", trimmedChinese);

        var tiny = TextFitter.TruncateToFit("超級", 5, Measure);
        Assert.Equal("超", tiny);
    }

    [Fact]
    public void SeStringNodeText_RoundTripsNewLinesAndDetectsMacros()
    {
        Assert.False(SeStringNodeText.HasSeStringMacros("Plain text\nLine 2"u8));
        Assert.True(SeStringNodeText.HasSeStringMacros([0x02, 0x10, 0x01, 0x03]));

        var encoded = SeStringNodeText.EncodeSeStringWithNewLines("第一行\r\n第二行\n第三行");
        Assert.Equal(0, encoded[^1]);
        Assert.True(SeStringNodeText.HasSeStringMacros(encoded.AsSpan(0, encoded.Length - 1)));

        var decoded = SeStringNodeText.DecodeSeStringPlainText(encoded.AsSpan(0, encoded.Length - 1));
        Assert.Equal("第一行\n第二行\n第三行", decoded);

        var ensured = SeStringNodeText.EnsureSeStringNewLines(Encoding.UTF8.GetBytes("甲\n乙\0"));
        Assert.Equal(0, ensured[^1]);
        Assert.Equal("甲\n乙", SeStringNodeText.DecodeSeStringPlainText(ensured.AsSpan(0, ensured.Length - 1)));
    }

    [Fact]
    public void AtkHash_HashesBytesUintsAndNodesDeterministically()
    {
        var h1 = AtkHash.HashBytes("Hello"u8);
        var h2 = AtkHash.HashBytes("Hello"u8);
        var h3 = AtkHash.HashBytes("World"u8);
        Assert.Equal(h1, h2);
        Assert.NotEqual(h1, h3);

        var m1 = AtkHash.MixUInt(AtkHash.OffsetBasis, 42u);
        var m2 = AtkHash.MixULong(m1, 0x123456789ABCDEF0ul);
        Assert.NotEqual(m1, m2);

        var nodeA = _atk.AllocTextNode("Potion");
        var nodeB = _atk.AllocTextNode("Hi-Potion");
        var nhA = AtkHash.MixNodeText(AtkHash.OffsetBasis, nodeA);
        var nhB = AtkHash.MixNodeText(AtkHash.OffsetBasis, nodeB);
        var nhNull = AtkHash.MixNodeText(AtkHash.OffsetBasis, null);

        Assert.NotEqual(nhA, nhB);
        Assert.NotEqual(nhA, nhNull);
    }

    [Fact]
    public void NativeCStringRing_AllocatesNullTerminatedUtf8WrapsAndDisposesCleanly()
    {
        using var ring = new NativeCStringRing(capacity: 3);

        for (var i = 0; i < 6; i++)
        {
            var expected = $"測試-{i}";
            var ptr = ring.Allocate(expected);
            Assert.True(ptr.HasValue);

            var raw = (byte*)ptr.Value;
            var len = 0;
            while (raw[len] != 0)
                len++;

            Assert.Equal(expected, Encoding.UTF8.GetString(raw, len));
        }

        ring.Clear();
        ring.Dispose();
    }

    [Fact]
    public void ExdRowReader_ReadsValidCellsAndRejectsOutOfBoundsOrUnterminatedPools()
    {
        var payload = NativeTestData.BuildPayload(8, [0, 4], "Alpha", string.Empty);
        var fixedPart = payload.AsSpan(0, 8);
        var pool = payload.AsSpan(8);

        Assert.Equal("Alpha", Encoding.UTF8.GetString(ExdRowReader.ReadStringCell(fixedPart, pool, 0, 1)));
        Assert.True(ExdRowReader.ReadStringCell(fixedPart, pool, 4, 1).IsEmpty);

        Assert.True(ExdRowReader.TryReadStringCell(payload, 8, 0, out var cell0));
        Assert.Equal("Alpha", Encoding.UTF8.GetString(cell0));
        Assert.False(ExdRowReader.TryReadStringCell(payload, 8, 4, out _)); // empty cell returns false
        Assert.False(ExdRowReader.TryReadStringCell(payload, 8, -1, out _));
        Assert.False(ExdRowReader.TryReadStringCell(payload, 8, 6, out _));

        Assert.True(ExdRowReader.TryReadNonEmptyCell(fixedPart, pool, 0, out var nonEmpty));
        Assert.Equal("Alpha", Encoding.UTF8.GetString(nonEmpty));
        Assert.False(ExdRowReader.TryReadNonEmptyCell(fixedPart, pool, 4, out _));

        // Out-of-bounds pointer throws in ReadStringCell and fails closed in TryReadNonEmptyCell.
        var badFixed = new byte[] { 0x00, 0x00, 0x09, 0x00 };
        Assert.Throws<NativeFormatException>(() => ExdRowReader.ReadStringCell(badFixed, payload.AsSpan(8), 0, 7));
        Assert.False(ExdRowReader.TryReadNonEmptyCell(badFixed, pool, 0, out _));

        // Unterminated string pool throws in ReadStringCell and returns false in TryReadNonEmptyCell.
        var zeroPtr = new byte[4];
        var unterminatedPool = "abc"u8.ToArray();
        Assert.Throws<NativeFormatException>(() => ExdRowReader.ReadStringCell(zeroPtr, unterminatedPool, 0, 8));
        Assert.False(ExdRowReader.TryReadNonEmptyCell(zeroPtr, unterminatedPool, 0, out _));
    }

    [Fact]
    public void WordNeutralizer_ReplacesOnlyMatchingWordsAndTrimsContractions()
    {
        Assert.Equal(string.Empty, WordNeutralizer.Neutralize(string.Empty, static _ => true));
        Assert.Equal("no match here", WordNeutralizer.Neutralize("no match here", static _ => false));

        var neutralized = WordNeutralizer.Neutralize(
            "He's ready, she isn't.",
            static w => WordNeutralizer.TrimContraction(w).Equals("he", StringComparison.OrdinalIgnoreCase)
                || WordNeutralizer.TrimContraction(w).Equals("she", StringComparison.OrdinalIgnoreCase));

        Assert.Equal("\u001F ready, \u001F isn't.", neutralized);
        Assert.Equal("they", WordNeutralizer.TrimContraction("they're").ToString());
        Assert.Equal("plain", WordNeutralizer.TrimContraction("plain").ToString());
    }

    [Theory]
    [InlineData("利姆薩・羅敏薩", false)]   // U+30FB middle dot in Chinese transliteration is NOT kana
    [InlineData("測試ー標題", false)]       // U+30FC prolonged sound mark alone is NOT kana
    [InlineData("測試ｰ標題", false)]        // U+FF70 halfwidth prolonged mark alone is NOT kana
    [InlineData("テスト・タイトル", true)]  // actual Katakana triggers untranslated
    [InlineData("ひらがな", true)]          // actual Hiragana triggers untranslated
    [InlineData("純中文標題", false)]
    [InlineData("English Title", true)]
    public void NativeTextScript_IsProbablyUntranslated_ExcludesMiddleDotAndProlongedMarkFromKana(
        string text,
        bool expected)
    {
        Assert.Equal(expected, NativeTextScript.IsProbablyUntranslated(text.AsSpan()));
        Assert.Equal(expected, NativeTextScript.IsProbablyUntranslated(Encoding.UTF8.GetBytes(text)));
    }

    [Fact]
    public void TryBuildWholeSeStringOutput_PreservesBalancedInnerFormatting_AndFailsOpenOnOddOrNonBenignMacros()
    {
        byte[] italicOn = [0x02, (byte)Lumina.Text.Payloads.MacroCode.Italic, 0x02, 0x02, 0x03];
        byte[] italicOff = [0x02, (byte)Lumina.Text.Payloads.MacroCode.Italic, 0x02, 0x01, 0x03];
        byte[] colorOn = [0x02, (byte)Lumina.Text.Payloads.MacroCode.ColorType, 0x03, 0xF4, 0x01, 0x03];
        byte[] colorOff = [0x02, (byte)Lumina.Text.Payloads.MacroCode.ColorType, 0x01, 0x03];
        byte[] linkMacro = [0x02, (byte)Lumina.Text.Payloads.MacroCode.Link, 0x02, 0x01, 0x03];

        // Balanced inner Italic pair inside outer Italic pair keeps outer Italic intact (STORY-08).
        byte[] nestedItalic = [.. italicOn, .. "The "u8, .. italicOn, .. "Ship"u8, .. italicOff, .. italicOff];
        Assert.True(SeStringNodeText.TryBuildWholeSeStringOutput(
            new Lumina.Text.ReadOnly.ReadOnlySeStringSpan(nestedItalic),
            firstTextIndex: 1,
            lastTextIndex: 4,
            translated: "船隻",
            encodeNewLinesAsMacro: false,
            out var nestedOut));
        Assert.True(nestedOut.AsSpan(0, italicOn.Length).SequenceEqual(italicOn));
        Assert.True(nestedOut.AsSpan(nestedOut.Length - 1 - italicOff.Length, italicOff.Length).SequenceEqual(italicOff));

        // Real text-span bounds (firstTextIndex=1, lastTextIndex=3) keep the outer pair and drop the inner closing macro.
        Assert.True(SeStringNodeText.TryBuildWholeSeStringOutput(
            new Lumina.Text.ReadOnly.ReadOnlySeStringSpan(nestedItalic),
            firstTextIndex: 1,
            lastTextIndex: 3,
            translated: "船隻",
            encodeNewLinesAsMacro: false,
            out var nestedTextSpanOut));
        byte[] expectedNested = [.. italicOn, .. "船隻"u8, .. italicOff, 0x00];
        Assert.Equal(expectedNested, nestedTextSpanOut);

        // Leading-open closed inside [firstTextIndex, lastTextIndex] drops the orphan leading macro.
        byte[] leadClosedInside = [.. colorOn, .. "A"u8, .. colorOff, .. " B"u8];
        Assert.True(SeStringNodeText.TryBuildWholeSeStringOutput(
            new Lumina.Text.ReadOnly.ReadOnlySeStringSpan(leadClosedInside),
            firstTextIndex: 1,
            lastTextIndex: 3,
            translated: "甲乙",
            encodeNewLinesAsMacro: false,
            out var leadDropOut));
        Assert.Equal("甲乙", Encoding.UTF8.GetString(leadDropOut, 0, leadDropOut.Length - 1));

        // Odd interior ColorType paired with trailing ColorType drops orphan trailing ColorType.
        byte[] pairedColor = [.. "A "u8, .. colorOn, .. "B"u8, .. colorOff];
        Assert.True(SeStringNodeText.TryBuildWholeSeStringOutput(
            new Lumina.Text.ReadOnly.ReadOnlySeStringSpan(pairedColor),
            firstTextIndex: 0,
            lastTextIndex: 2,
            translated: "甲乙",
            encodeNewLinesAsMacro: false,
            out var colorOut));
        Assert.Equal("甲乙", Encoding.UTF8.GetString(colorOut, 0, colorOut.Length - 1));

        // Odd total ColorType fails open.
        byte[] oddColor = [.. "A "u8, .. colorOn, .. "B"u8];
        Assert.False(SeStringNodeText.TryBuildWholeSeStringOutput(
            new Lumina.Text.ReadOnly.ReadOnlySeStringSpan(oddColor),
            firstTextIndex: 0,
            lastTextIndex: 2,
            translated: "甲乙",
            encodeNewLinesAsMacro: false,
            out _));

        // Non-benign interior macro (Link) fails open.
        byte[] withLink = [.. "A "u8, .. linkMacro, .. "B"u8];
        Assert.False(SeStringNodeText.TryBuildWholeSeStringOutput(
            new Lumina.Text.ReadOnly.ReadOnlySeStringSpan(withLink),
            firstTextIndex: 0,
            lastTextIndex: 2,
            translated: "甲乙",
            encodeNewLinesAsMacro: false,
            out _));

        // Truncated 0x02 buffer fails open without throwing.
        byte[] truncated = [0x02, 0x13, 0x05, 0x01];
        Assert.False(SeStringNodeText.TryTranslateWithIconFallback(
            truncated,
            state: 0,
            static (in int _, string _, bool _, ref bool _, out string k, out string t) => { k = "x"; t = "x"; return true; },
            tryTranslatePayload: null,
            out _,
            out _,
            out _));
    }

    [Fact]
    public void TextFitter_GuardsSurrogatePairsAndNonBilingualChineseParentheticals()
    {
        static int Measure(string s) => s.EnumerateRunes().Count() * 10;

        // CJK Extension B surrogate pairs must never be split into unpaired surrogates.
        var extB = "𠀀𠀁𠀂𠀃";
        var truncated = TextFitter.TruncateToFit(extB, 30, Measure);
        Assert.All(truncated.EnumerateRunes(), r => Assert.True(Rune.IsValid(r.Value)));
        Assert.Equal("𠀀𠀁…", truncated);

        var singleExtB = TextFitter.TruncateToFit("𠀀", 5, Measure);
        Assert.Equal("𠀀", singleExtB);

        // Non-bilingual Chinese parenthetical must NOT be stripped down to the left side alone.
        var chineseQualifier = TextFitter.TruncateToFit("大召喚術 (強化)", 60, Measure);
        Assert.NotEqual("大召喚術", chineseQualifier);
        Assert.EndsWith("…", chineseQualifier);

        // Bilingual label with nested English parentheses still trims only the English copy.
        var nestedBilingual = TextFitter.TruncateToFit("恢復藥水 (Potion (HQ))", 120, Measure);
        Assert.StartsWith("恢復藥水 (", nestedBilingual);
        Assert.EndsWith("…)", nestedBilingual);
    }

    [Fact]
    public void NativeCStringRing_ThrowsOnNonPositiveCapacity()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new NativeCStringRing(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new NativeCStringRing(-1));
    }
}
