using Action = System.Action;
using System.Collections.Concurrent;

using Dalamud.Hooking;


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
public sealed unsafe partial class FontReplacementService : IDisposable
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
    [ThreadStatic]
    private static bool _textureFailedOnPurpose;

    private bool _requested;
    private string _activePackId = string.Empty;
    private string _appliedPackId = string.Empty;
    private int _reloading;
    private int _deferredRemovalVersion;
    private string _cachedExistencePackId = string.Empty;
    private int _cachedExistenceVersion = -1;
    private bool _cachedExistenceResult;
    private int _inFlightHookCalls;
    private int _disposed;

    private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    // The load-time Penumbra check runs before Penumbra registers its IPC. Until that window
    // closes, a second font replacement can turn up and mix its files with ours, which renders
    // some text as the missing-glyph mark.
    private readonly Func<DateTime> _utcNow;
    private bool _watchingPenumbra;
    private DateTime _penumbraWatchUntil;
    private DateTime _nextPenumbraProbeUtc;
    private bool _penumbraNotInstalled;
    private bool _servedAnyFont;
    private string _status = "The built-in font replacement is off.";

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
        _utcNow = static () => DateTime.UtcNow;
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
        Action? performFontReload = null,
        Func<DateTime>? utcNow = null)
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
        _utcNow = utcNow ?? (static () => DateTime.UtcNow);
        _packs = new FontPackStore(pluginConfigDirectory);
        _legacyStagingDirectory = Path.Combine(pluginConfigDirectory, FontDirectoryName);
    }

    internal void MarkPackAppliedForTests(string packId, IReadOnlyDictionary<string, string> localPaths)
    {
        _registry.Activate(packId, localPaths);
        Volatile.Write(ref _activePackId, packId);
        Volatile.Write(ref _appliedPackId, packId);
        _cachedExistenceVersion = -1;
    }

    internal void MarkFontServedForTests()
        => Volatile.Write(ref _servedAnyFont, true);

    internal void StartWatchingPenumbraForTests(bool requested = true)
    {
        _requested = requested;
        _penumbraNotInstalled = false;
        ArmPenumbraWatch(force: true);
    }

    /// <summary>What the settings show. Kept short so it fits beside the pack list.</summary>
    public string Status => Volatile.Read(ref _status);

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
                Volatile.Read(ref _appliedPackId),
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
               && string.Equals(Volatile.Read(ref _appliedPackId), normalized, StringComparison.Ordinal)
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
            ArmPenumbraWatch();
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

    private void ArmPenumbraWatch(bool force = false)
    {
        if (!force && _penumbraNotInstalled)
            return;

        _watchingPenumbra = true;
        _penumbraWatchUntil = _utcNow().AddSeconds(45);
        _nextPenumbraProbeUtc = DateTime.MinValue;
    }

    /// <summary>
    /// Called every frame while the plugin is loaded. Penumbra registers after this plugin, so the
    /// check in <see cref="ApplyCurrent"/> can miss and leave two font replacements on the same
    /// files. A missed request mixes two atlases and glyph tables, and some text then draws as the
    /// missing-glyph mark. Probes are throttled to 500 ms and stop re-arming if Penumbra is absent.
    /// </summary>
    public void WatchPenumbra()
    {
        if (IsDisposed || !_watchingPenumbra)
            return;

        var now = _utcNow();
        if (now < _nextPenumbraProbeUtc)
            return;

        _nextPenumbraProbeUtc = now.AddMilliseconds(500);

        if (!PenumbraRegistered())
        {
            if (now < _penumbraWatchUntil)
                return;

            _watchingPenumbra = false;
            _penumbraNotInstalled = true;
        }
        else
        {
            _watchingPenumbra = false;
            _penumbraNotInstalled = false;
        }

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
        if (!Volatile.Read(ref _servedAnyFont))
            ClearActiveRouting("Penumbra already replaces the game font. The built-in font is off.");
        else
            SetStatus("Penumbra also replaces the game font. Restart the game to avoid mixed font glyphs.");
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
        if (IsDisposed)
            return;

        _requested = enabled;
        _cachedExistenceVersion = -1;
        var applied = Volatile.Read(ref _appliedPackId);
        if (!enabled)
        {
            SetStatus(applied.Length > 0
                ? "Plugin disabled. Click Apply & reload font to restore the original font."
                : "The built-in font replacement is off.");
            return;
        }

        var id = ActivePackId;
        if (id.Length == 0)
        {
            SetStatus(applied.Length > 0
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

        if (string.Equals(id, applied, StringComparison.Ordinal))
        {
            SetStatus($"Active: {name}.");
            return;
        }

        SetStatus($"Ready: {name}. Click Apply & reload font to apply it.");
        _log.Info("Font pack selection changed: {Status}", Status);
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
        if (IsDisposed)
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
        Volatile.Write(ref _activePackId, id);
        Volatile.Write(ref _appliedPackId, id);
        ArmPenumbraWatch();
        SetStatus($"Active: {count} files from {name}.");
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

    internal FontSessionStats GetSessionStats()
        => new(
            ActivePackId,
            Volatile.Read(ref _appliedPackId),
            IsActive,
            IsReloading,
            _registry.ActiveCount,
            _registry.SessionRootedPathCount,
            _registry.SessionTextureCrcCount,
            _registry.AllocatedPointerCount,
            Volatile.Read(ref _servedAnyFont));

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

    /// <summary>Stops redirecting new resource requests while leaving session tables valid.</summary>
    private void ClearActiveRouting(string status)
    {
        _registry.ClearActiveRoutes();
        Volatile.Write(ref _appliedPackId, string.Empty);
        Volatile.Write(ref _activePackId, string.Empty);
        SetStatus(status);
    }

    private void SetStatus(string status)
    {
        if (!string.Equals(Volatile.Read(ref _status), status, StringComparison.Ordinal))
            _log.Debug("Font: {Status}", status);

        Volatile.Write(ref _status, status);
    }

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

    internal static bool WaitForZero(ref int counter, TimeSpan timeout)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        while (Volatile.Read(ref counter) > 0)
        {
            if (System.Diagnostics.Stopwatch.GetElapsedTime(start) >= timeout)
                return false;

            Thread.Sleep(1);
        }

        return true;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _registry.ClearActiveRoutes();
        DisableHooks();

        var drained = WaitForZero(ref _inFlightHookCalls, TimeSpan.FromMilliseconds(350));
        if (!drained)
        {
            _log.Warning(
                "Font: timed out waiting for {Count} in-flight file/texture hook call(s) during dispose; keeping unmanaged path buffers allocated.",
                Volatile.Read(ref _inFlightHookCalls));
        }

        DisposeHooks();
        _registry.Dispose(freeUnmanagedMemory: drained);

        foreach (var deferredId in _registry.DrainDeferredRemovals())
            _packs.Remove(deferredId);

        Volatile.Write(ref _appliedPackId, string.Empty);
        Volatile.Write(ref _activePackId, string.Empty);
        SetStatus("The built-in font replacement is off.");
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

}
