using System.Text;
using Sinophone.Data;
using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.IntegrationTests;

public sealed class SqPackPipelineIntegrationTests : IDisposable
{
    private readonly TempDirectory _temp = new("sinophone-sqpack-int-");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void SyntheticRawExd_FlowsThroughLoaderStoreAndCache_AndPagePoolToRedirectResolver()
    {
        var defaultTalkExh = NativeTestData.BuildExh(12, [0, 4, 8], [(1, 2)], 1);
        var defaultTalkPage = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(12, [0, 4, 8], "歡迎來到森都。", "請多指教。", ""), 0),
        ]);

        var placeNameExh = NativeTestData.BuildExh(4, [0], [(1, 2)], 1);
        var placeNamePage = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(4, [0], "格里達尼亞"), 0),
        ]);

        var addonExh = NativeTestData.BuildExh(4, [0], [(1, 2)], 1);
        var addonPage = NativeTestData.BuildExd(
        [
            (1u, NativeTestData.BuildPayload(4, [0], "確定"), 0),
        ]);

        // Exercise SqPackTestWriter against the raw EXD payload to confirm valid SqPack framing.
        using (var blob = new MemoryStream())
        {
            var (offset, size) = SqPackTestWriter.WriteFile(blob, placeNamePage);
            Assert.Equal(0, offset);
            Assert.True(size > placeNamePage.Length);
        }

        var rawFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["exd/root.exl"] = Encoding.UTF8.GetBytes("EXLT,2\nDefaultTalk,1\nPlaceName,2\nAddon,3\n"),
            ["exd/DefaultTalk.exh"] = defaultTalkExh,
            ["exd/DefaultTalk_1_tc.exd"] = defaultTalkPage,
            ["exd/PlaceName.exh"] = placeNameExh,
            ["exd/PlaceName_1_tc.exd"] = placeNamePage,
            ["exd/Addon.exh"] = addonExh,
            ["exd/Addon_1_tc.exd"] = addonPage,
        };

        using var rawSource = new NativeRawPageSource(path => rawFiles.GetValueOrDefault(path), "tc");

        // 1) RawExdTranslationLoader -> TranslationStore -> SaveCache -> TryLoadCache
        var artifact = RawExdTranslationLoader.BuildArtifact(
            rawSource,
            readClientFile: static _ => null,
            clientLanguageSuffix: "en",
            languageTag: "TC",
            version: "7.0");

        var descriptors = new ISheetDescriptor[]
        {
            new FakeSheetDescriptor("DefaultTalk", "Text", isNameSheet: false, new Dictionary<uint, string[]>
            {
                [1] = ["Welcome to Gridania.", "Please take care.", ""],
            }),
            new FakeSheetDescriptor("PlaceName", "Name", isNameSheet: true, new Dictionary<uint, string[]>
            {
                [1] = ["Gridania"],
            }),
            new FakeSheetDescriptor("Addon", "Text", isNameSheet: false, new Dictionary<uint, string[]>
            {
                [1] = ["Confirm"],
            }),
        };

        var fakeLog = new FakePluginLog();
        var dataLog = new PluginLog(fakeLog, new Configuration(), LogCategory.Data);
        var parsed = new ParsedArtifacts(ChineseVariant.Traditional, artifact, null);

        var store = TranslationStore.Build(parsed, descriptors, ChineseVariant.Traditional, fakeLog);
        Assert.NotNull(store);
        Assert.True(store!.TryGetDialogue("Welcome to Gridania.", out var welcome));
        Assert.Equal("歡迎來到森都。", welcome);
        Assert.True(store.TryGetSelectionEntityName("Gridania", out var placeName));
        Assert.Equal("格里達尼亞", placeName);
        Assert.True(store.TryGetAddonLabel("Confirm", out var confirm));
        Assert.Equal("確定", confirm);

        var cachePath = _temp.Combine(TranslationStore.CacheFileName);
        TranslationStore.SaveCache(cachePath, "sqpack-key-1", store, dataLog);
        Assert.True(TranslationStore.TryLoadCache(
            cachePath,
            "sqpack-key-1",
            descriptors,
            dataLog,
            static s => s,
            playerName: null,
            out var reloaded));
        Assert.NotNull(reloaded);
        Assert.True(reloaded!.TryGetDialogue("Please take care.", out var reloadedLine));
        Assert.Equal("請多指教。", reloadedLine);
        Assert.True(reloaded.TryGetSelectionEntityName("Gridania", out var reloadedPlace));
        Assert.Equal("格里達尼亞", reloadedPlace);
        Assert.True(reloaded.TryGetAddonLabel("Confirm", out var reloadedAddon));
        Assert.Equal("確定", reloadedAddon);

        // 2) NativePageService.BuildRawPage -> NativePagePool -> GameFileRedirectResolver
        Assert.True(rawSource.TryGetSchema("PlaceName", out var placeSchema));
        Assert.True(rawSource.TryRead("PlaceName", 1, out var rawPlacePage));
        var skipped = new List<string>();
        var outcome = NativePageService.BuildRawPage(
            "exd/PlaceName_1_en.exd",
            placeSchema,
            placeSchema.Pages[0],
            primaryRawBytes: rawPlacePage,
            fallbackRawBytes: null,
            gameBytes: null,
            convertFallback: null,
            convertOutput: null,
            bilingualSlots: null,
            rowFilter: ScriptRowFilter.All,
            skipped: skipped);
        Assert.False(outcome.Failed);
        Assert.Empty(skipped);
        Assert.Equal("格里達尼亞", NativeTestData.ReadString(outcome.Data, 1, 4, 0));

        var pool = new NativePagePool(_temp.Combine("pool"));
        const string gamePath = "exd/PlaceName_1_en.exd";
        Assert.True(pool.ChineseCache.Write(gamePath, outcome.Data));

        var index = pool.LoadIndex(expectedFormatVersion: 22);
        index.Sheets[NativePagePool.EntryKey(NativePagePool.BucketChinese, "PlaceName")] = new PoolSheetEntry
        {
            Pages = [gamePath],
            Changed = true,
        };
        Assert.True(pool.SaveIndex(index));

        var manifest = new ActivePageManifest
        {
            Key = "cfg-sqpack",
            FormatVersion = 22,
            Sheets = 1,
            Pages = 1,
            Components = [nameof(NativeComponent.Map)],
            Routes = new(StringComparer.OrdinalIgnoreCase)
            {
                [gamePath] = NativePagePool.RelativePoolPath(NativePagePool.BucketChinese, gamePath),
            },
        };
        Assert.True(pool.SaveManifest("cfg-sqpack", manifest));
        Assert.True(pool.TryLoadManifest("cfg-sqpack", 22, out var loadedManifest, out var resolvedRoutes));
        Assert.Equal(1, loadedManifest.Pages);

        var resolver = new GameFileRedirectResolver();
        resolver.Update(resolvedRoutes);
        var localPath = resolver.Resolve("EXD\\PlaceName_1_en.exd");
        Assert.NotNull(localPath);
        Assert.True(File.Exists(localPath));
        Assert.Equal("格里達尼亞", NativeTestData.ReadString(File.ReadAllBytes(localPath!), 1, 4, 0));

        resolver.Clear();
        Assert.Null(resolver.Resolve(gamePath));
    }
}
