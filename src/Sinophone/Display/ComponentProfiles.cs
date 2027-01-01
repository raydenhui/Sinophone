using System.Text;
using System.Text.Json.Serialization;

namespace Sinophone.Display;

/// <summary>
/// A saved set of component modes, Show English toggles, and component sub-options.
/// Serialized inside <see cref="Configuration.CustomProfiles"/> and portable export files.
/// </summary>
[Serializable]
public sealed class CustomComponentProfile
{
    public int Slot { get; set; }

    public string Name { get; set; } = string.Empty;

    public bool NativeUiEnabled { get; set; }

    public StoryPagePolicy StoryPages { get; set; } = StoryPagePolicy.None;

    public bool PageSensitiveSheets { get; set; }

    public bool ShowSpeakerName { get; set; } = true;

    public bool SelectionYesNo { get; set; } = true;

    public bool SelectionString { get; set; } = true;

    public bool SelectionIconString { get; set; } = true;

    public bool SelectionOk { get; set; } = true;

    public bool SelectionCutScene { get; set; } = true;

    public Dictionary<string, SurfacePreference> Surfaces { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Portable language and translation source settings included in an export file.</summary>
public sealed class TranslationSettingsSnapshot
{
    public ChineseVariant Variant { get; set; } = ChineseVariant.Traditional;

    public ChineseConversion Conversion { get; set; } = ChineseConversion.None;

    public bool UseFallbackVariant { get; set; }

    public bool DownloadBothVariants { get; set; } = true;

    public InterfaceLanguage InterfaceLanguage { get; set; } = InterfaceLanguage.Auto;
}

/// <summary>Versioned JSON container for exporting and importing Sinophone settings across installs.</summary>
public sealed class SettingsExportDocument
{
    public int FormatVersion { get; set; } = ComponentProfiles.CurrentExportFormatVersion;

    public TranslationSettingsSnapshot? Translation { get; set; }

    public CustomComponentProfile? Current { get; set; }

    public List<CustomComponentProfile>? CustomProfiles { get; set; }
}

/// <summary>Counts of effective display modes inside a saved component profile.</summary>
public readonly record struct ProfileModeSummary(int NativePage, int InGameText, int Overlay, int Off);

/// <summary>Failure classification for profile file export and import.</summary>
public enum ProfileTransferError
{
    None,
    EmptyPath,
    FileNotFound,
    FileTooLarge,
    EmptyFile,
    InvalidJson,
    UnsupportedVersion,
    InvalidFormat,
    IoError,
}

/// <summary>Result of exporting or importing a portable settings file.</summary>
public sealed record ProfileTransferResult(
    bool Success,
    ProfileTransferError Error = ProfileTransferError.None,
    string? Detail = null,
    int ImportedCustomSlotCount = 0);

/// <summary>
/// Manages user-saved custom component profile slots and portable JSON export/import.
/// </summary>
public static class ComponentProfiles
{
    public const int SlotCount = 4;
    public const int MaxProfileNameLength = 32;
    public const int CurrentExportFormatVersion = 1;
    public const long MaxImportFileBytes = 2 * 1024 * 1024;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Returns the saved profile for <paramref name="slot"/>, or null when empty.</summary>
    public static CustomComponentProfile? FindSlot(Configuration configuration, int slot)
    {
        if ((uint)slot >= SlotCount || configuration.CustomProfiles is null)
            return null;

        for (var i = 0; i < configuration.CustomProfiles.Count; i++)
        {
            var profile = configuration.CustomProfiles[i];
            if (profile is not null && profile.Slot == slot)
                return profile;
        }

        return null;
    }

    /// <summary>Captures the current component settings from <paramref name="configuration"/>.</summary>
    public static CustomComponentProfile CaptureFrom(Configuration configuration, int slot, string? name = null)
    {
        var surfaces = new Dictionary<string, SurfacePreference>(SurfaceRegistry.All.Count, StringComparer.OrdinalIgnoreCase);
        var anyNativePage = false;

        foreach (var descriptor in SurfaceRegistry.All)
        {
            var pref = configuration.SurfaceSettingsFor(descriptor.Surface);
            // Read raw pref.Mode instead of EffectiveUiMode so developer PageAllSheets does not overwrite saved profiles.
            var mode = SanitizeMode(descriptor, pref.Mode, configuration.NativeUiEnabled);
            if (mode == DisplayMode.NativePage)
                anyNativePage = true;

            surfaces[descriptor.Surface.ToString()] = new SurfacePreference
            {
                Mode = mode,
                ShowEnglish = descriptor.SupportsShowEnglish && pref.ShowEnglish,
                ShowQuickToggle = !QuickTogglePolicy.SupportsQuickToggle(descriptor.Surface) || pref.ShowQuickToggle,
            };
        }

        return new CustomComponentProfile
        {
            Slot = slot,
            Name = SanitizeName(name),
            NativeUiEnabled = configuration.NativeUiEnabled || anyNativePage,
            StoryPages = Enum.IsDefined(configuration.StoryPages) ? configuration.StoryPages : StoryPagePolicy.None,
            PageSensitiveSheets = configuration.PageSensitiveSheets,
            ShowSpeakerName = configuration.ShowSpeakerName,
            SelectionYesNo = configuration.SelectionYesNo,
            SelectionString = configuration.SelectionString,
            SelectionIconString = configuration.SelectionIconString,
            SelectionOk = configuration.SelectionOk,
            SelectionCutScene = configuration.SelectionCutScene,
            Surfaces = surfaces,
        };
    }

    /// <summary>
    /// Saves the current component settings into <paramref name="slot"/>. Preserves any existing
    /// custom slot name when <paramref name="name"/> is null.
    /// </summary>
    public static CustomComponentProfile SaveSlot(Configuration configuration, int slot, string? name = null)
    {
        ValidateSlotIndex(slot);
        configuration.CustomProfiles ??= [];

        var existing = FindSlot(configuration, slot);
        var resolvedName = name is null ? existing?.Name : name;
        var captured = CaptureFrom(configuration, slot, resolvedName);

        UpsertSlot(configuration.CustomProfiles, captured);
        return captured;
    }

    /// <summary>Applies the saved profile in <paramref name="slot"/> to <paramref name="configuration"/>.</summary>
    public static bool TryLoadSlot(Configuration configuration, int slot)
    {
        var profile = FindSlot(configuration, slot);
        if (profile is null)
            return false;

        ApplyProfile(configuration, profile);
        return true;
    }

    /// <summary>Renames a saved custom slot. Blank input resets to the default slot label.</summary>
    public static bool RenameSlot(Configuration configuration, int slot, string? newName)
    {
        var existing = FindSlot(configuration, slot);
        if (existing is null)
            return false;

        existing.Name = SanitizeName(newName);
        return true;
    }

    /// <summary>Clears a saved custom slot. Returns true if a saved profile was removed.</summary>
    public static bool ClearSlot(Configuration configuration, int slot)
    {
        if ((uint)slot >= SlotCount || configuration.CustomProfiles is null)
            return false;

        var removed = configuration.CustomProfiles.RemoveAll(p => p is null || p.Slot == slot);
        return removed > 0;
    }

    /// <summary>
    /// Returns the lowest slot index whose saved profile matches <paramref name="configuration"/>,
    /// or null when no saved custom slot matches.
    /// </summary>
    public static int? DetectActiveSlot(Configuration configuration)
    {
        if (!configuration.Enabled || configuration.PageAllSheets || configuration.CustomProfiles is null)
            return null;

        for (var slot = 0; slot < SlotCount; slot++)
        {
            var profile = FindSlot(configuration, slot);
            if (profile is not null && MatchesProfile(configuration, profile))
                return slot;
        }

        return null;
    }

    /// <summary>Counts effective display modes in <paramref name="profile"/> for tooltip summaries.</summary>
    public static ProfileModeSummary SummarizeModes(CustomComponentProfile profile)
    {
        var nativePage = 0;
        var inGameText = 0;
        var overlay = 0;
        var off = 0;

        foreach (var descriptor in SurfaceRegistry.All)
        {
            switch (EffectiveProfileMode(profile, descriptor))
            {
                case DisplayMode.NativePage:
                    nativePage++;
                    break;
                case DisplayMode.InGameText:
                    inGameText++;
                    break;
                case DisplayMode.Overlay:
                    overlay++;
                    break;
                default:
                    off++;
                    break;
            }
        }

        return new ProfileModeSummary(nativePage, inGameText, overlay, off);
    }

    /// <summary>Applies a component profile snapshot to <paramref name="configuration"/>.</summary>
    public static void ApplyProfile(Configuration configuration, CustomComponentProfile profile)
    {
        configuration.Enabled = true;
        configuration.PageAllSheets = false;

        var anyNativePage = false;
        foreach (var descriptor in SurfaceRegistry.All)
        {
            var target = configuration.SurfaceSettingsFor(descriptor.Surface);
            if (TryGetProfileSurface(profile, descriptor.Surface, out var saved))
            {
                var mode = SanitizeMode(descriptor, saved.Mode, profile.NativeUiEnabled);
                target.Mode = mode;
                if (descriptor.SupportsShowEnglish)
                    target.ShowEnglish = saved.ShowEnglish;
                if (QuickTogglePolicy.SupportsQuickToggle(descriptor.Surface))
                    target.ShowQuickToggle = saved.ShowQuickToggle;
                if (mode == DisplayMode.NativePage)
                    anyNativePage = true;
            }
            else
            {
                target.Mode = DisplayMode.Off;
                if (descriptor.SupportsShowEnglish)
                    target.ShowEnglish = ComponentPresets.DefaultShowEnglishFor(descriptor.Surface);
                if (QuickTogglePolicy.SupportsQuickToggle(descriptor.Surface))
                    target.ShowQuickToggle = true;
            }
        }

        configuration.NativeUiEnabled = profile.NativeUiEnabled || anyNativePage;
        configuration.StoryPages = Enum.IsDefined(profile.StoryPages) ? profile.StoryPages : StoryPagePolicy.None;
        configuration.PageSensitiveSheets = profile.PageSensitiveSheets;
        configuration.ShowSpeakerName = profile.ShowSpeakerName;
        configuration.SelectionYesNo = profile.SelectionYesNo;
        configuration.SelectionString = profile.SelectionString;
        configuration.SelectionIconString = profile.SelectionIconString;
        configuration.SelectionOk = profile.SelectionOk;
        configuration.SelectionCutScene = profile.SelectionCutScene;
    }

    /// <summary>Serializes translation settings, current component settings, and custom slots to JSON.</summary>
    public static string ExportJson(Configuration configuration)
    {
        var customSlots = new List<CustomComponentProfile>(SlotCount);
        for (var slot = 0; slot < SlotCount; slot++)
        {
            var existing = FindSlot(configuration, slot);
            if (existing is not null)
                customSlots.Add(SanitizeProfile(existing, slot));
        }

        var doc = new SettingsExportDocument
        {
            FormatVersion = CurrentExportFormatVersion,
            Translation = new TranslationSettingsSnapshot
            {
                Variant = configuration.Variant,
                Conversion = configuration.Conversion,
                UseFallbackVariant = configuration.UseFallbackVariant,
                DownloadBothVariants = configuration.DownloadBothVariants,
                InterfaceLanguage = configuration.InterfaceLanguage,
            },
            Current = CaptureFrom(configuration, slot: -1),
            CustomProfiles = customSlots,
        };

        return JsonSerializer.Serialize(doc, JsonOptions);
    }

    /// <summary>Writes the portable settings JSON file to <paramref name="filePath"/>.</summary>
    public static ProfileTransferResult ExportToFile(string? filePath, Configuration configuration)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return new ProfileTransferResult(false, ProfileTransferError.EmptyPath);

        string? temporary = null;
        try
        {
            var targetPath = EnsureJsonExtension(filePath.Trim());
            var dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var json = ExportJson(configuration);
            temporary = $"{targetPath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temporary, json, Utf8NoBom);
            File.Move(temporary, targetPath, overwrite: true);
            return new ProfileTransferResult(true, Detail: Path.GetFileName(targetPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            TryDeleteTemporary(temporary);
            return new ProfileTransferResult(false, ProfileTransferError.IoError, ex.Message);
        }
    }

    private static void TryDeleteTemporary(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return;

        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }

    /// <summary>
    /// Validates and applies an exported settings JSON payload to <paramref name="configuration"/>.
    /// Leaves <paramref name="configuration"/> untouched if validation fails.
    /// </summary>
    public static ProfileTransferResult ImportJson(string? json, Configuration configuration)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new ProfileTransferResult(false, ProfileTransferError.EmptyFile);

        SettingsExportDocument? doc;
        try
        {
            doc = JsonSerializer.Deserialize<SettingsExportDocument>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            return new ProfileTransferResult(false, ProfileTransferError.InvalidJson, ex.Message);
        }

        if (doc is null)
            return new ProfileTransferResult(false, ProfileTransferError.InvalidFormat);

        if (doc.FormatVersion < 1)
            return new ProfileTransferResult(false, ProfileTransferError.InvalidFormat);

        if (doc.FormatVersion > CurrentExportFormatVersion)
            return new ProfileTransferResult(false, ProfileTransferError.UnsupportedVersion, doc.FormatVersion.ToString());

        if (doc.Translation is null && doc.Current is null && doc.CustomProfiles is null)
            return new ProfileTransferResult(false, ProfileTransferError.InvalidFormat);

        if (doc.Translation is not null && !IsValidTranslationSnapshot(doc.Translation))
            return new ProfileTransferResult(false, ProfileTransferError.InvalidFormat);

        if (doc.Current is not null && !IsValidProfile(doc.Current))
            return new ProfileTransferResult(false, ProfileTransferError.InvalidFormat);

        List<CustomComponentProfile>? sanitizedSlots = null;
        if (doc.CustomProfiles is not null)
        {
            sanitizedSlots = new List<CustomComponentProfile>(SlotCount);
            foreach (var rawProfile in doc.CustomProfiles)
            {
                if (rawProfile is null || !IsValidProfile(rawProfile))
                    return new ProfileTransferResult(false, ProfileTransferError.InvalidFormat);

                if ((uint)rawProfile.Slot >= SlotCount)
                    continue;

                UpsertSlot(sanitizedSlots, SanitizeProfile(rawProfile, rawProfile.Slot));
            }
        }

        // Validation succeeded; commit changes cleanly.
        if (doc.Translation is not null)
        {
            configuration.Variant = doc.Translation.Variant;
            configuration.Conversion = doc.Translation.Conversion;
            configuration.UseFallbackVariant = doc.Translation.UseFallbackVariant;
            configuration.DownloadBothVariants = doc.Translation.DownloadBothVariants;
            configuration.InterfaceLanguage = doc.Translation.InterfaceLanguage;
        }

        if (doc.Current is not null)
            ApplyProfile(configuration, doc.Current);

        if (sanitizedSlots is not null)
            configuration.CustomProfiles = sanitizedSlots;

        return new ProfileTransferResult(
            true,
            ImportedCustomSlotCount: sanitizedSlots?.Count ?? 0);
    }

    /// <summary>Reads, validates, and applies a portable settings JSON file.</summary>
    public static ProfileTransferResult ImportFromFile(string? filePath, Configuration configuration)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return new ProfileTransferResult(false, ProfileTransferError.EmptyPath);

        try
        {
            var trimmedPath = filePath.Trim();
            using var stream = new FileStream(trimmedPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var memory = new MemoryStream();
            var buffer = new byte[8192];
            long total = 0;
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                total += read;
                if (total > MaxImportFileBytes)
                    return new ProfileTransferResult(false, ProfileTransferError.FileTooLarge);

                memory.Write(buffer, 0, read);
            }

            if (total == 0)
                return new ProfileTransferResult(false, ProfileTransferError.EmptyFile);

            memory.Position = 0;
            using var reader = new StreamReader(memory, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var json = reader.ReadToEnd();
            var result = ImportJson(json, configuration);
            return result.Success
                ? result with { Detail = Path.GetFileName(trimmedPath) }
                : result;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new ProfileTransferResult(false, ProfileTransferError.FileNotFound, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            return new ProfileTransferResult(false, ProfileTransferError.IoError, ex.Message);
        }
    }

    /// <summary>Ensures saved custom profiles are non-null, within bounds, and free of duplicates.</summary>
    public static void NormalizeSlots(Configuration configuration)
    {
        if (configuration.CustomProfiles is null)
        {
            configuration.CustomProfiles = [];
            return;
        }

        var cleaned = new List<CustomComponentProfile>(SlotCount);
        foreach (var raw in configuration.CustomProfiles)
        {
            if (raw is null || (uint)raw.Slot >= SlotCount)
                continue;

            UpsertSlot(cleaned, SanitizeProfile(raw, raw.Slot));
        }

        configuration.CustomProfiles = cleaned;
    }

    internal static string SanitizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        var builder = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            if (!char.IsControl(ch))
                builder.Append(ch);
        }

        var cleaned = builder.ToString();
        while (cleaned.Contains("##", StringComparison.Ordinal))
            cleaned = cleaned.Replace("##", string.Empty, StringComparison.Ordinal);

        cleaned = cleaned.Trim();
        if (cleaned.Length <= MaxProfileNameLength)
            return cleaned;

        var end = MaxProfileNameLength;
        if (char.IsHighSurrogate(cleaned[end - 1]))
            end--;

        return cleaned[..end].TrimEnd();
    }

    private static string EnsureJsonExtension(string path)
        => path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            ? path
            : path + ".json";

    private static void ValidateSlotIndex(int slot)
    {
        if ((uint)slot >= SlotCount)
            throw new ArgumentOutOfRangeException(nameof(slot), slot, $"Slot must be between 0 and {SlotCount - 1}.");
    }

    private static void UpsertSlot(List<CustomComponentProfile> slots, CustomComponentProfile profile)
    {
        for (var i = 0; i < slots.Count; i++)
        {
            if (slots[i].Slot == profile.Slot)
            {
                slots[i] = profile;
                return;
            }
        }

        slots.Add(profile);
        slots.Sort(static (a, b) => a.Slot.CompareTo(b.Slot));
    }

    private static bool IsValidTranslationSnapshot(TranslationSettingsSnapshot snapshot)
        => Enum.IsDefined(snapshot.Variant)
           && Enum.IsDefined(snapshot.Conversion)
           && Enum.IsDefined(snapshot.InterfaceLanguage);

    private static bool IsValidProfile(CustomComponentProfile profile)
    {
        if (!Enum.IsDefined(profile.StoryPages))
            return false;

        if (profile.Surfaces is null)
            return true;

        foreach (var (_, pref) in profile.Surfaces)
        {
            if (pref is null || !Enum.IsDefined(pref.Mode))
                return false;
        }

        return true;
    }

    private static CustomComponentProfile SanitizeProfile(CustomComponentProfile raw, int slot)
    {
        var surfaces = new Dictionary<string, SurfacePreference>(SurfaceRegistry.All.Count, StringComparer.OrdinalIgnoreCase);
        var anyNativePage = false;

        foreach (var descriptor in SurfaceRegistry.All)
        {
            if (TryGetProfileSurface(raw, descriptor.Surface, out var saved))
            {
                var mode = SanitizeMode(descriptor, saved.Mode, raw.NativeUiEnabled);
                if (mode == DisplayMode.NativePage)
                    anyNativePage = true;

                surfaces[descriptor.Surface.ToString()] = new SurfacePreference
                {
                    Mode = mode,
                    ShowEnglish = descriptor.SupportsShowEnglish && saved.ShowEnglish,
                    ShowQuickToggle = !QuickTogglePolicy.SupportsQuickToggle(descriptor.Surface) || saved.ShowQuickToggle,
                };
            }
            else
            {
                surfaces[descriptor.Surface.ToString()] = new SurfacePreference
                {
                    Mode = DisplayMode.Off,
                    ShowEnglish = descriptor.SupportsShowEnglish && ComponentPresets.DefaultShowEnglishFor(descriptor.Surface),
                    ShowQuickToggle = true,
                };
            }
        }

        return new CustomComponentProfile
        {
            Slot = slot,
            Name = SanitizeName(raw.Name),
            NativeUiEnabled = raw.NativeUiEnabled || anyNativePage,
            StoryPages = Enum.IsDefined(raw.StoryPages) ? raw.StoryPages : StoryPagePolicy.None,
            PageSensitiveSheets = raw.PageSensitiveSheets,
            ShowSpeakerName = raw.ShowSpeakerName,
            SelectionYesNo = raw.SelectionYesNo,
            SelectionString = raw.SelectionString,
            SelectionIconString = raw.SelectionIconString,
            SelectionOk = raw.SelectionOk,
            SelectionCutScene = raw.SelectionCutScene,
            Surfaces = surfaces,
        };
    }

    private static bool MatchesProfile(Configuration configuration, CustomComponentProfile profile)
    {
        if (configuration.NativeUiEnabled != profile.NativeUiEnabled
            || configuration.StoryPages != profile.StoryPages
            || configuration.PageSensitiveSheets != profile.PageSensitiveSheets
            || configuration.ShowSpeakerName != profile.ShowSpeakerName
            || configuration.SelectionYesNo != profile.SelectionYesNo
            || configuration.SelectionString != profile.SelectionString
            || configuration.SelectionIconString != profile.SelectionIconString
            || configuration.SelectionOk != profile.SelectionOk
            || configuration.SelectionCutScene != profile.SelectionCutScene)
        {
            return false;
        }

        foreach (var descriptor in SurfaceRegistry.All)
        {
            var expectedMode = EffectiveProfileMode(profile, descriptor);
            var actualMode = ComponentPresets.IsSupersededInUi(configuration, descriptor.Surface)
                ? DisplayMode.Off
                : ComponentPresets.EffectiveUiMode(configuration, descriptor.Surface);

            if (actualMode != expectedMode)
                return false;

            if (descriptor.SupportsShowEnglish && expectedMode != DisplayMode.Off)
            {
                var expectedShowEnglish = TryGetProfileSurface(profile, descriptor.Surface, out var saved)
                    ? saved.ShowEnglish
                    : ComponentPresets.DefaultShowEnglishFor(descriptor.Surface);
                if (configuration.SurfaceSettingsFor(descriptor.Surface).ShowEnglish != expectedShowEnglish)
                    return false;
            }

            if (QuickTogglePolicy.SupportsQuickToggle(descriptor.Surface) && expectedMode == DisplayMode.InGameText)
            {
                var expectedShowQuickToggle = !TryGetProfileSurface(profile, descriptor.Surface, out var saved)
                    || saved.ShowQuickToggle;
                if (configuration.SurfaceSettingsFor(descriptor.Surface).ShowQuickToggle != expectedShowQuickToggle)
                    return false;
            }
        }

        return true;
    }

    private static DisplayMode EffectiveProfileMode(CustomComponentProfile profile, SurfaceDescriptor descriptor)
    {
        if (descriptor.SupersededByPageSurface is { } pageSurface
            && TryGetProfileSurface(profile, pageSurface, out var sibling)
            && SanitizeMode(SurfaceRegistry.For(pageSurface), sibling.Mode, profile.NativeUiEnabled) == DisplayMode.NativePage)
        {
            return DisplayMode.Off;
        }

        return TryGetProfileSurface(profile, descriptor.Surface, out var saved)
            ? SanitizeMode(descriptor, saved.Mode, profile.NativeUiEnabled)
            : DisplayMode.Off;
    }

    private static bool TryGetProfileSurface(
        CustomComponentProfile profile,
        TranslationSurface surface,
        out SurfacePreference preference)
    {
        if (profile.Surfaces is not null)
        {
            var key = surface.ToString();
            if (profile.Surfaces.TryGetValue(key, out var found) && found is not null)
            {
                preference = found;
                return true;
            }

            // Fallback when a caller constructed Surfaces with a case-sensitive comparer.
            if (!ReferenceEquals(profile.Surfaces.Comparer, StringComparer.OrdinalIgnoreCase))
            {
                foreach (var (k, v) in profile.Surfaces)
                {
                    if (v is not null && string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
                    {
                        preference = v;
                        return true;
                    }
                }
            }
        }

        preference = null!;
        return false;
    }

    private static DisplayMode SanitizeMode(SurfaceDescriptor descriptor, DisplayMode mode, bool nativeUiEnabled = false)
    {
        if (mode == DisplayMode.Auto)
        {
            if (descriptor.SupportsPage && nativeUiEnabled)
                return DisplayMode.NativePage;
            if (descriptor.SupportsInGameText)
                return DisplayMode.InGameText;
            if (descriptor.SupportsOverlay)
                return DisplayMode.Overlay;
            return DisplayMode.Off;
        }

        return mode switch
        {
            DisplayMode.NativePage => descriptor.SupportsPage ? DisplayMode.NativePage : DisplayMode.Off,
            DisplayMode.InGameText => descriptor.SupportsInGameText ? DisplayMode.InGameText : DisplayMode.Off,
            DisplayMode.Overlay => descriptor.SupportsOverlay ? DisplayMode.Overlay : DisplayMode.Off,
            _ => DisplayMode.Off,
        };
    }
}
