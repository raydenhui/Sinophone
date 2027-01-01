using Newtonsoft.Json;
using Sinophone.Display;

namespace Sinophone.Tests;

public sealed class ComponentProfilesTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(),
        "sinophone-profile-tests-" + Guid.NewGuid().ToString("N"));

    public ComponentProfilesTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void SaveLoadRenameClear_RoundTripsAllSurfacesAndSubOptionsAcrossSlots()
    {
        var config = new Configuration
        {
            Variant = ChineseVariant.Traditional,
            ActiveFontPack = "my-pack",
        };
        ComponentPresets.Apply(config, ComponentPreset.PluginSafe);
        config.TalkSettings.Mode = DisplayMode.NativePage;
        config.TalkSettings.ShowEnglish = false;
        config.QuestSettings.ShowEnglish = true;
        config.ShowSpeakerName = false;
        config.SelectionYesNo = false;
        config.SelectionCutScene = false;
        config.PageSensitiveSheets = true;
        config.StoryPages = StoryPagePolicy.All;

        var saved0 = ComponentProfiles.SaveSlot(config, 0);
        Assert.Equal(0, saved0.Slot);
        Assert.Equal(string.Empty, saved0.Name);
        Assert.Equal(SurfaceRegistry.All.Count, saved0.Surfaces.Count);

        Assert.True(ComponentProfiles.RenameSlot(config, 0, "  Raid Setup  "));
        Assert.Equal("Raid Setup", ComponentProfiles.FindSlot(config, 0)!.Name);

        // Overwriting slot 0 with name=null preserves the custom label.
        config.MapSettings.ShowEnglish = false;
        ComponentProfiles.SaveSlot(config, 0);
        Assert.Equal("Raid Setup", ComponentProfiles.FindSlot(config, 0)!.Name);

        // Save a second, different profile in slot 3.
        ComponentPresets.Apply(config, ComponentPreset.OverlayOnly);
        config.ShowSpeakerName = true;
        config.SelectionYesNo = true;
        ComponentProfiles.SaveSlot(config, 3, "Overlay");

        // Loading slot 0 restores component settings and sub-options without altering Variant or font pack.
        config.Variant = ChineseVariant.Simplified;
        Assert.True(ComponentProfiles.TryLoadSlot(config, 0));
        Assert.Equal(DisplayMode.NativePage, config.TalkSettings.Mode);
        Assert.False(config.TalkSettings.ShowEnglish);
        Assert.True(config.QuestSettings.ShowEnglish);
        Assert.False(config.MapSettings.ShowEnglish);
        Assert.False(config.ShowSpeakerName);
        Assert.False(config.SelectionYesNo);
        Assert.False(config.SelectionCutScene);
        Assert.True(config.PageSensitiveSheets);
        Assert.Equal(StoryPagePolicy.All, config.StoryPages);
        Assert.True(config.NativeUiEnabled);
        Assert.Equal(ChineseVariant.Simplified, config.Variant);
        Assert.Equal("my-pack", config.ActiveFontPack);

        // Loading slot 3 restores OverlayOnly state.
        Assert.True(ComponentProfiles.TryLoadSlot(config, 3));
        Assert.Equal(DisplayMode.Overlay, config.TalkSettings.Mode);
        Assert.False(config.NativeUiEnabled);
        Assert.True(config.ShowSpeakerName);
        Assert.True(config.SelectionYesNo);

        // Blank rename resets to default name; clearing removes the slot.
        Assert.True(ComponentProfiles.RenameSlot(config, 0, "   "));
        Assert.Equal(string.Empty, ComponentProfiles.FindSlot(config, 0)!.Name);
        Assert.True(ComponentProfiles.ClearSlot(config, 0));
        Assert.Null(ComponentProfiles.FindSlot(config, 0));
        Assert.False(ComponentProfiles.TryLoadSlot(config, 0));
        Assert.False(ComponentProfiles.ClearSlot(config, 0));
    }

    [Fact]
    public void DetectActiveSlot_TracksMatchingCustomSlotAndRejectsDivergence()
    {
        var config = new Configuration();
        ComponentPresets.Apply(config, ComponentPreset.StoryOnly);
        config.CodexAndNotesSettings.Mode = DisplayMode.InGameText;

        Assert.Null(ComponentProfiles.DetectActiveSlot(config));

        ComponentProfiles.SaveSlot(config, 1, "Story Hybrid");
        Assert.Equal(1, ComponentProfiles.DetectActiveSlot(config));

        // Changing a surface mode diverges.
        config.CodexAndNotesSettings.Mode = DisplayMode.NativePage;
        Assert.Null(ComponentProfiles.DetectActiveSlot(config));
        config.CodexAndNotesSettings.Mode = DisplayMode.InGameText;
        Assert.Equal(1, ComponentProfiles.DetectActiveSlot(config));

        // Changing ShowEnglish on an active surface diverges.
        config.MapSettings.ShowEnglish = !config.MapSettings.ShowEnglish;
        Assert.Null(ComponentProfiles.DetectActiveSlot(config));
        config.MapSettings.ShowEnglish = !config.MapSettings.ShowEnglish;
        Assert.Equal(1, ComponentProfiles.DetectActiveSlot(config));

        // Changing Selection sub-option or ShowSpeakerName diverges.
        config.ShowSpeakerName = !config.ShowSpeakerName;
        Assert.Null(ComponentProfiles.DetectActiveSlot(config));
        config.ShowSpeakerName = !config.ShowSpeakerName;
        Assert.Equal(1, ComponentProfiles.DetectActiveSlot(config));

        config.SelectionOk = false;
        Assert.Null(ComponentProfiles.DetectActiveSlot(config));
        config.SelectionOk = true;
        Assert.Equal(1, ComponentProfiles.DetectActiveSlot(config));

        // Disabled plugin or PageAllSheets override never matches a custom slot.
        config.Enabled = false;
        Assert.Null(ComponentProfiles.DetectActiveSlot(config));
        config.Enabled = true;
        config.PageAllSheets = true;
        Assert.Null(ComponentProfiles.DetectActiveSlot(config));
    }

    [Fact]
    public void SummarizeModes_CountsEffectiveModesAcrossAll41Surfaces()
    {
        var config = new Configuration();
        ComponentPresets.Apply(config, ComponentPreset.FullChinese);
        var fullProfile = ComponentProfiles.CaptureFrom(config, 0);
        var fullSummary = ComponentProfiles.SummarizeModes(fullProfile);

        Assert.Equal(38, fullSummary.NativePage);
        Assert.Equal(0, fullSummary.InGameText);
        Assert.Equal(0, fullSummary.Overlay);
        Assert.Equal(3, fullSummary.Off);
        Assert.Equal(SurfaceRegistry.All.Count, fullSummary.NativePage + fullSummary.InGameText + fullSummary.Overlay + fullSummary.Off);

        ComponentPresets.Apply(config, ComponentPreset.OverlayOnly);
        var overlayProfile = ComponentProfiles.CaptureFrom(config, 1);
        var overlaySummary = ComponentProfiles.SummarizeModes(overlayProfile);

        Assert.Equal(0, overlaySummary.NativePage);
        Assert.Equal(0, overlaySummary.InGameText);
        Assert.Equal(3, overlaySummary.Overlay);
        Assert.Equal(38, overlaySummary.Off);
    }

    [Fact]
    public void ExportToFile_And_ImportFromFile_MigratesSettingsAndCustomSlotsWithoutTouchingLocalPaths()
    {
        var source = new Configuration
        {
            Variant = ChineseVariant.Simplified,
            Conversion = ChineseConversion.SimplifiedToTraditional,
            UseFallbackVariant = true,
            DownloadBothVariants = false,
            InterfaceLanguage = InterfaceLanguage.Japanese,
            ActiveFontPack = "source-machine-pack",
            CustomFontPath = @"C:\source\font.ttf",
            LogData = true,
        };
        ComponentPresets.Apply(source, ComponentPreset.PluginSafe);
        source.TalkSettings.Mode = DisplayMode.NativePage;
        source.ShowSpeakerName = false;
        source.SelectionString = false;
        ComponentProfiles.SaveSlot(source, 0, "Main");

        ComponentPresets.Apply(source, ComponentPreset.StoryOnly);
        ComponentProfiles.SaveSlot(source, 2, "MSQ");

        // Omitting .json extension appends it automatically.
        var exportBasePath = Path.Combine(_tempDir, "nested", "my-migration");
        var exportResult = ComponentProfiles.ExportToFile(exportBasePath, source);
        Assert.True(exportResult.Success);
        Assert.Equal("my-migration.json", exportResult.Detail);

        var expectedPath = exportBasePath + ".json";
        Assert.True(File.Exists(expectedPath));

        var target = new Configuration
        {
            Variant = ChineseVariant.Traditional,
            Conversion = ChineseConversion.None,
            UseFallbackVariant = false,
            DownloadBothVariants = true,
            InterfaceLanguage = InterfaceLanguage.English,
            ActiveFontPack = "target-machine-pack",
            CustomFontPath = "/target/font.ttf",
            LogData = false,
        };

        var importResult = ComponentProfiles.ImportFromFile(expectedPath, target);
        Assert.True(importResult.Success);
        Assert.Equal("my-migration.json", importResult.Detail);
        Assert.Equal(2, importResult.ImportedCustomSlotCount);

        // Portable translation settings and current profile migrated.
        Assert.Equal(ChineseVariant.Simplified, target.Variant);
        Assert.Equal(ChineseConversion.SimplifiedToTraditional, target.Conversion);
        Assert.True(target.UseFallbackVariant);
        Assert.False(target.DownloadBothVariants);
        Assert.Equal(InterfaceLanguage.Japanese, target.InterfaceLanguage);
        Assert.Equal(ComponentPreset.StoryOnly, ComponentPresets.DetectActivePreset(target));

        // Saved custom slots migrated and work on target.
        Assert.Equal("Main", ComponentProfiles.FindSlot(target, 0)?.Name);
        Assert.Equal("MSQ", ComponentProfiles.FindSlot(target, 2)?.Name);
        Assert.True(ComponentProfiles.TryLoadSlot(target, 0));
        Assert.Equal(DisplayMode.NativePage, target.TalkSettings.Mode);
        Assert.False(target.ShowSpeakerName);
        Assert.False(target.SelectionString);

        // Machine-local font paths and log toggles stayed untouched.
        Assert.Equal("target-machine-pack", target.ActiveFontPack);
        Assert.Equal("/target/font.ttf", target.CustomFontPath);
        Assert.False(target.LogData);
    }

    [Fact]
    public void ImportJson_ClampsUnsupportedModesAndIgnoresUnknownFutureSurfaces()
    {
        const string json = """
            {
              "formatVersion": 1,
              "current": {
                "nativeUiEnabled": true,
                "storyPages": "All",
                "surfaces": {
                  "Items": { "mode": "NativePage", "showEnglish": true },
                  "Subtitle": { "mode": "Overlay", "showEnglish": true },
                  "Talk": { "mode": "InGameText", "showEnglish": true },
                  "FutureSurface999": { "mode": "NativePage", "showEnglish": true }
                }
              }
            }
            """;

        var config = new Configuration();
        var result = ComponentProfiles.ImportJson(json, config);

        Assert.True(result.Success);
        // Items has SupportsPage=false -> clamped to Off.
        Assert.Equal(DisplayMode.Off, config.ItemNameSettings.Mode);
        // Subtitle has SupportsShowEnglish=false -> ShowEnglish remains false.
        Assert.Equal(DisplayMode.Overlay, config.SubtitleSettings.Mode);
        Assert.False(config.SubtitleSettings.ShowEnglish);
        // Talk keeps valid mode and ShowEnglish.
        Assert.Equal(DisplayMode.InGameText, config.TalkSettings.Mode);
        Assert.True(config.TalkSettings.ShowEnglish);
    }

    [Fact]
    public void ImportJson_And_ImportFromFile_RejectInvalidInputsWithoutMutatingConfiguration()
    {
        var config = new Configuration
        {
            Variant = ChineseVariant.Traditional,
            ShowSpeakerName = true,
        };
        ComponentPresets.Apply(config, ComponentPreset.PluginSafe);
        ComponentProfiles.SaveSlot(config, 0, "Keep Me");

        Assert.Equal(ProfileTransferError.EmptyFile, ComponentProfiles.ImportJson("   ", config).Error);
        Assert.Equal(ProfileTransferError.InvalidJson, ComponentProfiles.ImportJson("{not json", config).Error);
        Assert.Equal(ProfileTransferError.InvalidFormat, ComponentProfiles.ImportJson("{}", config).Error);
        Assert.Equal(ProfileTransferError.InvalidFormat, ComponentProfiles.ImportJson("""{"formatVersion": 1}""", config).Error);
        Assert.Equal(ProfileTransferError.UnsupportedVersion, ComponentProfiles.ImportJson("""{"formatVersion": 99, "translation": {}}""", config).Error);
        Assert.Equal(ProfileTransferError.InvalidFormat, ComponentProfiles.ImportJson("""{"formatVersion": 1, "translation": {"variant": 999}}""", config).Error);
        Assert.Equal(ProfileTransferError.FileNotFound, ComponentProfiles.ImportFromFile(Path.Combine(_tempDir, "missing.json"), config).Error);

        var largePath = Path.Combine(_tempDir, "too-large.json");
        File.WriteAllBytes(largePath, new byte[ComponentProfiles.MaxImportFileBytes + 1]);
        Assert.Equal(ProfileTransferError.FileTooLarge, ComponentProfiles.ImportFromFile(largePath, config).Error);

        // Configuration must remain completely intact after all failed imports.
        Assert.Equal(ChineseVariant.Traditional, config.Variant);
        Assert.True(config.ShowSpeakerName);
        Assert.Equal(ComponentPreset.PluginSafe, ComponentPresets.DetectActivePreset(config));
        Assert.Equal("Keep Me", ComponentProfiles.FindSlot(config, 0)?.Name);
    }

    [Fact]
    public void NewtonsoftJson_RoundTrip_PreservesCustomProfilesAndNormalizesOutOfRangeOrDuplicateSlots()
    {
        var config = new Configuration();
        ComponentPresets.Apply(config, ComponentPreset.StoryOnly);
        ComponentProfiles.SaveSlot(config, 1, "Story");
        config.CustomProfiles.Add(new CustomComponentProfile { Slot = 99, Name = "Invalid" });
        config.CustomProfiles.Add(new CustomComponentProfile { Slot = 1, Name = "Story Updated" });

        var serialized = JsonConvert.SerializeObject(config);
        var restored = JsonConvert.DeserializeObject<Configuration>(serialized);
        Assert.NotNull(restored);

        restored!.NormalizeSurfaceSettings();
        Assert.Single(restored.CustomProfiles);
        Assert.Equal(1, restored.CustomProfiles[0].Slot);
        Assert.Equal("Story Updated", restored.CustomProfiles[0].Name);
    }

    [Fact]
    public void SanitizeName_StripsControlCharsDoubleHashesAndProtectsSurrogatePairs()
    {
        Assert.Equal("MyProfilehidden", ComponentProfiles.SanitizeName("My\0\n\tProfile##hidden"));
        Assert.Equal("AB", ComponentProfiles.SanitizeName("A####B"));
        Assert.Equal("A#B", ComponentProfiles.SanitizeName("A###B"));

        var withSurrogateAtBoundary = new string('a', ComponentProfiles.MaxProfileNameLength - 1) + "😀";
        var sanitized = ComponentProfiles.SanitizeName(withSurrogateAtBoundary);
        Assert.True(sanitized.Length <= ComponentProfiles.MaxProfileNameLength);
        Assert.False(char.IsHighSurrogate(sanitized[^1]));
        Assert.Equal(new string('a', ComponentProfiles.MaxProfileNameLength - 1), sanitized);
    }

    [Fact]
    public void CaptureFrom_IgnoresPageAllSheets_AndAlignsAutoPrecedence()
    {
        var config = new Configuration
        {
            NativeUiEnabled = true,
            PageAllSheets = true,
        };
        config.TalkSettings.Mode = DisplayMode.InGameText;
        config.DutySettings.Mode = DisplayMode.Auto;

        var profileNativeOn = ComponentProfiles.CaptureFrom(config, 0);
        Assert.Equal(DisplayMode.InGameText, profileNativeOn.Surfaces[nameof(TranslationSurface.Talk)].Mode);
        Assert.Equal(DisplayMode.NativePage, profileNativeOn.Surfaces[nameof(TranslationSurface.Duties)].Mode);

        config.NativeUiEnabled = false;
        var profileNativeOff = ComponentProfiles.CaptureFrom(config, 1);
        Assert.Equal(DisplayMode.InGameText, profileNativeOff.Surfaces[nameof(TranslationSurface.Duties)].Mode);
    }

    [Fact]
    public void ImportJson_HandlesCaseInsensitiveSurfaceKeys()
    {
        const string json = """
            {
              "formatVersion": 1,
              "translation": {
                "variant": "Simplified"
              },
              "current": {
                "nativeUiEnabled": true,
                "surfaces": {
                  "talk": { "mode": "InGameText", "showEnglish": true }
                }
              }
            }
            """;

        var config = new Configuration();
        var result = ComponentProfiles.ImportJson(json, config);

        Assert.True(result.Success);
        Assert.Equal(DisplayMode.InGameText, config.TalkSettings.Mode);
        Assert.True(config.TalkSettings.ShowEnglish);
    }

    [Fact]
    public void ExportToFile_And_ImportFromFile_HandleUtf8BomEmptyAndAtomicWrite()
    {
        var source = new Configuration();
        ComponentPresets.Apply(source, ComponentPreset.PluginSafe);

        var exportPath = Path.Combine(_tempDir, "profile-export.json");
        var exportResult = ComponentProfiles.ExportToFile(exportPath, source);
        Assert.True(exportResult.Success);
        Assert.True(File.Exists(exportPath));
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));

        var bomPath = Path.Combine(_tempDir, "profile-bom.json");
        var jsonBytes = File.ReadAllBytes(exportPath);
        var preamble = System.Text.Encoding.UTF8.GetPreamble();
        byte[] withBom = [.. preamble, .. jsonBytes];
        File.WriteAllBytes(bomPath, withBom);

        var imported = new Configuration();
        var bomResult = ComponentProfiles.ImportFromFile(bomPath, imported);
        Assert.True(bomResult.Success);

        var emptyPath = Path.Combine(_tempDir, "empty.json");
        File.WriteAllBytes(emptyPath, []);
        var emptyResult = ComponentProfiles.ImportFromFile(emptyPath, new Configuration());
        Assert.Equal(ProfileTransferError.EmptyFile, emptyResult.Error);
    }
}
