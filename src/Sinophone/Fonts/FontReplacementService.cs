using Action = System.Action;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;

using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.System.Resource;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;
using FFXIVClientStructs.FFXIV.Client.UI;

using ClientFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;
using FileMode = FFXIVClientStructs.FFXIV.Client.System.File.FileMode;
using LuminaCrc32 = Lumina.Misc.Crc32;

namespace Sinophone.Fonts;

/// <summary>
/// Replaces the game's own font files with a pack the user supplies, so native mode can draw
/// Chinese without Penumbra or TexTools.
/// </summary>
/// <remarks>
/// The game asks its resource manager for each file, then reads it through <c>ReadSqPack</c>. For a
/// font file the pack replaces, this service first rewrites the request path and hash in
/// <c>GetResourceSync</c> / <c>GetResourceAsync</c>, so the handle is keyed to the extracted file,
/// and then points the descriptor at that file and lets the game's own <c>ReadFile</c> read it.
/// A replaced <c>.tex</c> also needs the game's own local texture loader: like Penumbra, this
/// service reports the texture as absent from the game's resource state file, which makes the
/// normal texture load fail, and then loads the file with the game's <c>LoadTexFileLocal</c>.
/// Every other game file is left alone.
/// <para/>
/// The file redirection follows Penumbra's resource loader and the MIT-licensed VFXEditor code at
/// commit <c>8be61a5</c> (<c>VFXEditor/Interop/ResourceLoader.Replace.cs</c>). The texture path
/// follows Penumbra's <c>RsfService</c>. The signatures, the descriptor layout and the stack file
/// interface are theirs. See THIRD-PARTY-NOTICES.md.
/// </remarks>
public sealed unsafe class FontReplacementService : IDisposable
{
    // Signatures used by the MIT-licensed VFXEditor code at commit 8be61a5, and by Penumbra's
    // GameData. ReadSqPack is a file thread entry; ReadFile is the game's own unpacked-file read.
    private const string ReadSqPackSignature = "40 56 41 56 48 83 EC ?? 0F BE 02";
    private const string ReadFileSignature =
        "48 89 5C 24 ?? 48 89 6C 24 ?? 48 89 74 24 ?? 57 41 54 41 55 41 56 41 57 48 81 EC ?? ?? ?? ?? " +
        "48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 84 24 ?? ?? ?? ?? 48 63 42";

    // Penumbra's texture signatures. The game cannot load a local .tex on its own since Dawntrail:
    // TextureResourceHandle.OnLoad checks the file's state in the game's resource state file first,
    // so a file from disk has no state and the load fails unless it is served by LoadTexFileLocal.
    private const string CheckFileStateSignature = "E8 ?? ?? ?? ?? 48 85 C0 74 ?? 4C 8B C8 44 0F B6 C5";
    private const string TextureOnLoadSignature =
        "40 53 55 41 54 41 55 41 56 41 57 48 81 EC ?? ?? ?? ?? 48 8B D9";
    private const string LoadTexFileLocalSignature =
        "48 89 5C 24 ?? 48 89 6C 24 ?? 48 89 74 24 ?? 48 89 7C 24 ?? 41 56 48 83 EC ?? 49 8B E8 44 88 4C 24";
    private const string UpdateTexCategorySignature = "0F B7 41 ?? FF C8";
    private const string LodConfigSignature = "48 8B 05 ?? ?? ?? ?? B3";

    // Penumbra's FontReloader / FFXIVClientStructs AtkModule vtable slot that unloads and
    // rebuilds font atlases on the framework thread.
    internal const int FontReloadVTableIndex = 43;

    private const int FileInterfaceOffset = 0x30;
    private const int ResourceHandleOffset = 0x50;
    private const int FilePathOffset = 0x70;
    private const int FilePathLength = FontPackFiles.MaxLocalPathLength;
    private const int FileInterfaceCharOffset = 0x11;

    /// <summary>Characters a caller's interface buffer needs for <c>WriteUnpackedPath</c>.</summary>
    internal const int InterfaceCharLength = FileInterfaceCharOffset + FilePathLength + 1;

    private const string FontDirectoryName = "fonts";

    private static readonly string[] PenumbraResolveLabels =
    [
        "Penumbra.ResolvePlayerPath",
        "Penumbra.ResolveDefaultPath",
    ];

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly Configuration _configuration;
    private readonly IGameInteropProvider _interop;
    private readonly ISigScanner _sigScanner;
    private readonly IClientState _clientState;
    private readonly IFramework _framework;
    private readonly PluginLog _log;
    private readonly Action? _onFontReloaded;
    private readonly Action? _saveConfiguration;
    private readonly Func<bool>? _penumbraRegisteredOverride;
    private readonly Func<bool>? _penumbraSuppliesFontsOverride;
    private readonly Func<bool>? _installHooksOverride;
    private readonly Func<Action, bool>? _runOnFrameworkThreadOverride;
    private readonly Func<FontReloadGuardResult>? _evaluateReloadGuardOverride;
    private readonly Action? _performFontReloadOverride;
    private readonly FontPackStore _packs;
    private readonly string _legacyStagingDirectory;

    private Hook<GetResourceSyncDelegate>? _getResourceSyncHook;
    private Hook<GetResourceAsyncDelegate>? _getResourceAsyncHook;
    private Hook<ReadSqPackDelegate>? _readSqPackHook;
    private Hook<CheckFileStateDelegate>? _checkFileStateHook;
    private Hook<TextureOnLoadDelegate>? _textureOnLoadHook;
    private ReadFileDelegate? _readFile;
    private LoadTexFileLocalDelegate? _loadTexFileLocal;
    private UpdateTexCategoryDelegate? _updateTexCategory;
    private nint _lodConfig;
    private readonly FontRedirectRegistry _registry = new();
    private readonly ConcurrentDictionary<string, byte> _loggedRedirects = new(StringComparer.OrdinalIgnoreCase);

    // Set by the CheckFileState detour and read by the texture load detour, on the same thread.
    private readonly ThreadLocal<bool> _textureFailedOnPurpose = new(() => false);
    private bool _requested;
    private string _activePackId = string.Empty;
    private string _appliedPackId = string.Empty;
    private int _reloading;
    private int _deferredRemovalVersion;
    private string _cachedExistencePackId = string.Empty;
    private int _cachedExistenceVersion = -1;
    private bool _cachedExistenceResult;
    private bool _disposed;

    // The load-time Penumbra check runs before Penumbra registers its IPC. Until that window
    // closes, a second font replacement can turn up and mix its files with ours, which renders
    // some text as the missing-glyph mark.
    private bool _watchingPenumbra;
    private DateTime _penumbraWatchUntil;
    private bool _servedAnyFont;

    public FontReplacementService(
        Configuration configuration,
        IDalamudPluginInterface pluginInterface,
        IGameInteropProvider interop,
        ISigScanner sigScanner,
        IClientState clientState,
        IFramework framework,
        IPluginLog log,
        Action? onFontReloaded = null)
    {
        _configuration = configuration;
        _pluginInterface = pluginInterface;
        _interop = interop;
        _sigScanner = sigScanner;
        _clientState = clientState;
        _framework = framework;
        _log = new PluginLog(log, configuration, LogCategory.NativeText);
        _onFontReloaded = onFontReloaded;
        _saveConfiguration = () => _pluginInterface.SavePluginConfig(_configuration);
        _packs = new FontPackStore(pluginInterface.GetPluginConfigDirectory());
        _legacyStagingDirectory = Path.Combine(pluginInterface.GetPluginConfigDirectory(), FontDirectoryName);
    }

