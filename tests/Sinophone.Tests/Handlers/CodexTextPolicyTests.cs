using System.Text;
using Sinophone.Data;
using Sinophone.Display;
using Sinophone.Handlers;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

[Collection("NativeUiRuntime")]
public class CodexTextPolicyTests : IDisposable
{
    public void Dispose()
    {
        NativeUiRuntime.Serving = false;
        NativeUiRuntime.SetServed(null);
    }
    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private static NativeSurfaceLookup CreateSampleLookup()
    {
        var primaryRaw = new Dictionary<string, Dictionary<uint, byte[][]>>(StringComparer.Ordinal)
        {
            ["AkatsukiNoteString"] = new()
            {
                [2] = [Utf8("塔塔露・塔露")],
                [3] = [NativeTestData.MacroBytes("拂曉血盟<br>資金管理人")],
                [4] = [NativeTestData.MacroBytes("擔任接待員。<br><br>也負責管理經費。")],
                [5] = [Utf8("拂曉血盟")],
            },
            ["ContentFinderCondition"] = new()
            {
                [4] = [Utf8("s1d1_re"), Utf8("天然要害沙斯塔夏溶洞")],
            },
            ["PlaceName"] = new()
            {
                [10] = [Utf8("西薩納蘭"), Utf8("西薩納蘭")],
            },
            ["Leve"] = new()
            {
                [20] = [Utf8("討伐任務：沙丘強盜"), Utf8("討伐盤據在沙丘的強盜。")],
            },
            ["Addon"] = new()
            {
                [14851] = [Utf8("無盡百科")],
                [14853] = [Utf8("全部")],
            },
        };

        var codex = CodexLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRaw,
            fallbackRawSheets: null,
            akatsukiText:
            [
                (2u, "Tataru Taru"),
                (3u, "Scion of the Seventh Dawn\nCoinkeeper"),
                (4u, "Receptionist.\n\nAlso serves as coinkeeper."),
                (5u, "The Scions of the Seventh Dawn"),
            ]);

