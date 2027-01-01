using Sinophone.Data;
using Sinophone.Diagnostics;
using Sinophone.Display;
using Sinophone.Handlers;

namespace Sinophone.Tests;

public sealed class InstanceContentIdentityTests
{
    private static readonly Configuration BattleTalkEnabled = new()
    {
        BattleTalkSettings = new SurfacePreference { Mode = DisplayMode.InGameText },
        ShowSpeakerName = true,
        TalkSettings = new SurfacePreference { Mode = DisplayMode.Overlay, ShowEnglish = true },
    };

    [Fact]
    public void FromClipValues_PrefersResolvedIdsAndFallsBackToTypedData()
    {
        var resolved = InstanceContentTextClipSnapshot.FromClipValues(101, 202, 11, 22, isSubtitle: false);
        Assert.Equal(new InstanceContentTextClipSnapshot(101, 202, false), resolved);
        Assert.True(resolved!.Value.HasRow);

        var typedFallback = InstanceContentTextClipSnapshot.FromClipValues(0, 0, 303, 404, isSubtitle: true);
        Assert.Equal(new InstanceContentTextClipSnapshot(303, 404, true), typedFallback);

        Assert.Null(InstanceContentTextClipSnapshot.FromClipValues(0, 55, 0, 66, isSubtitle: false));
    }

    [Fact]
    public void TryResolveDirectorTextRow_RequiresUniqueNormalizedMatchWithinCap()
    {
        string[] texts = ["Stand firm!", "  Hold the line!  ", "Second unique line."];
        Assert.True(BattleTalkHandler.TryResolveDirectorTextRow(500, texts, "Hold\nthe   line!", out var row));
        Assert.Equal(new DialogueRowId("InstanceContentTextData", 501, "Text"), row);

        Assert.False(BattleTalkHandler.TryResolveDirectorTextRow(500, texts, "hold the line!", out _));
        Assert.False(BattleTalkHandler.TryResolveDirectorTextRow(500, texts, "Missing line", out _));
        Assert.False(BattleTalkHandler.TryResolveDirectorTextRow(500, texts, "   ", out _));

        string[] duplicates = ["Brace!", "Brace!"];
        Assert.False(BattleTalkHandler.TryResolveDirectorTextRow(500, duplicates, "Brace!", out _));

        var oversized = new string[BattleTalkHandler.MaxDirectorRows + 2];
        Array.Fill(oversized, string.Empty);
        oversized[BattleTalkHandler.MaxDirectorRows] = "Beyond cap";
        Assert.False(BattleTalkHandler.TryResolveDirectorTextRow(500, oversized, "Beyond cap", out _));
    }

    [Fact]
    public void ApplyInstanceContentIdentity_TriesClipThenDirectorAndFailsOpen()
    {
        var store = BuildStore();
        var trace = NewTrace();

        // Clip hit attaches row id and BNpcName row id without calling director.
        var directorCalled = false;
        var clipHit = BattleTalkHandler.ApplyInstanceContentIdentity(
            store,
            "Charge!",
            default,
            new InstanceContentTextClipSnapshot(10, 77, IsSubtitle: false),
            _ => { directorCalled = true; return new DialogueRowId("InstanceContentTextData", 11, "Text"); },
            out var npcId,
            trace);
        Assert.Equal(new DialogueRowId("InstanceContentTextData", 10, "Text"), clipHit.Row);
        Assert.Equal(77u, npcId);
        Assert.False(directorCalled);
        Assert.Contains(trace.Case.Steps, static s => s.Stage == "battle.clip" && s.Result == "hit");

        // Subtitle clip is ignored so director runs.
        var subtitleTrace = NewTrace();
        var fromDirector = BattleTalkHandler.ApplyInstanceContentIdentity(
            store,
            "Charge!",
            default,
            new InstanceContentTextClipSnapshot(10, 77, IsSubtitle: true),
            _ => new DialogueRowId("InstanceContentTextData", 10, "Text"),
            out npcId,
            subtitleTrace);
        Assert.Equal(new DialogueRowId("InstanceContentTextData", 10, "Text"), fromDirector.Row);
        Assert.Equal(0u, npcId);
        Assert.Contains(subtitleTrace.Case.Steps, static s => s.Stage == "battle.director" && s.Result == "hit");

        // Clip mismatch fails open to director; director mismatch fails open cleanly.
        var mismatchTrace = NewTrace();
        var afterClipMismatch = BattleTalkHandler.ApplyInstanceContentIdentity(
            store,
            "Charge!",
            default,
            new InstanceContentTextClipSnapshot(11, 88, IsSubtitle: false),
            _ => new DialogueRowId("InstanceContentTextData", 10, "Text"),
            out npcId,
            mismatchTrace);
        Assert.Equal(new DialogueRowId("InstanceContentTextData", 10, "Text"), afterClipMismatch.Row);
        Assert.Equal(0u, npcId);
        Assert.Contains(mismatchTrace.Case.Steps, static s => s.Stage == "battle.clip" && s.Result == "mismatch");

        var bothMismatch = BattleTalkHandler.ApplyInstanceContentIdentity(
            store,
            "Charge!",
            default,
            new InstanceContentTextClipSnapshot(11, 88, IsSubtitle: false),
            _ => new DialogueRowId("InstanceContentTextData", 11, "Text"),
            out npcId);
        Assert.Null(bothMismatch.Row);
        Assert.Equal(0u, npcId);

        // Existing NpcYell row is preserved.
        var existing = new DialogueContext(new DialogueRowId("NpcYell", 42, "Text"));
        var preserved = BattleTalkHandler.ApplyInstanceContentIdentity(
            store,
            "Charge!",
            existing,
            new InstanceContentTextClipSnapshot(10, 77, IsSubtitle: false),
            _ => new DialogueRowId("InstanceContentTextData", 10, "Text"),
            out npcId);
        Assert.Equal(existing.Row, preserved.Row);
        Assert.Equal(0u, npcId);
    }