    internal FontReplacementService(
        Configuration configuration,
        string pluginConfigDirectory,
        IPluginLog log,
        Action? onFontReloaded = null,
        Action? saveConfiguration = null,
        Func<bool>? penumbraRegistered = null,
        Func<bool>? penumbraSuppliesFonts = null,
        Func<bool>? installHooks = null,
        Func<Action, bool>? runOnFrameworkThread = null,
        Func<FontReloadGuardResult>? evaluateReloadGuard = null,
        Action? performFontReload = null)
    {
        _configuration = configuration;
        _pluginInterface = null!;
        _interop = null!;
        _sigScanner = null!;
        _clientState = null!;
        _framework = null!;
        _log = new PluginLog(log, configuration, LogCategory.NativeText);
        _onFontReloaded = onFontReloaded;
        _saveConfiguration = saveConfiguration;
        _penumbraRegisteredOverride = penumbraRegistered;
        _penumbraSuppliesFontsOverride = penumbraSuppliesFonts;
        _installHooksOverride = installHooks;
        _runOnFrameworkThreadOverride = runOnFrameworkThread;
        _evaluateReloadGuardOverride = evaluateReloadGuard;
        _performFontReloadOverride = performFontReload;
        _packs = new FontPackStore(pluginConfigDirectory);
        _legacyStagingDirectory = Path.Combine(pluginConfigDirectory, FontDirectoryName);
    }

    internal void MarkPackAppliedForTests(string packId, IReadOnlyDictionary<string, string> localPaths)
    {
        _registry.Activate(packId, localPaths);
        _activePackId = packId;
        _appliedPackId = packId;
        _cachedExistenceVersion = -1;
    }

    internal void StartWatchingPenumbraForTests(bool requested = true)
    {
        _requested = requested;
        _watchingPenumbra = true;
        _penumbraWatchUntil = DateTime.UtcNow.AddSeconds(45);
    }

    /// <summary>What the settings show. Kept short so it fits beside the pack list.</summary>
    public string Status { get; private set; } = "The built-in font replacement is off.";

    /// <summary>True while the file reader hooks are installed.</summary>
    public bool IsActive => _readSqPackHook is not null;

    /// <summary>True while an in-game font reload is running on the framework thread.</summary>
    public bool IsReloading => Volatile.Read(ref _reloading) != 0;

    /// <summary>True when the selected pack differs from the pack currently applied to FFXIV.</summary>
    public bool HasPendingSelection
    {
        get
        {
            var selected = ActivePackId;
            var exists = SelectedPackExists(selected);
            return FontReloadPolicy.HasPendingChange(
                _configuration.Enabled,
                _configuration.PenumbraSuppliesFonts,
                selected,
                _appliedPackId,
                exists);
        }
    }

    /// <summary>Monotonically incremented whenever added, removed, or hidden packs change.</summary>
    public int PackListVersion => _packs.Version + Volatile.Read(ref _deferredRemovalVersion);

    private bool SelectedPackExists(string selected)
    {
        if (selected.Length == 0)
            return false;

        var version = PackListVersion;
        if (_cachedExistenceVersion == version
            && string.Equals(_cachedExistencePackId, selected, StringComparison.Ordinal))
        {
            return _cachedExistenceResult;
        }

        var exists = !_registry.IsPendingRemoval(selected) && _packs.GetFolder(selected) is not null;
        _cachedExistencePackId = selected;
        _cachedExistenceVersion = version;
        _cachedExistenceResult = exists;
        return exists;
    }

    /// <summary>True when <paramref name="packId"/> is actively loaded by the game right now.</summary>
    public bool IsAppliedPack(string? packId)
    {
        var normalized = packId?.Trim() ?? string.Empty;
        return normalized.Length > 0
               && string.Equals(_appliedPackId, normalized, StringComparison.Ordinal)
               && _registry.ActiveCount > 0;
    }

    /// <summary>Packs excluding entries whose on-disk cleanup is deferred until unload.</summary>
    public IReadOnlyList<FontPackInfo> ListVisiblePacks()
        => _packs.List().Where(pack => !_registry.IsPendingRemoval(pack.Id)).ToArray();

    /// <summary>The packs the user added.</summary>
    public FontPackStore Packs => _packs;

    /// <summary>The folder id of the pack the game reads, or empty for the original font.</summary>
    public string ActivePackId => _configuration.ActiveFontPack?.Trim() ?? string.Empty;

    /// <summary>
    /// Installs the file redirection at plugin startup when enabled. Running before the player
    /// enters the world avoids the in-world font-rebuild crashes seen during hot-reloads.
    /// </summary>
    public void ApplyAtStartup(bool enabled)
    {
        _requested = enabled;

        // The last run saw Penumbra replace the fonts, so this one does not start a second
        // replacement. Keep watching: removing the mod clears the answer for the next start.
        if (enabled && _configuration.PenumbraSuppliesFonts)
        {
            ClearActiveRouting("Penumbra already replaces the game font. The built-in font is off.");
            _watchingPenumbra = true;
            _penumbraWatchUntil = DateTime.UtcNow.AddSeconds(45);
            return;
        }

        // A dev plugin reload happens in the world, after the game has built its fonts. Keep the
        // existing atlas untouched on reload and let the user trigger Apply & reload font explicitly.
        if (enabled && IsInWorld())
        {
            var id = ActivePackId;
            var name = id.Length == 0 ? null : _packs.GetName(id);
            ClearActiveRouting(name is null
                ? "The game's original font is selected."
                : $"Ready: {name}. Click Apply & reload font to activate it.");
            return;
        }

        ApplyCurrent();
    }

    /// <summary>
    /// Called every frame while the plugin is loaded. Penumbra registers after this plugin, so the
    /// check in <see cref="ApplyCurrent"/> can miss and leave two font replacements on the same
    /// files. A missed request mixes two atlases and glyph tables, and some text then draws as the
    /// missing-glyph mark. As soon as Penumbra answers, this backs off for the rest of the session
    /// and remembers it for the next start.
    /// </summary>
    public void WatchPenumbra()
    {
        if (_disposed || !_watchingPenumbra)
            return;

        if (!PenumbraRegistered() && DateTime.UtcNow < _penumbraWatchUntil)
            return;

        _watchingPenumbra = false;
        var supplies = PenumbraSuppliesFonts();
        if (supplies == _configuration.PenumbraSuppliesFonts)
            return;

        _configuration.PenumbraSuppliesFonts = supplies;
        PersistConfiguration();
        _cachedExistenceVersion = -1;
        if (!supplies)
        {
            _log.Info("Font: Penumbra stopped replacing the game font.");
            RefreshSelection(_requested);
            return;
        }

        _log.Info("Font: Penumbra replaces the game font; the built-in font replacement is off.");

        // Only step aside when nothing of ours reached the atlas. Once a font file is loaded, the
        // two sets cannot be separated again without a restart.
        if (!_servedAnyFont)
            ClearActiveRouting("Penumbra already replaces the game font. The built-in font is off.");
    }

