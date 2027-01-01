using System.Text.Json;
using Sinophone.Data;
using Sinophone.Diagnostics;
using Sinophone.Handlers;

namespace Sinophone.Tests;

public class EventYieldReaderTests
{
    private static LuaTextLine MakeLine(string key, string value, uint rowId)
        => new(key, value, rowId, ScriptTextTemplate.BuildFromPlainText(value));

    private static TranslationStore BuildStore(params (string Key, string English, string Chinese, uint RowId)[] scripts)
    {
        var artifact = new TranslationArtifact
        {
            Language = "TC",
        };
        foreach (var (key, english, chinese, rowId) in scripts)
        {
            artifact.Scripts[key] = new ScriptEntry
            {
                English = english,
                Text = chinese,
                RowId = rowId,
            };
        }

        var json = JsonSerializer.Serialize(artifact);
        return TranslationStore.Load(
            [],
            ChineseVariant.Traditional,
            false,
            _ => ArtifactTestBuilder.ToGzipStream(json),
            new FakePluginLog())!;
    }

    private static FailureBuildInfo BuildInfo()
        => new("test", "TC", "7.0", "en", TranslationStore.IndexFormatVersion);

    [Fact]
    public void ApplyYieldPriority_PrependsExactKeyAndResolvesAmbiguousChocoboHelp5Lines()
    {
        const string keyChocobo = "TEXT_CHOCOBOTAXISTAND_00000_HELP5";
        const string keyFalcon = "TEXT_CHOCOBOTAXISTAND_00100_HELP5";
        const string english = "Select your destination.";

        var store = BuildStore(
            (keyChocobo, english, "請選擇陸行鳥目的地。", 5),
            (keyFalcon, english, "請選擇獵鷹目的地。", 5));

        var handler = new TalkHandlerSnapshot(
            EventId: 0x120001,
            ContentId: 0x12,
            EntryId: 1,
            Scene: 0,
            LuaKey: "CHOCOBOTAXISTAND_00100",
            LuaTexts:
            [
                MakeLine(keyChocobo, english, 1),
                MakeLine(keyFalcon, english, 5),
            ]);

        var yields = new[] { new YieldRecord(0x120001, 0, 5, [], 1_000) };
        var scriptKeys = new List<string> { keyChocobo, keyFalcon };
        Dictionary<string, uint>? scriptRowIds = new(StringComparer.OrdinalIgnoreCase)
        {
            [keyChocobo] = 1,
            [keyFalcon] = 5,
        };
        Dictionary<string, string>? scriptTemplates = null;

        using var folder = new TempDirectory("sinophone-yield-");
        using var recorder = new FailureRecorder(folder.Path, BuildInfo(), FailureLevel.All);
        var trace = recorder.Begin("talk", "TalkHandler", english)!;

        var hit = TalkEventReader.ApplyYieldPriority(
            yields,
            [handler],
            english,
            nowMs: 1_500,
            scriptKeys,
            ref scriptRowIds,
            ref scriptTemplates,
            out var line,
            out var matchedYield,
            trace);

        Assert.True(hit);
        Assert.Equal(keyFalcon, line.Key);
        Assert.Equal(5, matchedYield.YieldId);
        Assert.Equal(new[] { keyFalcon, keyChocobo }, scriptKeys);
        Assert.Equal(5u, scriptRowIds![keyFalcon]);
        Assert.Contains(trace.Case.Steps, static step => step.Stage == "script.yield" && step.Result == "hit");

        var context = new DialogueContext(ScriptKeys: scriptKeys, ScriptRowIds: scriptRowIds, ScriptTemplates: scriptTemplates);
        Assert.True(store.TryGetDialogue(english, context, speakerName: null, out var chinese));
        Assert.Equal("請選擇獵鷹目的地。", chinese);
    }

    [Fact]
    public void ApplyYieldPriority_ResolvesAmbiguousFloorOneThroughYieldId()
    {
        const string keyA = "TEXT_DEEPDUNGEON_00001_FLOOR1";
        const string keyB = "TEXT_DEEPDUNGEON_00002_FLOOR1";
        const string english = "Floor one.";

        var store = BuildStore(
            (keyA, english, "第一層（死宮）。", 11),
            (keyB, english, "第一層（天之御柱）。", 22));

        var handler = new TalkHandlerSnapshot(
            EventId: 0x0B0002,
            ContentId: 0x0B,
            EntryId: 2,
            Scene: -1,
            LuaKey: "DEEPDUNGEON_00002",
            LuaTexts: [MakeLine(keyB, english, 22)]);

        var scriptKeys = new List<string> { keyA };
        Dictionary<string, uint>? scriptRowIds = new(StringComparer.OrdinalIgnoreCase) { [keyA] = 11 };
        Dictionary<string, string>? scriptTemplates = null;

        Assert.True(TalkEventReader.ApplyYieldPriority(
            [new YieldRecord(0x0B0002, -1, 22, [], 5_000)],
            [handler],
            english,
            nowMs: 5_200,
            scriptKeys,
            ref scriptRowIds,
            ref scriptTemplates,
            out var line,
            out _));

        Assert.Equal(keyB, line.Key);
        Assert.Equal(keyB, scriptKeys[0]);

        var context = new DialogueContext(ScriptKeys: scriptKeys, ScriptRowIds: scriptRowIds, ScriptTemplates: scriptTemplates);
        Assert.True(store.TryGetDialogue(english, context, speakerName: null, out var chinese));
        Assert.Equal("第一層（天之御柱）。", chinese);
    }

    [Fact]
    public void ApplyYieldPriority_RecordsFallbackAndLeavesKeysUnchanged_WhenReusedOrStale()
    {
        const string key = "TEXT_REUSED_10";
        var handler = new TalkHandlerSnapshot(
            EventId: 77,
            ContentId: 1,
            EntryId: 1,
            Scene: 0,
            LuaKey: "QUEST_77",
            LuaTexts: [MakeLine(key, "Different line.", 10)]);

        var scriptKeys = new List<string> { "TEXT_EXISTING" };
        Dictionary<string, uint>? scriptRowIds = null;
        Dictionary<string, string>? scriptTemplates = null;

        using var folder = new TempDirectory("sinophone-yield-fb-");
        using var recorder = new FailureRecorder(folder.Path, BuildInfo(), FailureLevel.All);
        var trace = recorder.Begin("talk", "TalkHandler", "Floor one.")!;

        // Fresh yield for event 77, but template mismatches -> fallback recorded.
        Assert.False(TalkEventReader.ApplyYieldPriority(
            [new YieldRecord(77, 0, 10, [], 1_000)],
            [handler],
            "Floor one.",
            nowMs: 1_100,
            scriptKeys,
            ref scriptRowIds,
            ref scriptTemplates,
            out _,
            out _,
            trace));
        Assert.Equal(new[] { "TEXT_EXISTING" }, scriptKeys);
        Assert.Contains(trace.Case.Steps, static step => step.Stage == "script.yield" && step.Result == "fallback");

        // Stale yield beyond TTL -> no hit and no fallback step.
        var staleTrace = recorder.Begin("talk", "TalkHandler", "Different line.")!;
        Assert.False(TalkEventReader.ApplyYieldPriority(
            [new YieldRecord(77, 0, 10, [], 1_000)],
            [handler],
            "Different line.",
            nowMs: 10_000,
            scriptKeys,
            ref scriptRowIds,
            ref scriptTemplates,
            out _,
            out _,
            staleTrace));
        Assert.DoesNotContain(staleTrace.Case.Steps, static step => step.Stage == "script.yield");
    }
}