    [Fact]
    public void Resolve_UsesBNpcNameRowIdAndRespectsMasksAndSettings()
    {
        var store = BuildStore();
        var context = new DialogueContext(new DialogueRowId("InstanceContentTextData", 10, "Text"));

        var bilingual = BattleTalkHandler.Resolve(
            store, BattleTalkEnabled, "Charge!", "Localized Name", context, bNpcNameRowId: 77);
        Assert.NotNull(bilingual);
        Assert.Equal("突擊！", bilingual!.Value.ChineseText);
        Assert.Equal("鐵衛兵 (Localized Name)", bilingual.Value.ChineseName);

        var chineseOnlyConfig = new Configuration
        {
            BattleTalkSettings = new SurfacePreference { Mode = DisplayMode.InGameText },
            ShowSpeakerName = true,
            TalkSettings = new SurfacePreference { Mode = DisplayMode.Overlay, ShowEnglish = false },
        };
        var chineseOnly = BattleTalkHandler.Resolve(
            store, chineseOnlyConfig, "Charge!", "Localized Name", context, bNpcNameRowId: 77);
        Assert.Equal("鐵衛兵", chineseOnly!.Value.ChineseName);

        var masked = BattleTalkHandler.Resolve(
            store, BattleTalkEnabled, "Charge!", "???", context, bNpcNameRowId: 77);
        Assert.Equal("???", masked!.Value.ChineseName);

        var hiddenConfig = new Configuration
        {
            BattleTalkSettings = new SurfacePreference { Mode = DisplayMode.InGameText },
            ShowSpeakerName = false,
        };
        var hidden = BattleTalkHandler.Resolve(
            store, hiddenConfig, "Charge!", "Localized Name", context, bNpcNameRowId: 77);
        Assert.Equal(string.Empty, hidden!.Value.ChineseName);
    }

    private static TranslationStore BuildStore()
    {
        var artifact = new TranslationArtifact
        {
            Language = "TC",
            GameVersion = "7.4",
            Sheets = new()
            {
                ["InstanceContentTextData"] = new()
                {
                    ["10"] = new() { ["Text"] = ["突擊！"] },
                    ["11"] = new() { ["Text"] = ["撤退！"] },
                },
                ["BNpcName"] = new()
                {
                    ["77"] = new() { ["Singular"] = ["鐵衛兵"] },
                },
            },
        };

        var store = TranslationStore.Build(
            new ParsedArtifacts(ChineseVariant.Traditional, artifact, null),
            [
                new FakeSheetDescriptor("InstanceContentTextData", "Text", false, new Dictionary<uint, string[]>
                {
                    [10] = ["Charge!"],
                    [11] = ["Retreat!"],
                }),
                new FakeSheetDescriptor("BNpcName", "Singular", true, new Dictionary<uint, string[]>
                {
                    [77] = ["Iron Guard"],
                }),
            ],
            ChineseVariant.Traditional,
            new FakePluginLog());
        Assert.NotNull(store);
        return store!;
    }

    private static FailureTrace NewTrace()
    {
        var recorder = new FailureRecorder(
            Path.Combine(Path.GetTempPath(), "sinophone-ict-" + Guid.NewGuid().ToString("N")),
            new FailureBuildInfo("test", "tc", "7.4", "en", TranslationStore.IndexFormatVersion));
        return recorder.Begin("battle", nameof(BattleTalkHandler), "Charge!")!;
    }
}