    private bool PenumbraRegistered()
    {
        if (_penumbraRegisteredOverride is not null)
            return _penumbraRegisteredOverride();

        try
        {
            return _pluginInterface.GetIpcSubscriber<string, string>(PenumbraResolveLabels[0]).HasFunction;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Reads the login state without ever failing the plugin load over it.</summary>
    private bool IsInWorld()
    {
        try
        {
            return _clientState.IsLoggedIn;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Updates the status after the selection changes. Selecting a pack updates status without
    /// rebuilding the game's font atlas until <see cref="ApplyAndReload"/> is invoked.
    /// </summary>
    public void RefreshSelection(bool enabled)
    {
        if (_disposed)
            return;

        _requested = enabled;
        _cachedExistenceVersion = -1;
        if (!enabled)
        {
            SetStatus(_appliedPackId.Length > 0
                ? "Plugin disabled. Click Apply & reload font to restore the original font."
                : "The built-in font replacement is off.");
            return;
        }

        var id = ActivePackId;
        if (id.Length == 0)
        {
            SetStatus(_appliedPackId.Length > 0
                ? "Original font selected. Click Apply & reload font to restore it."
                : "The game's original font is selected.");
            return;
        }

        var name = _packs.GetName(id);
        if (name is null)
        {
            SetStatus("The selected font pack is missing. Add it again.");
            return;
        }

        if (string.Equals(id, _appliedPackId, StringComparison.Ordinal))
        {
            SetStatus($"Active: {name}.");
            return;
        }

        SetStatus($"Ready: {name}. Click Apply & reload font to apply it.");
        _log.Info("Font pack selection changed: {Status}", Status);
    }

    /// <summary>
    /// Activates the currently configured pack (or clears routing for Original) and dispatches a
    /// live font reload via <c>AtkModule</c> vfunc <see cref="FontReloadVTableIndex"/> on the
    /// framework thread.
    /// </summary>
    public bool ApplyAndReload(bool enabled)
    {
        if (_disposed)
            return false;

        _requested = enabled;
        _cachedExistenceVersion = -1;
        if (PenumbraSuppliesFonts())
        {
            if (!_configuration.PenumbraSuppliesFonts)
            {
                _configuration.PenumbraSuppliesFonts = true;
                PersistConfiguration();
            }

            _registry.ClearActiveRoutes();
            _loggedRedirects.Clear();
            var hadApplied = _appliedPackId.Length > 0 || _servedAnyFont;
            _appliedPackId = string.Empty;
            _activePackId = string.Empty;
            const string penumbraMsg = "Penumbra already replaces the game font. The built-in font is off.";
            if (hadApplied)
            {
                ReloadGameFontsAsync(
                    targetAppliedPackId: string.Empty,
                    restoringOriginal: true,
                    packName: null,
                    activeFileCount: 0,
                    statusOverride: penumbraMsg);
            }
            else
            {
                SetStatus(penumbraMsg);
            }

            return false;
        }

        var id = ActivePackId;
        if (!enabled || id.Length == 0)
        {
            var needsReload = _appliedPackId.Length > 0 || _servedAnyFont;
            if (!needsReload)
            {
                _registry.ClearActiveRoutes();
                _loggedRedirects.Clear();
                _activePackId = string.Empty;
                _appliedPackId = string.Empty;
                SetStatus(enabled
                    ? "The game's original font is selected."
                    : "The built-in font replacement is off.");
                return true;
            }

            SetStatus("Reloading the game's original font...");
            return ReloadGameFontsAsync(
                targetAppliedPackId: string.Empty,
                restoringOriginal: true,
                packName: null,
                activeFileCount: 0,
                prepareRoutes: () =>
                {
                    _registry.ClearActiveRoutes();
                    _loggedRedirects.Clear();
                    _activePackId = string.Empty;
                });
        }

        if (!TryPreparePackPaths(id, out var name, out var localPaths, out var failureStatus))
        {
            _registry.ClearActiveRoutes();
            _activePackId = string.Empty;
            SetStatus(failureStatus!);
            return false;
        }

        if (!InstallHooks(out var hookError))
        {
            SetStatus(hookError);
            _log.Warning("Font pack could not be installed: {Reason}", hookError);
            return false;
        }

        var redirectPaths = FontPackFiles.WithLobbyFallback(localPaths!, out var aliasedLobby);
        SetStatus($"Reloading {name} ({redirectPaths.Count} files)...");

        // Only swap routes and commit _appliedPackId inside the framework-thread reload after the
        // guard passes so a guarded or failed reload leaves routing and pending state intact.
        return ReloadGameFontsAsync(
            targetAppliedPackId: id,
            restoringOriginal: false,
            packName: name,
            activeFileCount: redirectPaths.Count,
            prepareRoutes: () =>
            {
                var count = _registry.Activate(id, redirectPaths);
                _loggedRedirects.Clear();
                _activePackId = id;
                _watchingPenumbra = true;
                _penumbraWatchUntil = DateTime.UtcNow.AddSeconds(45);
                LogPackDetails(name!, localPaths!, count, aliasedLobby);
            });
    }

    /// <summary>
    /// Adds a <c>.ttmp2</c> to the pack list. The pack is copied into the plugin config folder,
    /// so the download can be deleted. Nothing is applied until the next game start.
    /// </summary>
    public FontPackImport Import(string sourcePath)
    {
        var result = _packs.Import(sourcePath);
        if (result.Success)
        {
            _log.Info("Font pack added: {Message}", result.Message);
            SetStatus(result.Message);
        }
        else
        {
            _log.Warning("Font pack refused: {Reason}", result.Message);
            SetStatus(result.Message);
        }

        return result;
    }

    /// <summary>
    /// Removes an added pack. Packs already served in this session are hidden and deleted on
    /// unload so open game file handles do not break.
    /// </summary>
    public void Remove(string id)
    {
        var deferred = false;
        if (!FontReloadPolicy.CanRemoveImmediately(id, _registry.WasPackServed(id)))
        {
            _registry.DeferPackRemoval(id);
            Interlocked.Increment(ref _deferredRemovalVersion);
            deferred = true;
            _log.Info("Font pack {Id} is in use; scheduled removal for plugin unload.", id);
        }
        else if (!_packs.Remove(id))
        {
            SetStatus("The selected font pack is already gone.");
            return;
        }
        else
        {
            _log.Info("Font pack removed: {Id}", id);
        }

        if (!string.Equals(ActivePackId, id, StringComparison.Ordinal))
        {
            if (deferred)
                SetStatus("Font pack hidden and queued for removal on unload.");
            return;
        }

        _configuration.ActiveFontPack = string.Empty;
        RefreshSelection(_requested);
    }

    /// <summary>
    /// Moves the old single-path font setting into the pack list once, so an upgrade keeps the
    /// font the user already chose. Returns true when the configuration changed and should be saved.
    /// </summary>
    public bool MigrateLegacySelection()
    {
        var legacyPath = _configuration.BuiltInFontPackPath?.Trim() ?? string.Empty;
        var wasEnabled = _configuration.BuiltInFontEnabled;
        if (!wasEnabled && legacyPath.Length == 0)
            return false;

        var imported = false;
        if (wasEnabled && ActivePackId.Length == 0)
        {
            FontPackImport? result = null;
            if (legacyPath.Length > 0 && File.Exists(legacyPath))
                result = _packs.Import(legacyPath);

            if (result is not { Success: true } && Directory.Exists(_legacyStagingDirectory))
            {
                var name = legacyPath.Length > 0
                    ? Path.GetFileNameWithoutExtension(legacyPath)
                    : "Imported font";
                result = _packs.Adopt(_legacyStagingDirectory, name);
            }

            _configuration.ActiveFontPack = result is { Success: true, Pack: not null }
                ? result.Pack.Id
                : string.Empty;
            imported = result is { Success: true };
        }

        _configuration.BuiltInFontEnabled = false;
        _configuration.BuiltInFontPackPath = string.Empty;

        // The old staging folder is only in the way when its content moved to a pack. A failed
        // migration leaves it alone: it may be the only copy of the user's font files.
        if (imported)
            TryDeleteDirectory(_legacyStagingDirectory);

        return true;
    }

    private void ApplyCurrent()
    {
        if (_disposed)
            return;

        if (!_requested)
        {
            ClearActiveRouting("The built-in font replacement is off.");
            return;
        }

        var id = ActivePackId;
        if (id.Length == 0)
        {
            ClearActiveRouting("The game's original font is selected.");
            return;
        }

        // Penumbra and this service both replace the same files. Let the mod manager win when it
        // already provides a font, so two redirects never fight over one descriptor.
        if (PenumbraSuppliesFonts())
        {
            if (!_configuration.PenumbraSuppliesFonts)
            {
                _configuration.PenumbraSuppliesFonts = true;
                PersistConfiguration();
            }

            ClearActiveRouting("Penumbra already replaces the game font. The built-in font is off.");
            return;
        }

        if (!TryPreparePackPaths(id, out var name, out var localPaths, out var failureStatus))
        {
            ClearActiveRouting(failureStatus!);
            return;
        }

        if (!InstallHooks(out var error))
        {
            ClearActiveRouting(error);
            _log.Warning("Font pack could not be installed: {Reason}", error);
            return;
        }

        var redirectPaths = FontPackFiles.WithLobbyFallback(localPaths!, out var aliasedLobby);
        var count = _registry.Activate(id, redirectPaths);
        _loggedRedirects.Clear();
        _activePackId = id;
        _appliedPackId = id;
        _watchingPenumbra = true;
        _penumbraWatchUntil = DateTime.UtcNow.AddSeconds(45);
        Status = $"Active: {count} files from {name}.";
        _log.Info("Font pack active at startup: {Status}", Status);
        LogPackDetails(name!, localPaths!, count, aliasedLobby);
    }

    private bool TryPreparePackPaths(
        string id,
        out string? name,
        out IReadOnlyDictionary<string, string>? localPaths,
        out string? failureStatus)
    {
        name = null;
        localPaths = null;
        failureStatus = null;

        var folder = _packs.GetFolder(id);
        if (folder is null)
        {
            failureStatus = "The selected font pack is missing. Add it again.";
            return false;
        }

        var folderGamePaths = Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder)
                .Select(static file => $"common/font/{Path.GetFileName(file).ToLowerInvariant()}")
            : [];
        if (FontPackFiles.ExceedsAtlasLimit(folderGamePaths, out var maxAtlas, out var atlasLimit, out var isLobby))
        {
            var prefix = isLobby ? "font_lobby" : "font";
            var scope = isLobby ? "lobby atlas textures" : "atlas textures";
            failureStatus =
                $"The selected font pack needs {maxAtlas} {scope}, above the game's limit of " +
                $"{atlasLimit}. Re-download or replace it.";
            _log.Warning(
                "Font pack {Id} exceeds the game's {Limit}-texture limit (found {Prefix}{Max}.tex); disabled to prevent a crash.",
                id, atlasLimit, prefix, maxAtlas);
            return false;
        }

        localPaths = FontPackFiles.LocalPathsForFolder(folder);
        var missing = FontPackFiles.MissingRequired(localPaths);
        if (missing.Count > 0)
        {
            failureStatus = $"The selected font pack is incomplete: {missing.Count} required files are missing.";
            _log.Warning("Font pack incomplete; missing {Count} of {Required} files.",
                missing.Count, FontPackFiles.Required.Count);
            return false;
        }

        foreach (var (_, localPath) in localPaths)
        {
            if (!FontPackFiles.FitsDescriptor(localPath))
            {
                failureStatus = "The font pack folder path is too long for the game's file name buffer. " +
                                "Move XIVLauncher's plugin configuration folder to a shorter path.";
                _log.Warning("Font file path too long for the game: {Path}", localPath);
                return false;
            }
        }

        name = _packs.GetName(id) ?? id;
        return true;
    }

    private void LogPackDetails(
        string name,
        IReadOnlyDictionary<string, string> localPaths,
        int redirectedCount,
        bool aliasedLobby)
    {
        if (aliasedLobby)
        {
            _log.Info(
                "Font pack {Name} had no lobby files; mapped {Count} in-game files to title/lobby paths.",
                name, redirectedCount - localPaths.Count);
        }
        else if (!FontPackFiles.HasLobbyFiles(localPaths.Keys))
        {
            _log.Warning(
                "Font pack {Name} has no lobby files and exceeds the {Limit}-texture lobby limit; title screen text stays on the original font. Re-download the Sinophone CJK pack to cover the title screen.",
                name, FontPackFiles.MaxLobbyAtlasTextures);
        }

        var coverage = FontPackCoverage.AnalyzePaths(localPaths);
        if (coverage.HasSmallInGameTables)
        {
            _log.Warning(
                "Font pack {Name} leaves in-game text families Latin-only: {Families}. " +
                "Window titles and tabs may draw the missing-glyph mark.",
                name,
                string.Join(", ", coverage.SmallInGameFamilies));
        }
    }

    private bool ReloadGameFontsAsync(
        string targetAppliedPackId,
        bool restoringOriginal,
        string? packName,
        int activeFileCount,
        string? statusOverride = null,
        Action? prepareRoutes = null)
    {
        if (Interlocked.CompareExchange(ref _reloading, 1, 0) != 0)
        {
            _log.Debug("Font: skipped duplicate reload while a font reload is already pending.");
            return false;
        }

        void ExecuteOnFrameworkThread()
        {
            try
            {
                FontReloadGuardResult guard;
                RaptureAtkModule* raptureAtk = null;
                if (_evaluateReloadGuardOverride is not null)
                {
                    guard = _evaluateReloadGuardOverride();
                }
                else
                {
                    var framework = ClientFramework.Instance();
                    var uiModule = framework is null ? null : framework->GetUIModule();
                    raptureAtk = uiModule is null ? null : uiModule->GetRaptureAtkModule();
                    var penumbra = PenumbraSuppliesFonts();
                    var isReady = raptureAtk is not null && raptureAtk->AtkModule.IsUIReady();

                    guard = FontReloadPolicy.EvaluateGuard(
                        _disposed,
                        _framework.IsFrameworkUnloading,
                        penumbra,
                        reloadInProgress: false,
                        hasAtkModule: raptureAtk is not null,
                        isUiReady: isReady);
                }

                if (guard != FontReloadGuardResult.Allowed)
                {
                    if (guard == FontReloadGuardResult.PenumbraActive && !_configuration.PenumbraSuppliesFonts)
                    {
                        _configuration.PenumbraSuppliesFonts = true;
                        PersistConfiguration();
                    }

                    _log.Warning("Font: skipped hot-reload because guard reported {Guard}.", guard);
                    SetStatus(statusOverride ?? "Could not reload the game font right now; restart the game to apply.");
                    return;
                }

                prepareRoutes?.Invoke();

                if (_performFontReloadOverride is not null)
                {
                    _performFontReloadOverride();
                }
                else
                {
                    var stage = AtkStage.Instance();
                    var fontManager = stage is null ? null : stage->AtkFontManager;
                    var setupBefore = fontManager is null ? 0u : fontManager->SetupState;
                    var countBefore = fontManager is null ? 0 : fontManager->FontCount;

                    _log.Info(
                        "Font: invoking AtkModule reload slot {Slot} (scene={Scene}, setupStateBefore={SetupBefore}, fontsBefore={CountBefore}).",
                        FontReloadVTableIndex,
                        raptureAtk->UIScene,
                        setupBefore,
                        countBefore);

                    var reload = ((delegate* unmanaged<AtkModule*, bool, bool, void>*)
                        raptureAtk->AtkModule.VirtualTable)[FontReloadVTableIndex];
                    reload(&raptureAtk->AtkModule, false, true);

                    var setupAfter = fontManager is null ? 0u : fontManager->SetupState;
                    var countAfter = fontManager is null ? 0 : fontManager->FontCount;
                    _log.Info(
                        "Font: reload call finished (setupStateAfter={SetupAfter}, fontsAfter={CountAfter}).",
                        setupAfter,
                        countAfter);
                }

                _appliedPackId = targetAppliedPackId;
                _cachedExistenceVersion = -1;

                SetStatus(statusOverride ?? (restoringOriginal
                    ? "The game's original font is active."
                    : $"Active: {activeFileCount} files from {packName} (reloaded)."));

                try
                {
                    _onFontReloaded?.Invoke();
                }
                catch (Exception ex)
                {
                    _log.Warning(ex, "Font: post-reload UI refresh failed.");
                }
            }
            catch (Exception ex)
            {
                _log.Warning(ex, "Font: AtkModule font reload threw an exception.");
                SetStatus("Font reload failed. Restart the game to apply.");
            }
            finally
            {
                Volatile.Write(ref _reloading, 0);
            }
        }

        try
        {
            if (_runOnFrameworkThreadOverride is not null)
            {
                if (!_runOnFrameworkThreadOverride(ExecuteOnFrameworkThread))
                {
                    Volatile.Write(ref _reloading, 0);
                    SetStatus("Could not schedule font reload. Restart the game to apply.");
                    return false;
                }

                return true;
            }

            _ = _framework.RunOnFrameworkThread(ExecuteOnFrameworkThread);
            return true;
        }
        catch (Exception ex)
        {
            Volatile.Write(ref _reloading, 0);
            _log.Warning(ex, "Font: could not schedule framework thread reload.");
            SetStatus("Could not schedule font reload. Restart the game to apply.");
            return false;
        }
    }

    internal FontSessionStats GetSessionStats()
        => new(
            ActivePackId,
            _appliedPackId,
            IsActive,
            IsReloading,
            _registry.ActiveCount,
            _registry.SessionRootedPathCount,
            _registry.SessionTextureCrcCount,
            _registry.AllocatedPointerCount,
            _servedAnyFont);

    internal readonly record struct FontSessionStats(
        string ActivePackId,
        string AppliedPackId,
        bool HooksInstalled,
        bool IsReloading,
        int ActiveRoutes,
        int SessionRootedPaths,
        int SessionTextureCrcs,
        int AllocatedPointers,
        bool ServedAnyFont);

    internal static uint ComputePathHash(string path)
        => LuminaCrc32.Get(Encoding.UTF8.GetBytes(AsciiLower(path)), 0);

    /// <summary>
    /// The game's file key for a rooted path: the CRC32 of the folder in the high word and the
    /// CRC32 of the file name in the low word, both lower case. The game checks a texture's state
    /// by this key, so a replaced texture must be known by the key of the file it now points at.
    /// </summary>
    internal static ulong ComputeFileCrc64(string rootedPath)
    {
        var lower = AsciiLower(rootedPath);
        var slash = lower.LastIndexOf('/');
        if (slash < 0)
            return LuminaCrc32.Get(Encoding.UTF8.GetBytes(lower), 0);

        var folder = LuminaCrc32.Get(Encoding.UTF8.GetBytes(lower[..slash]), 0);
        var file = LuminaCrc32.Get(Encoding.UTF8.GetBytes(lower[(slash + 1)..]), 0);
        return ((ulong)folder << 32) | file;
    }

    /// <summary>
    /// Lower-cases ASCII letters only. A Windows path can hold other scripts, and the game's own
    /// case fold does not touch them.
    /// </summary>
    internal static string AsciiLower(string path)
        => string.Create(path.Length, path, static (result, source) =>
        {
            for (var i = 0; i < source.Length; ++i)
            {
                var value = source[i];
                result[i] = value is >= 'A' and <= 'Z' ? (char)(value + ('a' - 'A')) : value;
            }
        });

    /// <summary>Stops redirecting new resource requests while leaving session tables valid.</summary>
    private void ClearActiveRouting(string status)
    {
        _registry.ClearActiveRoutes();
        _appliedPackId = string.Empty;
        _activePackId = string.Empty;
        SetStatus(status);
    }

    private void DisposeHooks()
    {
        _getResourceSyncHook?.Disable();
        _getResourceSyncHook?.Dispose();
        _getResourceSyncHook = null;

        _getResourceAsyncHook?.Disable();
        _getResourceAsyncHook?.Dispose();
        _getResourceAsyncHook = null;

        _readSqPackHook?.Disable();
        _readSqPackHook?.Dispose();
        _readSqPackHook = null;

        _checkFileStateHook?.Disable();
        _checkFileStateHook?.Dispose();
        _checkFileStateHook = null;

        _textureOnLoadHook?.Disable();
        _textureOnLoadHook?.Dispose();
        _textureOnLoadHook = null;

        _readFile = null;
        _loadTexFileLocal = null;
        _updateTexCategory = null;
        _lodConfig = 0;
    }

    private void SetStatus(string status)
    {
        if (!string.Equals(Status, status, StringComparison.Ordinal))
            _log.Debug("Font: {Status}", status);

        Status = status;
    }

    private bool InstallHooks(out string error)
    {
        error = string.Empty;
        if (_installHooksOverride is not null)
        {
            if (_installHooksOverride())
                return true;

            error = "The game's file reader could not be hooked.";
            return false;
        }

        if (_readSqPackHook is not null)
            return true;

        var readSqPackAddress = FindSignature(ReadSqPackSignature, out error);
        if (readSqPackAddress == 0)
            return false;

        var readFileAddress = FindSignature(ReadFileSignature, out error);
        if (readFileAddress == 0)
            return false;

        var getSyncAddress = (nint)ResourceManager.MemberFunctionPointers.GetResourceSync;
        var getAsyncAddress = (nint)ResourceManager.MemberFunctionPointers.GetResourceAsync;
        if (getSyncAddress == 0 || getAsyncAddress == 0)
        {
            error = "The game's resource manager entry points were not found. The font pack is off.";
            return false;
        }

        try
        {
            _readFile = Marshal.GetDelegateForFunctionPointer<ReadFileDelegate>(readFileAddress);
            _getResourceSyncHook = _interop.HookFromAddress<GetResourceSyncDelegate>(getSyncAddress, OnGetResourceSync);
            _getResourceAsyncHook = _interop.HookFromAddress<GetResourceAsyncDelegate>(getAsyncAddress, OnGetResourceAsync);
            _readSqPackHook = _interop.HookFromAddress<ReadSqPackDelegate>(readSqPackAddress, OnReadSqPack);

            // A local .tex loads only through the game's own local texture loader, so the pack is
            // refused when that path cannot be installed. A partial font set draws wrong glyphs.
            if (!InstallTextureHooks(out error))
            {
                DisposeHooks();
                return false;
            }

            _getResourceSyncHook.Enable();
            _getResourceAsyncHook.Enable();
            _readSqPackHook.Enable();
            _checkFileStateHook!.Enable();
            _textureOnLoadHook!.Enable();
        }
        catch (Exception ex)
        {
            DisposeHooks();
            error = $"The game's file reader could not be hooked: {ex.Message}";
            return false;
        }

        _log.Debug(
            "Font: hooked GetResourceSync at {Sync:X}, GetResourceAsync at {Async:X}, ReadSqPack at {ReadSqPack:X}, ReadFile at {ReadFile:X}.",
            getSyncAddress, getAsyncAddress, readSqPackAddress, readFileAddress);
        return true;
    }

    /// <summary>
    /// Installs the texture path a local <c>.tex</c> needs. A game texture from the SqPack is
    /// looked up in the resource state file before it is read. A file from disk has no entry there,
    /// so the normal load fails. This reports our textures as absent from that file, which fails
    /// the normal load on purpose, and then loads the file with the game's own local texture
    /// loader. Penumbra does the same since Dawntrail.
    /// </summary>
    private bool InstallTextureHooks(out string error)
    {
        var checkFileStateAddress = FindTextureSignature("CheckFileState", CheckFileStateSignature, out error);
        if (checkFileStateAddress == 0)
            return false;

        var textureOnLoadAddress = FindTextureSignature("the texture loader", TextureOnLoadSignature, out error);
        if (textureOnLoadAddress == 0)
            return false;

        var loadTexFileLocalAddress = FindTextureSignature("the local texture loader", LoadTexFileLocalSignature, out error);
        if (loadTexFileLocalAddress == 0)
            return false;

        var updateCategoryAddress = FindTextureSignature("the texture category update", UpdateTexCategorySignature, out error);
        if (updateCategoryAddress == 0)
            return false;

        try
        {
            _lodConfig = _sigScanner.GetStaticAddressFromSig(LodConfigSignature);
        }
        catch (Exception ex)
        {
            error = $"This game version's level of detail setting was not found ({ex.Message}). The font pack is off.";
            return false;
        }

        if (_lodConfig == 0)
        {
            error = "This game version's level of detail setting was not found. The font pack is off.";
            return false;
        }

        _loadTexFileLocal = Marshal.GetDelegateForFunctionPointer<LoadTexFileLocalDelegate>(loadTexFileLocalAddress);
        _updateTexCategory = Marshal.GetDelegateForFunctionPointer<UpdateTexCategoryDelegate>(updateCategoryAddress);
        _checkFileStateHook = _interop.HookFromAddress<CheckFileStateDelegate>(checkFileStateAddress, OnCheckFileState);
        _textureOnLoadHook = _interop.HookFromAddress<TextureOnLoadDelegate>(textureOnLoadAddress, OnTextureOnLoad);

        _log.Debug(
            "Font: hooked CheckFileState at {CheckFileState:X} and the texture loader at {OnLoad:X} (LoadTexFileLocal {LoadLocal:X}).",
            checkFileStateAddress, textureOnLoadAddress, loadTexFileLocalAddress);
        return true;
    }

    private nint FindTextureSignature(string what, string signature, out string error)
    {
        try
        {
            error = string.Empty;
            var address = _sigScanner.ScanText(signature);
            if (address == 0)
                error = $"This game version's {what} was not found. The font pack is off.";

            return address;
        }
        catch (Exception ex)
        {
            error = $"This game version's {what} was not found ({ex.Message}). The font pack is off.";
            return 0;
        }
    }

    private nint FindSignature(string signature, out string error)
    {
        try
        {
            error = string.Empty;
            return _sigScanner.ScanText(signature);
        }
        catch (Exception ex)
        {
            error = $"This game version's font file reader was not found ({ex.Message}). The font pack is off.";
            return 0;
        }
    }

    private ResourceHandle* OnGetResourceSync(
        ResourceManager* resourceManager,
        ResourceCategory* category,
        uint* type,
        uint* hash,
        byte* path,
        GetResourceParameters* parameters,
        void* unkDebugPtr,
        uint unkDebugInt)
    {
        var hook = _getResourceSyncHook;
        if (hook is null)
            return null;

        if (TryRedirectResourcePath(ref path, parameters, out var redirectedHash, out var gamePath, out var localPath))
        {
            var handle = hook.Original(resourceManager, category, type, &redirectedHash, path, parameters, unkDebugPtr, unkDebugInt);
            if (_loggedRedirects.TryAdd("res:" + gamePath, 0))
            {
                _log.Debug(
                    "Font: GetResourceSync {GamePath} -> {LocalPath} (handle {Handle:X}, loadState {LoadState}, fileSize {FileSize}).",
                    gamePath,
                    localPath,
                    (nint)handle,
                    handle is not null ? (int)handle->LoadState : -1,
                    handle is not null ? handle->FileSize : 0u);
            }

            return handle;
        }

        return hook.Original(resourceManager, category, type, hash, path, parameters, unkDebugPtr, unkDebugInt);
    }

    private ResourceHandle* OnGetResourceAsync(
        ResourceManager* resourceManager,
        ResourceCategory* category,
        uint* type,
        uint* hash,
        byte* path,
        GetResourceParameters* parameters,
        [MarshalAs(UnmanagedType.U1)] bool hasHandleLock,
        void* unkDebugPtr,
        uint unkDebugInt)
    {
        var hook = _getResourceAsyncHook;
        if (hook is null)
            return null;

        if (TryRedirectResourcePath(ref path, parameters, out var redirectedHash, out var gamePath, out var localPath))
        {
            var handle = hook.Original(resourceManager, category, type, &redirectedHash, path, parameters, hasHandleLock, unkDebugPtr, unkDebugInt);
            if (_loggedRedirects.TryAdd("res:" + gamePath, 0))
            {
                _log.Debug(
                    "Font: GetResourceAsync {GamePath} -> {LocalPath} (handle {Handle:X}, loadState {LoadState}, fileSize {FileSize}, lock {Lock}).",
                    gamePath,
                    localPath,
                    (nint)handle,
                    handle is not null ? (int)handle->LoadState : -1,
                    handle is not null ? handle->FileSize : 0u,
                    hasHandleLock);
            }

            return handle;
        }

        return hook.Original(resourceManager, category, type, hash, path, parameters, hasHandleLock, unkDebugPtr, unkDebugInt);
    }

    private bool TryRedirectResourcePath(
        ref byte* path,
        GetResourceParameters* parameters,
        out uint redirectedHash,
        out string gamePath,
        out string localPath)
    {
        redirectedHash = 0;
        gamePath = string.Empty;
        localPath = string.Empty;
        try
        {
            // A partial read keys the resource by segment as well as path. A font is never read in
            // parts, so a partial font request keeps the game's file instead of a wrong key.
            var isPartialRead = parameters is not null && parameters->SegmentLength != 0;
            var originalPath = path;
            if (!_registry.TryRedirect(ref path, isPartialRead, out redirectedHash))
                return false;

            gamePath = Marshal.PtrToStringUTF8((nint)originalPath) ?? string.Empty;
            localPath = Marshal.PtrToStringUTF8((nint)path) ?? string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Font: could not redirect resource request; using the game's file.");
            return false;
        }
    }

    /// <summary>
    /// The game's file thread calls this for every resource. When <c>GetResourceSync</c> or
    /// <c>GetResourceAsync</c> rewrote a font request to its extracted local path, the descriptor
    /// arrives here with that rooted path so this hook switches it to <c>LoadUnpackedResource</c>
    /// and calls <c>ReadFile</c>.
    /// </summary>
    private byte OnReadSqPack(
        nint fileHandler,
        SeFileDescriptor* descriptor,
        int priority,
        [MarshalAs(UnmanagedType.U1)] bool isSync)
    {
        var hook = _readSqPackHook;
        if (hook is null)
            return 0;

        var readFile = _readFile;
        FontEntry? entry = null;
        if (descriptor is not null
            && descriptor->ResourceHandle is not null
            && readFile is not null)
        {
            try
            {
                if (!_registry.TryResolveLocalPath(descriptor->ResourceHandle, out entry))
                    entry = null;
            }
            catch (Exception ex)
            {
                _log.Warning(ex, "Font: could not read a game path; using the game's file.");
                entry = null;
            }
        }

        if (entry is null || readFile is null)
            return hook.Original(fileHandler, descriptor, priority, isSync);

        var localPath = entry.Value.WindowsPath;
        if (!FontPackFiles.FitsDescriptor(entry.Value.RootedPath) || !File.Exists(localPath))
            return hook.Original(fileHandler, descriptor, priority, isSync);

        // Keep the stack interface buffer in this frame so it stays valid until ReadFile returns.
        // Shift FileInterface by +1 byte so +0x21 lands on an even char boundary (Penumbra's layout).
        var bufferCharLength = InterfaceCharLength;
        var interfaceChars = stackalloc char[bufferCharLength];

        // The descriptor must not keep a pointer to this frame or the local path, so put the
        // caller's values back before returning, the same way the text writers do.
        Span<char> originalPath = stackalloc char[FilePathLength];
        CaptureDescriptor(descriptor, out var originalMode, out var originalInterface, originalPath);

        byte result = 0;
        Exception? failure = null;
        try
        {
            WriteUnpackedPath(descriptor, localPath, interfaceChars, bufferCharLength);
            result = readFile(fileHandler, descriptor, priority, isSync);
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        finally
        {
            RestoreDescriptor(descriptor, originalMode, originalInterface, originalPath);
        }

        if (failure is not null)
        {
            // Never throw through the file thread: a managed exception here crashes the game.
            _log.Warning(failure, "Font: could not read a font from disk; using the game's file.");
            return hook.Original(fileHandler, descriptor, priority, isSync);
        }

        _servedAnyFont = true;

        if (_loggedRedirects.TryAdd("read:" + localPath, 0))
        {
            _log.Debug(
                "Font: read {LocalPath} from disk (sync {IsSync}, result {Result}, fileSize {FileSize}).",
                localPath,
                isSync,
                result,
                descriptor->ResourceHandle->FileSize);
        }

        return result;
    }

    internal static string? ReadGamePath(ResourceHandle* handle)
    {
        if (handle is null)
            return null;

        var bytes = handle->FileName.AsSpan();
        if (bytes.IsEmpty)
            return null;

        var path = Encoding.UTF8.GetString(bytes).TrimEnd('\0');
        return path.Length == 0 ? null : path;
    }

    /// <summary>
    /// Points the descriptor at a file on disk instead of the SqPack. The game reads the wide
    /// path from <c>FilePath</c> and from <c>FileInterface + 0x21</c>, and writes the loaded size
    /// at <c>FileInterface + 8</c>. Shifting <c>FileInterface</c> by one byte puts that path on an
    /// aligned <c>char</c> boundary, and the size lands in the caller's buffer.
    /// </summary>
    /// <remarks>
    /// The interface buffer must be the caller's, not a pointer into the descriptor: the game's
    /// loose-file branch writes eight bytes at <c>FileInterface + 8</c>, and the descriptor at
    /// <c>FilePath - 0x21</c> puts that write on the resource handle at <c>+0x50</c>.
    /// </remarks>
    internal static void WriteUnpackedPath(
        SeFileDescriptor* descriptor,
        string localPath,
        char* interfaceChars,
        int interfaceCharLength)
    {
        descriptor->FileMode = FileMode.LoadUnpackedResource;

        // Never let a path that slipped through the length checks throw on the file thread.
        var path = localPath.AsSpan();
        var pathBuffer = new Span<char>(descriptor->FilePath, FilePathLength);
        pathBuffer.Clear();
        path[..Math.Min(path.Length, FilePathLength - 1)].CopyTo(pathBuffer);

        var interfaceSpan = new Span<char>(interfaceChars, interfaceCharLength);
        interfaceSpan.Clear();
        var interfacePath = interfaceSpan[FileInterfaceCharOffset..];
        path[..Math.Min(path.Length, interfacePath.Length - 1)].CopyTo(interfacePath);
        descriptor->FileInterface = (byte*)interfaceChars + 1;
    }

    /// <summary>Remembers the descriptor fields <see cref="WriteUnpackedPath"/> changes.</summary>
    internal static void CaptureDescriptor(
        SeFileDescriptor* descriptor,
        out FileMode fileMode,
        out void* fileInterface,
        Span<char> path)
    {
        fileMode = descriptor->FileMode;
        fileInterface = descriptor->FileInterface;
        new ReadOnlySpan<char>(descriptor->FilePath, FilePathLength).CopyTo(path);
    }

    /// <summary>Puts back what <see cref="CaptureDescriptor"/> saved.</summary>
    internal static void RestoreDescriptor(
        SeFileDescriptor* descriptor,
        FileMode fileMode,
        void* fileInterface,
        ReadOnlySpan<char> path)
    {
        descriptor->FileMode = fileMode;
        descriptor->FileInterface = fileInterface;
        path[..FilePathLength].CopyTo(new Span<char>(descriptor->FilePath, FilePathLength));
    }

    /// <summary>
    /// The game asks whether a texture's file has a state in its resource state file. A file on
    /// disk has none, so this answers "no" for our textures and remembers it on this thread. The
    /// normal load then fails on purpose, and <see cref="OnTextureOnLoad"/> loads the file locally.
    /// </summary>
    private nint OnCheckFileState(nint service, ulong crc64)
    {
        var hook = _checkFileStateHook;
        if (hook is null)
            return 0;

        try
        {
            if (_registry.ContainsTexture(crc64))
            {
                _textureFailedOnPurpose.Value = true;
                if (_loggedRedirects.TryAdd($"crc:{crc64:X16}", 0))
                    _log.Debug("Font: texture state asked for {Crc64:X16}; answering absent.", crc64);

                return 0;
            }

            return hook.Original(service, crc64);
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Font: could not check a texture state; using the game's answer.");
            return hook.Original(service, crc64);
        }
    }

    /// <summary>
    /// After a texture load that failed on purpose, loads the replaced file with the game's own
    /// local texture loader, so the handle ends up with a real texture instead of a failed state.
    /// </summary>
    private byte OnTextureOnLoad(TextureResourceHandle* handle, SeFileDescriptor* descriptor, byte unknown)
    {
        var hook = _textureOnLoadHook;
        var loadLocal = _loadTexFileLocal;
        var updateCategory = _updateTexCategory;
        if (hook is null || loadLocal is null || updateCategory is null)
            return 0;

        var result = hook.Original(handle, descriptor, unknown);
        if (!_textureFailedOnPurpose.Value)
            return result;

        _textureFailedOnPurpose.Value = false;

        // A flag left over from another texture must never send a game texture to the local loader.
        if (!_registry.TryResolveLocalPath((ResourceHandle*)handle, out var entry))
        {
            if (_loggedRedirects.TryAdd("texmiss:" + (nint)handle, 0))
            {
                _log.Debug(
                    "Font: texture load {Path} failed but it is not one of our files; the game keeps its result.",
                    ReadGamePath((ResourceHandle*)handle) ?? "(no path)");
            }

            return result;
        }

        var localPath = entry!.Value.WindowsPath;
        var lod = LevelOfDetail(handle);
        try
        {
            result = loadLocal(handle, lod, descriptor, unknown);
            updateCategory(handle);
            if (_loggedRedirects.TryAdd("tex:" + localPath, 0))
            {
                _log.Debug(
                    "Font: texture {LocalPath} loaded locally (result {Result}, lod {Lod}, mode {Mode}, loadState {LoadState}, texture {HasTexture}).",
                    localPath,
                    result,
                    lod,
                    (int)descriptor->FileMode,
                    (int)handle->LoadState,
                    handle->Texture is not null);
            }
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Font: the local texture load failed; the game keeps its result.");
        }

        return result;
    }

    private int LevelOfDetail(TextureResourceHandle* handle)
        => LodFor(handle->ChangeLod, _lodConfig == 0 ? (byte)0 : *(byte*)_lodConfig);

    /// <summary>
    /// The level of detail the game's own texture load would pick. Copied from Penumbra: the
    /// setting byte plus the game's own offset, and only a value of <c>0xFF</c> asks for level 2.
    /// </summary>
    internal static int LodFor(bool changeLod, byte lodConfig)
        => changeLod && (byte)(lodConfig + 0x0E) == byte.MaxValue ? 2 : 0;

    /// <summary>
    /// True when Penumbra resolves one of the font files to a file of its own. The result is
    /// asked once per apply, on the framework thread; the file thread only reads the outcome.
    /// </summary>
    private bool PenumbraSuppliesFonts()
    {
        if (_penumbraSuppliesFontsOverride is not null)
            return _penumbraSuppliesFontsOverride();

        foreach (var label in PenumbraResolveLabels)
        {
            try
            {
                var subscriber = _pluginInterface.GetIpcSubscriber<string, string>(label);
                if (!subscriber.HasFunction)
                    continue;

                foreach (var gamePath in FontPackFiles.Required)
                {
                    var resolved = subscriber.InvokeFunc(gamePath);
                    if (IsReplacedPath(gamePath, resolved))
                    {
                        _log.Debug(
                            "Font: Penumbra resolves {GamePath} to {Resolved}; leaving the font to Penumbra.",
                            gamePath, resolved);
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                _log.Debug(ex, "Font: the Penumbra {Label} check failed.", label);
            }
        }

        return false;
    }

    /// <summary>True when Penumbra answered with a different file than the game path asked for.</summary>
    internal static bool IsReplacedPath(string gamePath, string? resolved)
        => !string.IsNullOrWhiteSpace(resolved)
           && !string.Equals(resolved, gamePath, StringComparison.OrdinalIgnoreCase);

    private void PersistConfiguration()
    {
        try
        {
            _saveConfiguration?.Invoke();
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "Font: could not save updated Penumbra detection state.");
        }
    }

    /// <summary>Best effort: a leftover folder is not worth failing the setting over.</summary>
    private void TryDeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "Font: could not remove the old staging folder {Directory}.", directory);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _registry.ClearActiveRoutes();
        DisposeHooks();
        _registry.Dispose();

        foreach (var deferredId in _registry.DrainDeferredRemovals())
            _packs.Remove(deferredId);

        _appliedPackId = string.Empty;
        _activePackId = string.Empty;
        SetStatus("The built-in font replacement is off.");
        _textureFailedOnPurpose.Dispose();
    }

    /// <summary>
    /// One replaced font file. The game is given the rooted path with forward slashes, because
    /// that is the path it hashes and checks a texture's state by. The same file is read from disk
    /// through <see cref="WindowsPath"/>.
    /// </summary>
    internal readonly record struct FontEntry(
        string WindowsPath,
        string RootedPath,
        nint RootedPathUtf8,
        uint RootedPathHash,
        ulong TextureCrc64);

    internal sealed class FontRedirectMap : IDisposable
    {
        public static readonly FontRedirectMap Empty = new(
            new Dictionary<string, FontEntry>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, FontEntry>(StringComparer.OrdinalIgnoreCase),
            new HashSet<ulong>(),
            []);

        private readonly Dictionary<string, FontEntry> _entriesByGamePath;
        private readonly Dictionary<string, FontEntry> _entriesByRootedPath;
        private readonly HashSet<ulong> _textureCrc64s;
        private readonly List<nint> _allocatedPaths;
        private int _disposed;

        private FontRedirectMap(
            Dictionary<string, FontEntry> entriesByGamePath,
            Dictionary<string, FontEntry> entriesByRootedPath,
            HashSet<ulong> textureCrc64s,
            List<nint> allocatedPaths)
        {
            _entriesByGamePath = entriesByGamePath;
            _entriesByRootedPath = entriesByRootedPath;
            _textureCrc64s = textureCrc64s;
            _allocatedPaths = allocatedPaths;
        }

        public int Count => _entriesByGamePath.Count;

        public static FontRedirectMap Create(IReadOnlyDictionary<string, string> localPaths)
        {
            var entries = new Dictionary<string, FontEntry>(localPaths.Count, StringComparer.OrdinalIgnoreCase);
            var byRootedPath = new Dictionary<string, FontEntry>(localPaths.Count, StringComparer.OrdinalIgnoreCase);
            var textureCrc64s = new HashSet<ulong>();
            var allocated = new List<nint>(localPaths.Count);

            foreach (var (gamePath, windowsPath) in localPaths)
            {
                // Windows wants backslashes and the game's file key wants forward slashes.
                var rootedPath = windowsPath.Replace('\\', '/');
                if (!FontPackFiles.FitsDescriptor(rootedPath))
                    continue;

                var isTexture = gamePath.EndsWith(".tex", StringComparison.OrdinalIgnoreCase);
                if (!byRootedPath.TryGetValue(rootedPath, out var entry))
                {
                    var utf8 = Encoding.UTF8.GetBytes(rootedPath);
                    var pointer = Marshal.AllocHGlobal(utf8.Length + 1);
                    Marshal.Copy(utf8, 0, pointer, utf8.Length);
                    Marshal.WriteByte(pointer, utf8.Length, 0);
                    allocated.Add(pointer);

                    entry = new FontEntry(
                        windowsPath,
                        rootedPath,
                        pointer,
                        ComputePathHash(rootedPath),
                        isTexture ? ComputeFileCrc64(rootedPath) : 0);

                    byRootedPath[rootedPath] = entry;
                }

                entries[gamePath] = entry;
                if (isTexture && entry.TextureCrc64 != 0)
                    textureCrc64s.Add(entry.TextureCrc64);
            }

            return new FontRedirectMap(entries, byRootedPath, textureCrc64s, allocated);
        }

        public bool TryRedirect(ref byte* path, bool isPartialRead, out uint redirectedHash)
        {
            redirectedHash = 0;
            if (path is null || isPartialRead)
                return false;

            var span = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(path);
            if (span.IsEmpty)
                return false;

            var gamePath = Encoding.UTF8.GetString(span);
            if (!_entriesByGamePath.TryGetValue(gamePath, out var entry))
                return false;

            path = (byte*)entry.RootedPathUtf8;
            redirectedHash = entry.RootedPathHash;
            return true;
        }

        public bool TryResolveLocalPath(ResourceHandle* handle, out FontEntry? entry)
        {
            entry = null;
            var handlePath = ReadGamePath(handle);
            if (handlePath is null || !_entriesByRootedPath.TryGetValue(handlePath, out var found))
                return false;

            entry = found;
            return true;
        }

        public bool ContainsTexture(ulong crc64) => _textureCrc64s.Contains(crc64);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            foreach (var ptr in _allocatedPaths)
                Marshal.FreeHGlobal(ptr);

            _allocatedPaths.Clear();
        }
    }

    private delegate ResourceHandle* GetResourceSyncDelegate(
        ResourceManager* resourceManager,
        ResourceCategory* category,
        uint* type,
        uint* hash,
        byte* path,
        GetResourceParameters* parameters,
        void* unkDebugPtr,
        uint unkDebugInt);

    private delegate ResourceHandle* GetResourceAsyncDelegate(
        ResourceManager* resourceManager,
        ResourceCategory* category,
        uint* type,
        uint* hash,
        byte* path,
        GetResourceParameters* parameters,
        [MarshalAs(UnmanagedType.U1)] bool hasHandleLock,
        void* unkDebugPtr,
        uint unkDebugInt);

    private delegate byte ReadSqPackDelegate(
        nint fileHandler,
        SeFileDescriptor* descriptor,
        int priority,
        [MarshalAs(UnmanagedType.U1)] bool isSync);

    private delegate byte ReadFileDelegate(
        nint fileHandler,
        SeFileDescriptor* descriptor,
        int priority,
        [MarshalAs(UnmanagedType.U1)] bool isSync);

    private delegate nint CheckFileStateDelegate(nint service, ulong crc64);

    private delegate byte TextureOnLoadDelegate(
        TextureResourceHandle* handle,
        SeFileDescriptor* descriptor,
        byte unknown);

    private delegate byte LoadTexFileLocalDelegate(
        TextureResourceHandle* handle,
        int levelOfDetail,
        SeFileDescriptor* descriptor,
        byte unknown);

    private delegate void UpdateTexCategoryDelegate(TextureResourceHandle* handle);

    /// <summary>
    /// The parameters a resource request may carry. A read of one segment of a file keys the
    /// resource by that segment as well as its path, so such a request is not redirected.
    /// </summary>
    [StructLayout(LayoutKind.Explicit)]
    internal struct GetResourceParameters
    {
        [FieldOffset(0x14)] public uint SegmentLength;
    }

    /// <summary>
    /// The file descriptor the game's file thread reads. Only the fields this service touches are
    /// named; the offsets match ClientStructs' <c>FileDescriptor</c>.
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x278)]
    internal struct SeFileDescriptor
    {
        [FieldOffset(0x00)] public FileMode FileMode;

        /// <summary>A pointer to the file interface the game reads the wide path from.</summary>
        [FieldOffset(FileInterfaceOffset)] public void* FileInterface;

        [FieldOffset(ResourceHandleOffset)] public ResourceHandle* ResourceHandle;

        [FieldOffset(FilePathOffset)] public fixed char FilePath[FilePathLength];
    }
}