        var duties = DutyLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRawSheets: primaryRaw,
            fallbackRawSheets: null,
            englishConditions: [(4u, "Sastasha", "Sastasha")]);

        var maps = MapLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRawSheets: primaryRaw,
            fallbackRawSheets: null,
            englishPlaces: [(10u, "Western Thanalan", "Western Thanalan")]);

        var quests = QuestLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            englishQuests: [],
            englishLeves: [(20u, "Necrologos: Pale Moonlight", "Slay the brigands.")],
            primaryRawSheets: primaryRaw);

        var menus = MenuLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            primaryRawSheets: primaryRaw,
            fallbackRawSheets: null,
            englishAddons:
            [
                (14851u, "The Unending Codex", false),
                (14853u, "All", false),
            ]);

        return NativeSurfaceLookup.Build(
            ChineseVariant.Traditional,
            ChineseConversion.None,
            [],
            [],
            [],
            [],
            [],
            extras: new NativeSurfaceExtraSheets(
                CodexLookup: codex,
                DutyLookup: duties,
                MapLookup: maps,
                QuestLookup: quests,
                MenuLookup: menus));
    }

    [Fact]
    public void Gating_FollowsEnabledAndCodexAndNotesMode()
    {
        var config = new Configuration { Enabled = true, NativeUiEnabled = true };
        config.CodexAndNotesSettings.Mode = DisplayMode.InGameText;

        Assert.True(CodexTextPolicy.IsCodexInGameText(config));
        Assert.True(CodexTextPolicy.IsAddonEnabled(config, CodexTextPolicy.AkatsukiNoteAddon));
        Assert.True(CodexTextPolicy.IsAddonEnabled(config, CodexTextPolicy.WeeklyBingoAddon));
        Assert.False(CodexTextPolicy.IsAddonEnabled(config, "ItemDetail"));

        config.CodexAndNotesSettings.Mode = DisplayMode.Off;
        Assert.False(CodexTextPolicy.IsCodexInGameText(config));
        Assert.False(CodexTextPolicy.IsAddonEnabled(config, CodexTextPolicy.AkatsukiNoteAddon));

        config.CodexAndNotesSettings.Mode = DisplayMode.NativePage;
        // When pages are not serving yet, Compatible native stays active as a fallback.
        Assert.True(CodexTextPolicy.IsCodexInGameText(config));

        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.CodexAndNotes]);
        Assert.False(CodexTextPolicy.IsCodexInGameText(config));

        config.CodexAndNotesSettings.Mode = DisplayMode.InGameText;
        config.Enabled = false;
        Assert.False(CodexTextPolicy.IsCodexInGameText(config));

        config.Enabled = true;
        config.PageAllSheets = true;
        Assert.False(CodexTextPolicy.IsCodexInGameText(config));
    }

    [Fact]
    public void TryTranslateSeString_TranslatesCodexEntriesChromeOuterMacrosAndSkipsCounters()
    {
        var lookup = CreateSampleLookup();

        // Title
        Assert.True(CodexTextPolicy.TryTranslateSeString(
            CodexTextPolicy.AkatsukiNoteAddon,
            Utf8("Tataru Taru"),
            lookup,
            out var titleKey,
            out var titleBytes,
            out var titleMultiLine));
        Assert.Equal("塔塔露・塔露", titleKey);
        Assert.False(titleMultiLine);
        Assert.Equal("塔塔露・塔露", Encoding.UTF8.GetString(titleBytes[..^1]));

        // Multi-line subtitle re-encodes \n as binary SeString NewLine (02 10 01 03).
        Assert.True(CodexTextPolicy.TryTranslateSeString(
            CodexTextPolicy.AkatsukiNoteAddon,
            Utf8("Scion of the Seventh Dawn\rCoinkeeper"),
            lookup,
            out var subKey,
            out var subBytes,
            out var subMultiLine));
        Assert.Equal("拂曉血盟\n資金管理人", subKey);
        Assert.True(subMultiLine);
        Assert.Contains((byte)0x02, subBytes);
        Assert.Equal("拂曉血盟\n資金管理人", SeStringNodeText.DecodeSeStringPlainText(subBytes[..^1]));

        // Truncated list title
        Assert.True(CodexTextPolicy.TryTranslateSeString(
            CodexTextPolicy.AkatsukiNoteAddon,
            Utf8("The Scions of the Seventh..."),
            lookup,
            out var truncKey,
            out _,
            out _));
        Assert.Equal("拂曉血盟", truncKey);

        // Static UI chrome via MenuLookup fallback
        Assert.True(CodexTextPolicy.TryTranslateSeString(
            CodexTextPolicy.AkatsukiNoteAddon,
            Utf8("The Unending Codex"),
            lookup,
            out var chromeKey,
            out _,
            out _));
        Assert.Equal("無盡百科", chromeKey);

        Assert.True(CodexTextPolicy.TryTranslateSeString(
            CodexTextPolicy.AkatsukiNoteAddon,
            Utf8("All"),
            lookup,
            out var tabKey,
            out _,
            out _));
        Assert.Equal("全部", tabKey);

        // Outer formatting envelope preserved verbatim.
        var colored = NativeTestData.MacroBytes("<colortype(547)>Tataru Taru<colortype(Reset)>");
        Assert.True(CodexTextPolicy.TryTranslateSeString(
            CodexTextPolicy.AkatsukiNoteAddon,
            colored,
            lookup,
            out var coloredKey,
            out var coloredBytes,
            out _));
        Assert.Equal("塔塔露・塔露", coloredKey);
        Assert.Equal(0x02, coloredBytes[0]);
        Assert.Equal("塔塔露・塔露", SeStringNodeText.DecodeSeStringPlainText(coloredBytes[..^1]));

        // Numeric counters are ignored.
        Assert.False(CodexTextPolicy.TryTranslateSeString(
            CodexTextPolicy.AkatsukiNoteAddon,
            Utf8("3 / 12"),
            lookup,
            out _,
            out _,
            out _));
    }

    [Fact]
    public void TryTranslatePlainText_WeeklyBingoFallsBackToDutyLookup()
    {
        var lookup = CreateSampleLookup();

        Assert.True(CodexTextPolicy.TryTranslatePlainText(
            CodexTextPolicy.WeeklyBingoAddon,
            "Sastasha",
            lookup,
            out var dutyCn,
            out var isMultiLine));
        Assert.Equal("天然要害沙斯塔夏溶洞", dutyCn);
        Assert.False(isMultiLine);

        // Duty fallback is scoped to WeeklyBingo and RelicNoteBook only.
        Assert.False(CodexTextPolicy.TryTranslatePlainText(
            CodexTextPolicy.AkatsukiNoteAddon,
            "Sastasha",
            lookup,
            out _,
            out _));
    }

    [Fact]
    public void TryTranslatePlainText_RelicNoteBookFallsBackToDutyPlaceAndLeveLookups()
    {
        var lookup = CreateSampleLookup();

        Assert.True(CodexTextPolicy.TryTranslatePlainText(
            CodexTextPolicy.RelicNoteBookAddon,
            "Sastasha",
            lookup,
            out var dutyCn,
            out var dutyMulti));
        Assert.Equal("天然要害沙斯塔夏溶洞", dutyCn);
        Assert.False(dutyMulti);

        Assert.True(CodexTextPolicy.TryTranslatePlainText(
            CodexTextPolicy.RelicNoteBookAddon,
            "Western Thanalan",
            lookup,
            out var placeCn,
            out var placeMulti));
        Assert.Equal("西薩納蘭", placeCn);
        Assert.False(placeMulti);

        Assert.True(CodexTextPolicy.TryTranslatePlainText(
            CodexTextPolicy.RelicNoteBookAddon,
            "Necrologos: Pale Moonlight",
            lookup,
            out var leveCn,
            out var leveMulti));
        Assert.Equal("討伐任務：沙丘強盜", leveCn);
        Assert.False(leveMulti);

        // Place and leve fallbacks stay isolated from AkatsukiNote.
        Assert.False(CodexTextPolicy.TryTranslatePlainText(
            CodexTextPolicy.AkatsukiNoteAddon,
            "Western Thanalan",
            lookup,
            out _,
            out _));
        Assert.False(CodexTextPolicy.TryTranslatePlainText(
            CodexTextPolicy.AkatsukiNoteAddon,
            "Necrologos: Pale Moonlight",
            lookup,
            out _,
            out _));
    }

    [Fact]
    public void FitModeFor_MapsMultiLineAndAutoAdjustCorrectly()
    {
        Assert.Equal(NodeFitMode.WrapMultiLine, CodexTextPolicy.FitModeFor(isMultiLine: true, isAutoAdjustSingleLine: false));
        Assert.Equal(NodeFitMode.WrapMultiLine, CodexTextPolicy.FitModeFor(isMultiLine: true, isAutoAdjustSingleLine: true));
        Assert.Equal(NodeFitMode.GrowSingleLine, CodexTextPolicy.FitModeFor(isMultiLine: false, isAutoAdjustSingleLine: true));
        Assert.Equal(NodeFitMode.PreserveLayout, CodexTextPolicy.FitModeFor(isMultiLine: false, isAutoAdjustSingleLine: false));
    }
}
