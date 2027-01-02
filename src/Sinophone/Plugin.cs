using System.Diagnostics;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using Sinophone.Diagnostics;
using Sinophone.Display;
using Sinophone.NativeUi;

namespace Sinophone;

/// <summary>
/// Displays official Chinese (Traditional / Simplified) translations for FFXIV
/// dialogue in an overlay above the game's Talk dialog.
/// </summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/sinophone";

    [PluginService] public static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] public static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] public static IAddonLifecycle AddonLifecycle { get; private set; } = null!;
    [PluginService] public static IDataManager DataManager { get; private set; } = null!;
    [PluginService] public static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] public static ITargetManager TargetManager { get; private set; } = null!;
    [PluginService] public static IGameGui GameGui { get; private set; } = null!;
    [PluginService] public static INamePlateGui NamePlateGui { get; private set; } = null!;
    [PluginService] public static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] public static IClientState ClientState { get; private set; } = null!;
    [PluginService] public static ISeStringEvaluator SeStringEvaluator { get; private set; } = null!;

    [PluginService] public static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] public static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] public static ITextureReadbackProvider TextureReadback { get; private set; } = null!;
    [PluginService] public static IGameInteropProvider GameInteropProvider { get; private set; } = null!;
    [PluginService] public static ISigScanner SigScanner { get; private set; } = null!;
    [PluginService] public static IFramework Framework { get; private set; } = null!;
    [PluginService] public static IPluginLog Log { get; private set; } = null!;

    private readonly Configuration _configuration;
    private readonly InterfaceText _interfaceText;
    private readonly PluginLog _log;
    private readonly WindowSystem _windowSystem = new("Sinophone");
    private readonly FontManager _fontManager;
    private readonly OverlayWindow _overlay;
    private readonly NativeTextWriter _nativeTextWriter;
    private readonly NamePlateNameWriter _namePlateNameWriter;
    private readonly ItemNameWindow _itemNameWindow;
    private readonly FirstRunWindow _firstRunWindow;
    private readonly ConfigWindow _configWindow;
    private readonly QuickToggleOverlay _quickToggleOverlay;
    private readonly EventYieldReader _eventYieldReader;
    private readonly InstanceContentTextClipTracker _instanceContentTextClipTracker;
    private readonly TalkHandler _talkHandler;
    private readonly SelectionDialogHandler _selectionDialogHandler;
    private readonly ChatBubbleHandler _chatBubbleHandler;
    private readonly BattleTalkHandler _battleTalkHandler;
    private readonly ChatLogRestorer _chatLogRestorer;
    private readonly ItemNameHandler _itemNameHandler;
    private readonly ActionStatusHandler _actionStatusHandler;
    private readonly PlaceNameHandler _placeNameHandler;
    private readonly QuestHandler _questHandler;
    private readonly DutyHandler _dutyHandler;
    private readonly TargetHudHandler _targetHudHandler;
    private readonly ShopHandler _shopHandler;
    private readonly CollectibleHandler _collectibleHandler;
    private readonly CodexHandler _codexHandler;
    private readonly MenuChromeHandler _menuChromeHandler;
    private readonly ChatLogPanelHandler _chatLogPanelHandler;
    private readonly FontReplacementService _fontReplacement;
    private readonly FontPackOperationCoordinator _fontPackOps;
    private readonly NativeRawDataStore _nativeRawStore;
    private readonly NativePageService _nativePageService;
    private readonly NativeFontCheckPreview _nativeFontPreview;
    private readonly FailureRecorder? _failures;
#if SINOPHONE_TESTING
    private readonly NativeTextProbe _nativeProbe;
    private readonly TalkContextProbe _talkContextProbe;
    private readonly NativePageProbe _nativePageProbe;
    private readonly IdentityProbe _identityProbe;

    /// <summary>The testing tab's run host. Null when the build is not a dev plugin.</summary>
    private readonly HarnessHost? _harnessHost;
#endif

    private static readonly TimeSpan SurfaceLookupRetryDelay = TimeSpan.FromSeconds(10);

    private readonly CancellationTokenSource _disposeCts = new();
    private TranslationStore? _store;
    private NativeSurfaceLookup? _surfaceLookup;
    private Task<SurfaceLookupBuild>? _pendingSurfaceLookup;
    private Task? _surfacePreWarmTask;
    private SurfaceLookupExtraction? _surfaceExtraction;
    private SurfaceLookupTarget? _surfaceInFlightTarget;
    private CancellationTokenSource? _surfaceLookupCts;
    private long _surfaceLookupGeneration;
    private DateTime _nextSurfaceLookupRetryUtc;
    private bool _surfaceLookupBuilt;
    private bool _needsSurfaceLookup;
    private SurfaceLookupSections _requiredSurfaceSections;
    private SurfaceLookupSections _surfaceLookupSections;
    private string _surfaceLookupRawVersion = string.Empty;
    private string _surfaceLookupFallbackRawVersion = string.Empty;
    private ChineseVariant _surfaceLookupVariant;
    private bool _surfaceLookupUseFallback;
    private ChineseConversion _surfaceLookupConversion;

    private readonly record struct SurfaceLookupTarget(
        string RawVersion,
        string FallbackRawVersion,
        ChineseVariant Variant,
        bool UseFallback,
        ChineseConversion Conversion,
        SurfaceLookupSections Sections);

    private readonly record struct SurfaceLookupBuild(
        long Generation,
        SurfaceLookupTarget Target,
        NativeSurfaceLookup Lookup);

    /// <summary>
    /// A load started on a worker task. It reads the index cache or parses the
    /// artifacts; the game thread finishes the load. Only one may be in flight so a
    /// settings change never races an older load into the swap.
    /// </summary>
    private Task<StoreLoadResult>? _pendingParse;
    private CancellationTokenSource? _storeLoadCts;
    private long _storeLoadGeneration;
    private long _pendingParseGeneration;
    private long _pendingBuildGeneration;

    /// <summary>Where the finished index is cached, and the key it was built for.</summary>
    private string _loadCachePath = string.Empty;
    private string _loadCacheKey = string.Empty;

    /// <summary>
    /// A parsed artifact waiting for its sheet reads. The reads are spread over
    /// several frames so a large artifact never stalls the game.
    /// </summary>
    private ParsedArtifacts? _parsedForLoad;
    private IReadOnlyList<ISheetDescriptor>? _loadDescriptors;
    private SheetExtraction? _loadExtraction;

    /// <summary>The index build, which runs on a worker task once the sheet reads finish.</summary>
    private Task<TranslationStore?>? _pendingBuild;

    private bool _disposed;

    /// <summary>The settings as they were when work was last applied.</summary>
    private SettingsSnapshot _settings;

    private bool _announceUpdate;
    private bool _updateWasBusy;
    private volatile bool _nativeWasServing;
    private string _devLogPath = string.Empty;
    private readonly string _gameDataVersion;
    private bool _dataSourceCacheValid;
    private (ChineseVariant Variant, bool DownloadBoth, InterfaceLanguage Language, string PrimaryVersion, string FallbackVersion, bool IsBusy, string RawStatus) _dataSourceCacheKey;
    private string _cachedDataSourceText = string.Empty;
    private bool _aboutCacheValid;
    private InterfaceLanguage _aboutCacheLanguage;
    private string _cachedAboutText = string.Empty;
    private bool _statusCacheValid;
    private (TranslationStore? Store, InterfaceLanguage Language, string? FontPath, bool UsingSystemFont) _statusCacheKey;
    private string _cachedStatusText = string.Empty;

    private static void ObserveDroppedTask(Task? task)
    {
        if (task is null)
            return;

        _ = task.ContinueWith(
            static t => _ = t.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    public Plugin()
    {
        var loadedConfiguration = PluginInterface.GetPluginConfig() as Configuration;
        var isNewConfig = loadedConfiguration is null;
        _configuration = loadedConfiguration ?? new Configuration();
        _interfaceText = new InterfaceText(_configuration, () => PluginInterface.UiLanguage);
        _configuration.CustomFontPath ??= string.Empty;
        _configuration.BuiltInFontPackPath ??= string.Empty;
        _configuration.ActiveFontPack ??= string.Empty;
        _configuration.NormalizeSurfaceSettings();

        if (PluginInterface.IsDev)
        {
            var logPath = SinophoneLogFile.Start(
                Path.Combine(PluginInterface.GetPluginConfigDirectory(), "logs"),
                $"Sinophone dev session; variant={_configuration.Variant}; config={PluginInterface.GetPluginConfigDirectory()}");
            _devLogPath = logPath;
        }

        _log = new PluginLog(Log, _configuration, LogCategory.Plugin);

        var savedVersion = _configuration.Version;
        if (!isNewConfig && ConfigurationMigration.Migrate(_configuration))
        {
            PluginInterface.SavePluginConfig(_configuration);
            _log.Debug(
                "Migrated configuration from version {OldVersion} to version {NewVersion}.",
                savedVersion,
                _configuration.Version);
        }

        if (PluginInterface.IsDev && (isNewConfig || savedVersion < 3))
        {
            // A dev load turns every component on once. Release configs keep the off defaults,
            // and a component turned off afterwards stays off because this runs once. It runs
            // after any v1-v4 migration so the surface preferences it sets are not recomputed.
            _configuration.EnableEveryComponent();
            PluginInterface.SavePluginConfig(_configuration);
            _log.Debug("Dev build: every component is on.");
        }

        QuickToggleRuntime.Reset();
        _gameDataVersion = ReadGameDataVersion();

        _nativeRawStore = new NativeRawDataStore(
            _configuration,
            PluginInterface.GetPluginConfigDirectory(),
            Log);
        _nativeRawStore.OpenInstalledSync(_gameDataVersion);
        _nativePageService = new NativePageService(
            _configuration,
            PluginInterface,
            DataManager,
            GameInteropProvider,
            SigScanner,
            Framework,
            _nativeRawStore,
            Log);

        // First: the game reads Excel pages during boot, before a later constructor step or the
        // first tick. The font pack extraction below can take long enough to miss those reads.
        _nativePageService.InstallEarly();
        _nativePageService.LockSession();
        NativeUiRuntime.BeginSession(_configuration);

        _failures = CreateFailureRecorder();
        _fontReplacement = new FontReplacementService(
            _configuration,
            PluginInterface,
            GameInteropProvider,
            SigScanner,
            ClientState,
            Framework,
            Log,
            OnFontReloaded);
        _fontPackOps = new FontPackOperationCoordinator(_fontReplacement, _configuration, ApplySettings);

        // Install the built-in font redirect right after native pages so title/lobby font reads
        // during boot are caught before handlers and windows finish constructing.
        if (_fontReplacement.MigrateLegacySelection())
            SaveConfiguration();

        // Every value compared by ApplySettings must start at the saved value (including legacy
        // font selection migration). A field left at its default reads as "changed" on the first
        // settings click and reloads all data, which takes about 15 seconds.
        _settings = SettingsSnapshot.Capture(_configuration);
        _requiredSurfaceSections = SurfaceLookupSectionMap.RequiredFor(_configuration);
        _needsSurfaceLookup = _requiredSurfaceSections != SurfaceLookupSections.None;

        _fontReplacement.ApplyAtStartup(_configuration.Enabled);

        _fontManager = new FontManager(PluginInterface.UiBuilder, _configuration, _interfaceText, _log);
        _nativeFontPreview = new NativeFontCheckPreview(
            ClientState,
            GameGui,
            new PluginLog(Log, _configuration, LogCategory.NativeText));
        _firstRunWindow = new FirstRunWindow(
            _configuration,
            _interfaceText,
            _fontManager,
            _fontReplacement,
            _fontPackOps,
            _nativeRawStore,
            _nativeFontPreview,
            _log,
            ApplySettings,
            ApplyFirstRunProfile);
        _overlay = new OverlayWindow(_configuration, _fontManager);
        _nativeTextWriter = new NativeTextWriter(GameGui, DataManager, _configuration, Log);
        _chatLogRestorer = new ChatLogRestorer(ChatGui, _configuration, Log);
        _namePlateNameWriter = new NamePlateNameWriter(
            NamePlateGui,
            _configuration,
            () => Volatile.Read(ref _store),
            Log,
            _failures,
            () => Volatile.Read(ref _surfaceLookup));
        _itemNameWindow = new ItemNameWindow(_configuration, _fontManager);
#if SINOPHONE_TESTING
        _nativeProbe = new NativeTextProbe(AddonLifecycle, GameGui, _configuration, Log);
        _talkContextProbe = new TalkContextProbe(AddonLifecycle, TargetManager, GameInteropProvider, _configuration, Log);
        _identityProbe = new IdentityProbe(
            AddonLifecycle, DataManager, GameGui, TargetManager, _configuration, Log);
        _nativePageProbe = new NativePageProbe(
            DataManager,
            PluginInterface,
            GameInteropProvider,
            SigScanner,
            _configuration,
            Log);

        // A dev-batch build compiles the testing tab in, so gate it on the dev flag too:
        // a Debug build copied into a normal plugin folder should not show it.
        _harnessHost = PluginInterface.IsDev
            ? new HarnessHost(
                _configuration,
                () => Volatile.Read(ref _store),
                GameGui,
                AddonLifecycle,
                TextureProvider,
                TextureReadback,
                chinese => _chatLogRestorer.TryGetEnglish(chinese, out var english) ? english : null,
                () => Path.Combine(PluginInterface.GetPluginConfigDirectory(), "harness"),
                Log,
                () => _nativeRawStore.Version)
            : null;

        _configWindow = new ConfigWindow(
            _configuration,
            _interfaceText,
            _fontManager,
            ApplySettings,
            ApplyGamePages,
            BuildStatusText,
            BuildDataSourceText,
            BuildAboutText,
            _fontReplacement,
            _fontPackOps,
            _nativePageService,
            _nativeFontPreview,
            _firstRunWindow.Open,
            ResumeAllQuickToggles,
            _nativeProbe,
            _talkContextProbe,
            _identityProbe,
            _nativePageProbe,
            _harnessHost,
            ObjectTable);
#else
        _configWindow = new ConfigWindow(
            _configuration,
            _interfaceText,
            _fontManager,
            ApplySettings,
            ApplyGamePages,
            BuildStatusText,
            BuildDataSourceText,
            BuildAboutText,
            _fontReplacement,
            _fontPackOps,
            _nativePageService,
            _nativeFontPreview,
            _firstRunWindow.Open,
            ResumeAllQuickToggles);
#endif

        _quickToggleOverlay = new QuickToggleOverlay(
            _configuration,
            _interfaceText,
            _fontManager,
            GameGui,
            PluginInterface.UiBuilder,
            OnQuickToggleMaskChanged,
            Log);

        _windowSystem.AddWindow(_overlay);
        _windowSystem.AddWindow(_itemNameWindow);
        _windowSystem.AddWindow(_firstRunWindow);
        _windowSystem.AddWindow(_configWindow);
        _quickToggleOverlay.RegisterWindows(_windowSystem);

        if (!_configuration.FirstRunCompleted)
            _firstRunWindow.Open();

        if (_devLogPath.Length > 0)
            _log.Info("Dev log file: {Path}", _devLogPath);

        _eventYieldReader = new EventYieldReader(GameInteropProvider, _configuration, Log);
        _instanceContentTextClipTracker = new InstanceContentTextClipTracker(GameInteropProvider, _configuration, Log);
        _talkHandler = new TalkHandler(
            AddonLifecycle,
            Log,
            GameInteropProvider,
            GameGui,
            TargetManager,
            DataManager,
            _configuration,
            () => Volatile.Read(ref _store),
            _overlay,
            _nativeTextWriter,
            _chatLogRestorer,
            _failures,
            _eventYieldReader,
            _instanceContentTextClipTracker);
        _selectionDialogHandler = new SelectionDialogHandler(
            AddonLifecycle,
            GameGui,
            TargetManager,
            DataManager,
            Log,
            _configuration,
            () => Volatile.Read(ref _store),
            SeStringEvaluator,
            _failures);
        _chatBubbleHandler = new ChatBubbleHandler(
            AddonLifecycle,
            GameGui,
            GameInteropProvider,
            Log,
            _configuration,
            () => Volatile.Read(ref _store),
            _nativeTextWriter,
            _chatLogRestorer,
            _failures);
        _battleTalkHandler = new BattleTalkHandler(
            AddonLifecycle,
            GameInteropProvider,
            Log,
            _configuration,
            () => Volatile.Read(ref _store),
            _chatLogRestorer,
            _failures,
            _instanceContentTextClipTracker);
        _itemNameHandler = new ItemNameHandler(
            GameGui,
            DataManager,
            AddonLifecycle,
            _configuration,
            () => Volatile.Read(ref _store),
            () => Volatile.Read(ref _surfaceLookup),
            _itemNameWindow,
            Log,
            _failures);
        _actionStatusHandler = new ActionStatusHandler(
            GameGui,
            DataManager,
            AddonLifecycle,
            _configuration,
            () => Volatile.Read(ref _surfaceLookup),
            Log);
        _placeNameHandler = new PlaceNameHandler(
            GameGui,
            AddonLifecycle,
            _configuration,
            () => Volatile.Read(ref _surfaceLookup),
            Log);
        _questHandler = new QuestHandler(
            GameGui,
            AddonLifecycle,
            _configuration,
            () => Volatile.Read(ref _store),
            () => Volatile.Read(ref _surfaceLookup),
            CurrentPlayerName,
            Log);
        _dutyHandler = new DutyHandler(
            GameGui,
            AddonLifecycle,
            _configuration,
            () => Volatile.Read(ref _surfaceLookup),
            Log);
        _targetHudHandler = new TargetHudHandler(
            GameGui,
            AddonLifecycle,
            TargetManager,
            ObjectTable,
            _configuration,
            () => Volatile.Read(ref _store),
            Log,
            _failures,
            () => Volatile.Read(ref _surfaceLookup));
        _shopHandler = new ShopHandler(
            GameGui,
            AddonLifecycle,
            _configuration,
            () => Volatile.Read(ref _store),
            () => Volatile.Read(ref _surfaceLookup),
            Log);
        _collectibleHandler = new CollectibleHandler(
            GameGui,
            AddonLifecycle,
            _configuration,
            () => Volatile.Read(ref _surfaceLookup),
            PlayerState,
            Log);
        _codexHandler = new CodexHandler(
            GameGui,
            AddonLifecycle,
            _configuration,
            () => Volatile.Read(ref _surfaceLookup),
            Log);
        _menuChromeHandler = new MenuChromeHandler(
            GameGui,
            AddonLifecycle,
            _configuration,
            () => Volatile.Read(ref _surfaceLookup),
            CurrentMenuExclusions,
            PlayerState,
            ObjectTable,
            Log);
        _chatLogPanelHandler = new ChatLogPanelHandler(
            GameGui,
            AddonLifecycle,
            ChatGui,
            _chatLogRestorer,
            _configuration,
            () => Volatile.Read(ref _surfaceLookup),
            Log);

        // Parsing the artifacts is the slow half and touches no game state, so it
        // runs on a worker task. OnTick finishes the load on the game thread.
        StartStoreLoad();

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open the settings window. Use /sinophone setup or /sinophone status.",
        });

        PluginInterface.UiBuilder.Draw += _quickToggleOverlay.PrepareFrame;
        PluginInterface.UiBuilder.Draw += _windowSystem.Draw;
        PluginInterface.UiBuilder.Draw += OnTick;
        PluginInterface.UiBuilder.OpenConfigUi += OpenConfigUi;
        PluginInterface.UiBuilder.OpenMainUi += OpenConfigUi;

        if (_configuration.CheckForDataUpdates)
        {
            var targetVersion = _gameDataVersion;
            if (_nativeRawStore.IsMissingRequiredFile())
            {
                _log.Info("No ixion translation data is installed; downloading it.");
                _announceUpdate = true;
                _updateWasBusy = true;
                _nativeRawStore.EnsureAutomaticUpdate(targetVersion);
                ChatGui.Print("[Sinophone] Downloading ixion translation data. Translation starts when it finishes.");
            }
            else
            {
                _nativeRawStore.EnsureAutomaticUpdate(targetVersion);
            }
        }

        if (!ChineseConverter.IsAvailable(_configuration.Conversion))
            _log.Warning("The conversion table for {Conversion} is missing; text will not be converted.",
                _configuration.Conversion);

        // Translation data loads in the background, so the entry counts are logged
        // by TranslationStore when the store is built.
        _log.Info("Loaded. Variant: {Variant}, conversion: {Conversion}. Loading translation data...",
            _configuration.Variant, _configuration.Conversion);
    }

    public string Name => "Sinophone";

    private void OnCommand(string command, string arguments)
    {
        switch (ParseCommand(arguments))
        {
            case CommandAction.Toggle:
                _configWindow.Toggle();
                break;

            case CommandAction.Update:
                _announceUpdate = true;
                _updateWasBusy = true;
                _nativeRawStore.StartDownload(_gameDataVersion);
                ChatGui.Print("[Sinophone] Checking for ixion translation data updates...");
                break;

            case CommandAction.Status:
                ChatGui.Print($"[Sinophone] {BuildStatusText().Replace('\n', ' ')} {BuildDataSourceText()}");
                break;

            case CommandAction.Setup:
                _firstRunWindow.Open();
                break;

            case CommandAction.Pause:
                PauseAllQuickToggles();
                break;

            case CommandAction.Resume:
                ResumeAllQuickToggles();
                break;

            case CommandAction.QuickToggle:
                if (QuickToggleRuntime.State.AnyPaused)
                    ResumeAllQuickToggles();
                else
                    PauseAllQuickToggles();
                break;

#if SINOPHONE_TESTING
            case CommandAction.NativeTest:
                _nativeProbe.Write();
                ChatGui.Print($"[Sinophone] Native test: {_nativeProbe.LastResult}");
                break;

            case CommandAction.NativeRestore:
                _nativeProbe.Restore();
                ChatGui.Print($"[Sinophone] Native test: {_nativeProbe.LastResult}");
                break;
#endif

            default:
                ChatGui.Print(UsageText);
                break;
        }
    }

    /// <summary>
    /// Shown when the command gets an argument it does not know. The native test
    /// subcommands are only advertised in debug builds, where they exist.
    /// </summary>
    internal const string UsageText =
#if SINOPHONE_TESTING
        "[Sinophone] Usage: /sinophone [update|status|setup|pause|resume|qt|native|native restore]";
#else
        "[Sinophone] Usage: /sinophone [update|status|setup|pause|resume|qt]";
#endif

    internal enum CommandAction
    {
        Toggle,
        Update,
        Status,
        Setup,
        Pause,
        Resume,
        QuickToggle,
#if SINOPHONE_TESTING
        NativeTest,
        NativeRestore,
#endif
        Unknown,
    }

    internal static CommandAction ParseCommand(string? arguments)
    {
        var command = (arguments ?? string.Empty).Trim().ToLowerInvariant();

        return command switch
        {
            "" or "toggle" => CommandAction.Toggle,
            "update" => CommandAction.Update,
            "status" => CommandAction.Status,
            "setup" => CommandAction.Setup,
            "pause" => CommandAction.Pause,
            "resume" => CommandAction.Resume,
            "qt" => CommandAction.QuickToggle,
#if SINOPHONE_TESTING
            "native" => CommandAction.NativeTest,
            "native restore" => CommandAction.NativeRestore,
#endif
            _ => CommandAction.Unknown,
        };
    }

    /// <summary>
    /// Prints the result of an update started from chat. The updater runs on a
    /// worker task, so the message is printed here on the game thread.
    /// </summary>
    private void AnnounceUpdateResult()
    {
        if (_nativeRawStore.IsBusy)
        {
            _updateWasBusy = true;
            return;
        }

        if (!_updateWasBusy)
            return;

        _updateWasBusy = false;

        if (!_announceUpdate)
            return;

        _announceUpdate = false;
        ChatGui.Print($"[Sinophone] {_nativeRawStore.Status}");
    }

    private void OpenConfigUi()
        => _configWindow.IsOpen = true;

    private string BuildAboutText()
    {
        var language = _interfaceText.Language;
        if (_aboutCacheValid && _aboutCacheLanguage == language)
            return _cachedAboutText;

        var manifest = PluginInterface.Manifest;
        var assemblyVersion = manifest.AssemblyVersion;
        var version = assemblyVersion.ToString(assemblyVersion.Build >= 0 ? 3 : 2);
        var author = string.IsNullOrWhiteSpace(manifest.Author) ? "raydenhui" : manifest.Author;

        _cachedAboutText = string.Format(_interfaceText.Strings.AboutText, version, author);
        _aboutCacheLanguage = language;
        _aboutCacheValid = true;
        return _cachedAboutText;
    }

    private string BuildStatusText()
    {
        var store = Volatile.Read(ref _store);
        var language = _interfaceText.Language;
        var font = _fontManager.ActiveFontPath;
        var usingSystemFont = _fontManager.UsingSystemFont;
        var key = (store, language, font, usingSystemFont);
        if (_statusCacheValid && key == _statusCacheKey)
            return _cachedStatusText;

        var text = _interfaceText.Strings;
        string result;
        if (store is null)
        {
            result = text.StatusNoData;
        }
        else
        {
            var fontText = font is null
                ? text.StatusFontMissing
                : string.Format(text.StatusFont, font) +
                  (usingSystemFont ? text.StatusSystemFontSuffix : string.Empty);

            var variant = store.PrimaryVariant == ChineseVariant.Traditional
                ? text.StatusVariantTraditional
                : text.StatusVariantSimplified;

            if (store.UsedFallback)
                variant += text.StatusFallbackSuffix;

            result = string.Format(
                text.StatusSummary,
                variant,
                store.TextEntryCount,
                store.NameEntryCount,
                fontText);
        }

        _statusCacheKey = key;
        _cachedStatusText = result;
        _statusCacheValid = true;
        return result;
    }

    private string BuildDataSourceText()
    {
        var key = (
            _configuration.Variant,
            _configuration.DownloadBothVariants,
            _interfaceText.Language,
            _nativeRawStore.Version,
            _nativeRawStore.FallbackVersion,
            _nativeRawStore.IsBusy,
            _nativeRawStore.Status);
        if (_dataSourceCacheValid && key == _dataSourceCacheKey)
            return _cachedDataSourceText;

        var text = _interfaceText.Strings;

        var hasCn = _nativeRawStore.HasVariant(ChineseVariant.Simplified);
        var hasTc = _nativeRawStore.HasVariant(ChineseVariant.Traditional);

        string result;
        if (!hasCn && !hasTc)
        {
            result = text.DataSourceBuiltIn;
        }
        else
        {
            var installedVersion = _nativeRawStore.VersionFor(_configuration.Variant);
            if (installedVersion.Length == 0)
            {
                installedVersion = _nativeRawStore.VersionFor(
                    _configuration.Variant == ChineseVariant.Traditional
                        ? ChineseVariant.Simplified
                        : ChineseVariant.Traditional);
            }

            var version = string.IsNullOrEmpty(installedVersion)
                ? text.DataSourceUnknownVersion
                : string.Format(text.DataSourceVersion, installedVersion);

            if (!hasCn || !hasTc)
            {
                result = _configuration.DownloadBothVariants
                    ? text.DataSourceMissingVariant
                    : string.Format(text.DataSourceSelectedOnly, version);
            }
            else
            {
                result = string.Format(text.DataSourceBoth, version);
            }
        }

        _dataSourceCacheKey = key;
        _cachedDataSourceText = result;
        _dataSourceCacheValid = true;
        return result;
    }

    /// <summary>
    /// Resolves conditionals in stored Chinese text and applies the optional
    /// simplified/traditional conversion. The artifact keeps conditionals because the
    /// branch depends on the player.
    /// </summary>
    private string ResolveDisplayText(string text)
        => ChineseConverter.Convert(
            MacroNormalizer.CleanForDisplay(text, EvaluateCondition, PlayerState.CharacterName),
            _configuration.Conversion);

    /// <summary>
    /// Answers the conditionals the dumps use. Only the player's gender is known;
    /// every other condition returns null, and the first branch is shown.
    /// </summary>
    private bool? EvaluateCondition(string condition)
    {
        if (!PlayerState.IsLoaded)
            return null;

        return PlayerConditionEvaluator.Evaluate(
            condition,
            PlayerState.Sex == Sex.Female,
            PlayerState.GrandCompany.RowId,
            PlayerState.GetGrandCompanyRank(PlayerState.GrandCompany.Value));
    }

    /// <summary>
    /// Applies a finished download on the game thread: the updater runs in the
    /// background and only raises a flag. A parsed artifact is also finished here,
    /// because reading the live sheets has to happen on the game thread.
    /// </summary>
    private DateTime _lastBattleTalkHookAttempt = DateTime.MinValue;

    private void OnTick()
    {
        var targetVersion = _gameDataVersion;
        _nativeRawStore.Poll(targetVersion);
        if (_configuration.Enabled)
            _nativeRawStore.EnsureAutomaticUpdate(targetVersion);

        var sheetBudgetStart = Stopwatch.GetTimestamp();
        AdvanceStoreLoad();
        var remainingSheetBudget = SheetReadBudget - Stopwatch.GetElapsedTime(sheetBudgetStart);
        AdvanceSurfaceLookup(remainingSheetBudget);
        AnnounceUpdateResult();
        _nativePageService.Tick();
        _fontReplacement.WatchPenumbra();
        _fontPackOps.Poll();

        var nativeServing = NativeUiRuntime.Serving;
        if (nativeServing != _nativeWasServing)
        {
            _nativeWasServing = nativeServing;
            RefreshAllHandlersForServingTransition();
        }

#if SINOPHONE_TESTING
        // A testing run is frame-driven so the game keeps drawing between cases.
        _harnessHost?.Tick();
#endif

        // The plugin can load before the UI module exists, and nothing else retries. A battle talk
        // line that arrives first would stay English for the whole session otherwise.
        if (!_battleTalkHandler.IsHooked
            && NeedsBattleTalkHooks(_configuration)
            && DateTime.UtcNow - _lastBattleTalkHookAttempt > TimeSpan.FromSeconds(5))
        {
            _lastBattleTalkHookAttempt = DateTime.UtcNow;
            _battleTalkHandler.EnsureHooks();
        }

        if (!_nativeRawStore.ConsumeReloadRequest())
            return;

        SaveConfiguration();
        _dataSourceCacheValid = false;
        InvalidateSurfaceLookup();
        StartStoreLoad();
        _nativePageService.OnRawDataUpdated();
    }

    internal static bool NeedsBattleTalkHooks(Configuration configuration)
    {
        if (!configuration.Enabled)
            return false;

        var mode = NativeUiPolicy.ModeForIgnoringQuickToggle(configuration, TranslationSurface.BattleTalk);
        return mode == DisplayMode.InGameText
               || (mode == DisplayMode.NativePage && !configuration.PageAllSheets);
    }

    internal static bool ShouldAcceptSurfaceLookupResult(
        long resultGeneration,
        long currentGeneration,
        bool succeeded)
        => succeeded && resultGeneration == currentGeneration;

    internal static bool ShouldStartSurfaceLookup(
        bool needsLookup,
        bool hasPrimarySource,
        bool hasPending,
        DateTime utcNow,
        DateTime retryAfterUtc,
        bool isUpToDate)
        => needsLookup
           && hasPrimarySource
           && !hasPending
           && utcNow >= retryAfterUtc
           && !isUpToDate;

    internal static bool ShouldSliceSurfaceLookup(
        bool loadExtractionActive,
        TimeSpan remainingBudget)
        => !loadExtractionActive && remainingBudget > TimeSpan.Zero;

    private static void CancelAndDisposeCts(ref CancellationTokenSource? slot)
    {
        var old = Interlocked.Exchange(ref slot, null);
        if (old is null)
            return;

        try
        {
            old.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            old.Dispose();
        }
    }

    private void CancelInFlightSurfaceLookup()
    {
        _surfaceLookupGeneration++;
        CancelAndDisposeCts(ref _surfaceLookupCts);
        ObserveDroppedTask(_surfacePreWarmTask);
        ObserveDroppedTask(_pendingSurfaceLookup);
        _surfacePreWarmTask = null;
        _surfaceExtraction = null;
        _pendingSurfaceLookup = null;
        _surfaceInFlightTarget = null;
    }

    private void ReleaseSurfaceLookup()
    {
        CancelInFlightSurfaceLookup();
        _surfaceLookupBuilt = false;
        _surfaceLookupSections = SurfaceLookupSections.None;
        _nextSurfaceLookupRetryUtc = DateTime.MinValue;
        Interlocked.Exchange(ref _surfaceLookup, null)?.Dispose();
    }

    private void InvalidateSurfaceLookup()
    {
        ReleaseSurfaceLookup();
    }

    internal static bool NeedsSurfaceLookup(Configuration configuration)
        => SurfaceLookupSectionMap.RequiredFor(configuration) != SurfaceLookupSections.None;

    private void AdvanceSurfaceLookup(TimeSpan remainingSliceBudget)
    {
        if (_disposed)
            return;

        var requiredSections = _requiredSurfaceSections;
        if (requiredSections == SurfaceLookupSections.None)
        {
            if (_surfacePreWarmTask is not null
                || _surfaceExtraction is not null
                || _pendingSurfaceLookup is not null
                || Volatile.Read(ref _surfaceLookup) is not null
                || _surfaceLookupBuilt)
            {
                ReleaseSurfaceLookup();
            }

            return;
        }

        if (_pendingSurfaceLookup is { IsCompleted: true } pending)
        {
            _pendingSurfaceLookup = null;
            _surfaceInFlightTarget = null;
            if (pending.IsCanceled)
            {
                return;
            }

            if (pending.IsFaulted)
            {
                _log.Warning(
                    pending.Exception?.GetBaseException(),
                    "Failed to build the native surface lookup; retrying in {Seconds}s.",
                    (int)SurfaceLookupRetryDelay.TotalSeconds);
                _nextSurfaceLookupRetryUtc = DateTime.UtcNow + SurfaceLookupRetryDelay;
            }
            else if (pending.IsCompletedSuccessfully)
            {
                var built = pending.Result;
                if (!ShouldAcceptSurfaceLookupResult(built.Generation, _surfaceLookupGeneration, true))
                {
                    built.Lookup.Dispose();
                }
                else
                {
                    Interlocked.Exchange(ref _surfaceLookup, built.Lookup)?.Dispose();
                    _surfaceLookupRawVersion = built.Target.RawVersion;
                    _surfaceLookupFallbackRawVersion = built.Target.FallbackRawVersion;
                    _surfaceLookupVariant = built.Target.Variant;
                    _surfaceLookupUseFallback = built.Target.UseFallback;
                    _surfaceLookupConversion = built.Target.Conversion;
                    _surfaceLookupSections = built.Target.Sections;
                    _surfaceLookupBuilt = true;
                    _nextSurfaceLookupRetryUtc = DateTime.MinValue;
                    RefreshSurfaceHandlers(includeLookupOnlyHandlers: true, clearChatCache: true);
                }
            }
        }

        var primaryRaw = _nativeRawStore.Source;
        var useFallback = _configuration.UseFallbackVariant;
        var fallbackRaw = useFallback ? _nativeRawStore.FallbackSource : null;
        var rawVersion = primaryRaw is not null ? _nativeRawStore.Version : string.Empty;
        var fallbackRawVersion = fallbackRaw is not null ? _nativeRawStore.FallbackVersion : string.Empty;
        var variant = _configuration.Variant;
        var conversion = _configuration.Conversion;
        var desiredTarget = new SurfaceLookupTarget(
            rawVersion,
            fallbackRawVersion,
            variant,
            useFallback,
            conversion,
            requiredSections);

        var hasInFlight = _surfacePreWarmTask is not null
                          || _surfaceExtraction is not null
                          || _pendingSurfaceLookup is not null;
        if (hasInFlight && (primaryRaw is null || _surfaceInFlightTarget != desiredTarget))
            CancelInFlightSurfaceLookup();

        if (_surfacePreWarmTask is { } preWarm)
        {
            if (!preWarm.IsCompleted)
                return;

            _surfacePreWarmTask = null;
            if (preWarm.IsCanceled)
            {
                _surfaceInFlightTarget = null;
                return;
            }

            if (preWarm.IsFaulted)
            {
                _log.Warning(
                    preWarm.Exception?.GetBaseException(),
                    "Failed to pre-warm native surface lookup sheets; retrying in {Seconds}s.",
                    (int)SurfaceLookupRetryDelay.TotalSeconds);
                _nextSurfaceLookupRetryUtc = DateTime.UtcNow + SurfaceLookupRetryDelay;
                _surfaceInFlightTarget = null;
                return;
            }

            _surfaceExtraction = SurfaceLookupExtraction.Create(DataManager, desiredTarget.Sections);
        }

        if (_surfaceExtraction is { } extraction)
        {
            // Share one 4 ms frame budget with SheetExtraction; pause only while _loadExtraction
            // has unfinished row reads (not while TranslationStore.Build runs off-thread).
            if (!ShouldSliceSurfaceLookup(_loadExtraction is { IsComplete: false }, remainingSliceBudget))
                return;

            extraction.Extract(remainingSliceBudget);
            if (!extraction.IsComplete)
                return;

            var snapshot = extraction.CompleteSnapshot();
            _surfaceExtraction = null;

            if (primaryRaw is null || primaryRaw.IsDisposed || fallbackRaw is { IsDisposed: true })
            {
                _surfaceInFlightTarget = null;
                return;
            }

            var target = _surfaceInFlightTarget ?? desiredTarget;
            var generation = _surfaceLookupGeneration;
            var token = _surfaceLookupCts?.Token ?? _disposeCts.Token;
            _pendingSurfaceLookup = Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                var lookup = NativeSurfaceLookup.BuildFromSnapshot(
                    snapshot,
                    primaryRaw,
                    fallbackRaw,
                    target.Variant,
                    target.Conversion,
                    token);
                if (token.IsCancellationRequested)
                {
                    lookup.Dispose();
                    token.ThrowIfCancellationRequested();
                }

                return new SurfaceLookupBuild(generation, target, lookup);
            }, token);
            return;
        }

        if (_pendingSurfaceLookup is not null)
            return;

        var isUpToDate = _surfaceLookupBuilt
            && string.Equals(_surfaceLookupRawVersion, desiredTarget.RawVersion, StringComparison.Ordinal)
            && string.Equals(_surfaceLookupFallbackRawVersion, desiredTarget.FallbackRawVersion, StringComparison.Ordinal)
            && _surfaceLookupVariant == desiredTarget.Variant
            && _surfaceLookupUseFallback == desiredTarget.UseFallback
            && _surfaceLookupConversion == desiredTarget.Conversion
            && _surfaceLookupSections == desiredTarget.Sections;

        if (!ShouldStartSurfaceLookup(
                _needsSurfaceLookup,
                hasPrimarySource: primaryRaw is not null,
                hasPending: false,
                DateTime.UtcNow,
                _nextSurfaceLookupRetryUtc,
                isUpToDate))
        {
            return;
        }

        var dataManager = DataManager;
        CancelAndDisposeCts(ref _surfaceLookupCts);
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token);
        _surfaceLookupCts = cts;
        _surfaceInFlightTarget = desiredTarget;
        var preWarmToken = cts.Token;
        var sectionsToWarm = desiredTarget.Sections;
        _surfacePreWarmTask = Task.Run(
            () => SurfaceLookupExtraction.PreWarmSheets(dataManager, sectionsToWarm, preWarmToken),
            preWarmToken);
    }

    /// <summary>
    /// Starts loading the store cache or indexing installed ixion archives on a worker task.
    /// Replaces any load still in flight, so a settings change is never overwritten by an older result.
    /// </summary>
    private void StartStoreLoad()
    {
        if (_disposed)
            return;

        var configuration = _configuration;
        var log = Log;
        var dataManager = DataManager;
        var variant = configuration.Variant;
        var useFallback = configuration.UseFallbackVariant;
        var fallbackVariant = variant == ChineseVariant.Traditional
            ? ChineseVariant.Simplified
            : ChineseVariant.Traditional;
        var primaryDir = _nativeRawStore.SqPackDirectory(variant);
        var fallbackDir = useFallback ? _nativeRawStore.SqPackDirectory(fallbackVariant) : null;
        var primaryVersion = _nativeRawStore.VersionFor(variant);
        var fallbackVersion = _nativeRawStore.VersionFor(fallbackVariant);

        // Descriptors hold Lumina objects, so they are created on the game thread.
        // A cached index needs them too: some lookups still read the live English
        // text to choose a row's slot.
        var descriptors = SheetCatalog.Create(DataManager);
        var cachePath = Path.Combine(
            PluginInterface.GetPluginConfigDirectory(),
            TranslationStore.CacheFileName);
        var cacheKey = BuildStoreCacheKey();
        var dialogueLog = new PluginLog(log, configuration, LogCategory.Dialogue);
        var dataLog = new PluginLog(log, configuration, LogCategory.Data);

        var generation = Interlocked.Increment(ref _storeLoadGeneration);
        CancelAndDisposeCts(ref _storeLoadCts);
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token);
        _storeLoadCts = cts;
        var token = cts.Token;

        ObserveDroppedTask(_pendingParse);
        ObserveDroppedTask(_pendingBuild);

        _parsedForLoad = null;
        _loadDescriptors = descriptors;
        _loadExtraction = null;
        _pendingBuild = null;
        _pendingBuildGeneration = 0;
        _loadCachePath = cachePath;
        _loadCacheKey = cacheKey;
        _pendingParseGeneration = generation;

        _pendingParse = Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();

            // A cache hit skips the raw EXD parse, the sheet reads, and the index
            // build. The live sheets are read only when it misses.
            if (TranslationStore.TryLoadCache(
                    cachePath,
                    cacheKey,
                    descriptors,
                    dialogueLog,
                    ResolveDisplayText,
                    () => CurrentPlayerName(),
                    out var cached))
            {
                token.ThrowIfCancellationRequested();
                return new StoreLoadResult(cached, null);
            }

            token.ThrowIfCancellationRequested();

            if (primaryDir is null && fallbackDir is null)
                return new StoreLoadResult(null, null);

            var parsed = RawExdTranslationLoader.LoadFromDirectories(
                primaryDir,
                fallbackDir,
                variant,
                useFallback,
                dataManager,
                primaryVersion,
                fallbackVersion,
                dataLog);
            token.ThrowIfCancellationRequested();
            return new StoreLoadResult(null, parsed);
        }, token);
    }

    /// <summary>
    /// Ties a cached index to the inputs it was built from. A game patch changes the
    /// text the index is keyed on, a new download changes the archive, and a launcher
    /// language change changes the text on every sheet, so any of them makes the cache
    /// stale. IndexFormatVersion is part of the key because an index change, such as a
    /// new match rule, only ships in a new build. The assembly identity is deliberately
    /// left out: it changes on every build and would force a full reindex.
    /// </summary>
    private string BuildStoreCacheKey()
    {
        var primary = _configuration.Variant;
        var fallback = primary == ChineseVariant.Traditional
            ? ChineseVariant.Simplified
            : ChineseVariant.Traditional;

        return StoreCacheKey.Build(
            primary,
            _configuration.UseFallbackVariant,
            _configuration.Conversion,
            TranslationStore.IndexFormatVersion,
            _gameDataVersion,
            DataManager.Language,
            _nativeRawStore.SourceIdentity(primary),
            _configuration.UseFallbackVariant ? _nativeRawStore.SourceIdentity(fallback) : string.Empty);
    }

    /// <summary>
    /// Turns the failure recorder on for a dev plugin. Every other build gets null,
    /// so the lookup paths only pay a null check.
    /// </summary>
    private FailureRecorder? CreateFailureRecorder()
    {
#if SINOPHONE_TESTING
        if (!PluginInterface.IsDev)
            return null;

        var level = FailureLevels.Parse(Environment.GetEnvironmentVariable("SINOPHONE_FAILURE_LEVEL"));
        var root = Environment.GetEnvironmentVariable("SINOPHONE_FAILURE_DIR");
        if (string.IsNullOrWhiteSpace(root))
            root = Path.Combine(PluginInterface.GetPluginConfigDirectory(), "failures");

        var assemblyVersion = PluginInterface.Manifest.AssemblyVersion;
        var build = new FailureBuildInfo(
            assemblyVersion.ToString(assemblyVersion.Build >= 0 ? 3 : 2),
            _configuration.Variant.ToString(),
            _gameDataVersion,
            DataManager.Language.ToString(),
            TranslationStore.IndexFormatVersion);

        var recorder = FailureRecorder.TryCreate(
            root,
            build,
            level,
            path =>
            {
                if (_configuration.LogFailureFiles)
                    _log.Info("Failure case written to {Path}.", path);
            },
            warning => _log.Warning("{Warning}", warning));

        if (recorder is not null && _configuration.LogFailureFiles)
            _log.Info("Failure cases are written to {Path}.", recorder.SessionDirectory);

        return recorder;
#else
        return null;
#endif
    }

    private string ReadGameDataVersion()
    {
        try
        {
            return DataManager.GameData.Repositories.TryGetValue("ffxiv", out var repository)
                ? repository.Version
                : "unknown";
        }
        catch (Exception ex)
        {
            // An unknown version only costs a rebuild, so do not fail the load.
            _log.Debug(ex, "Could not read the game data version.");
            return "unknown";
        }
    }

    /// <summary>
    /// The most time the game thread spends reading game sheets in one frame.
    /// The rest of the load runs on worker tasks.
    /// </summary>
    private static readonly TimeSpan SheetReadBudget = TimeSpan.FromMilliseconds(4);

    /// <summary>
    /// Moves a load started by <see cref="StartStoreLoad"/> one step forward: parse
    /// on a worker task, read the live sheets in small slices, index on a worker
    /// task, then swap the store in. No step runs long enough to stall a frame.
    /// </summary>
    private void AdvanceStoreLoad()
    {
        if (_disposed)
            return;

        if (_pendingParse is { } parse)
        {
            if (!parse.IsCompleted)
                return;

            var parseGeneration = _pendingParseGeneration;
            _pendingParse = null;

            if (parse.IsCanceled || parseGeneration != Volatile.Read(ref _storeLoadGeneration))
                return;

            if (parse.IsFaulted)
            {
                _log.Error(parse.Exception, "Failed to load the translation data.");
                return;
            }

            var result = parse.Result;

            if (result.Cached is { } cached)
            {
                // The cache holds the finished index, so the sheet reads and the
                // build are skipped. Overlay windows gate drawing on font readiness.
                _parsedForLoad = null;
                _loadDescriptors = null;
                _loadExtraction = null;
                SwapStore(cached);
                return;
            }

            var parsed = result.Parsed;
            if (parsed is null)
            {
                _log.Warning("No translation artifacts are available. Talk text will not be translated.");
                return;
            }

            _parsedForLoad = parsed;
            _loadExtraction = new SheetExtraction(parsed, _loadDescriptors!);
        }

        if (_parsedForLoad is null)
            return;

        if (_loadExtraction is { IsComplete: false } extraction)
        {
            extraction.Extract(SheetReadBudget);
            if (!extraction.IsComplete)
                return;

            new PluginLog(Log, _configuration, LogCategory.Data).Debug(
                "Read {Rows:N0} sheet rows for the {Variant} index across several frames.",
                extraction.RowCount,
                _parsedForLoad.Variant);
        }

        if (_pendingBuild is null)
        {
            var parsed = _parsedForLoad;
            var descriptors = _loadDescriptors!;
            var prepared = _loadExtraction!;
            var variant = parsed.Variant;
            var log = Log;
            var configuration = _configuration;
            var indexResolver = CreateLoadDisplayResolver();
            var cachePath = _loadCachePath;
            var cacheKey = _loadCacheKey;
            var dataLog = new PluginLog(log, configuration, LogCategory.Data);
            var buildGeneration = Volatile.Read(ref _storeLoadGeneration);
            var token = _storeLoadCts?.Token ?? _disposeCts.Token;

            _pendingBuildGeneration = buildGeneration;

            // Building touches no game sheet now, so it can run off the game
            // thread. It uses a copy of the player state, but lookups keep the live
            // resolver, so a character switch is still picked up.
            _pendingBuild = Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();

                var built = TranslationStore.Build(
                    parsed,
                    descriptors,
                    prepared,
                    variant,
                    log,
                    ResolveDisplayText,
                    () => CurrentPlayerName(),
                    configuration,
                    indexResolver);

                // Saving here keeps the disk write off the game thread. Skip writing if
                // a newer load superseded this one or the plugin is shutting down.
                if (built is not null
                    && !token.IsCancellationRequested
                    && buildGeneration == Volatile.Read(ref _storeLoadGeneration))
                {
                    TranslationStore.SaveCache(cachePath, cacheKey, built, dataLog);
                }

                return built;
            }, token);
        }

        if (!_pendingBuild.IsCompleted)
            return;

        var build = _pendingBuild;
        var completedGeneration = _pendingBuildGeneration;
        _pendingBuild = null;
        _parsedForLoad = null;
        _loadDescriptors = null;
        _loadExtraction = null;

        if (build.IsCanceled || completedGeneration != Volatile.Read(ref _storeLoadGeneration))
            return;

        if (build.IsFaulted)
        {
            _log.Error(build.Exception, "Failed to build the translation store.");
            return;
        }

        var store = build.Result;
        if (store is null)
            return;

        SwapStore(store);
    }

    private void SwapStore(TranslationStore store)
    {
        if (_disposed)
            return;

        _log.Debug("Translation store is ready; swapped it in.");
        Volatile.Write(ref _store, store);
        _overlay.Hide();
        RefreshSurfaceHandlers(includeLookupOnlyHandlers: false, clearChatCache: false);
    }

    /// <summary>
    /// The character's name, for the placeholder the dumps write as "Player". PlayerState is the
    /// first source; the object table is the second, because a lookup that runs before the player
    /// state has loaded would otherwise find no name and leave the line English.
    /// </summary>
    private static string CurrentPlayerName()
    {
        var name = PlayerState?.CharacterName;
        if (!string.IsNullOrWhiteSpace(name))
            return name;

        return ObjectTable?.LocalPlayer?.Name.TextValue ?? string.Empty;
    }

    internal static Func<string, bool?> CreateConditionEvaluator(
        bool loaded,
        bool isFemale,
        uint grandCompanyRowId,
        int grandCompanyRank)
        => loaded
            ? condition => PlayerConditionEvaluator.Evaluate(condition, isFemale, grandCompanyRowId, grandCompanyRank)
            : static _ => null;

    /// <summary>
    /// The display resolver for the index build. The build runs on a worker task,
    /// so the player state it may need is read once here and captured.
    /// </summary>
    private Func<string, string> CreateLoadDisplayResolver()
    {
        var loaded = PlayerState.IsLoaded;
        var isFemale = loaded && PlayerState.Sex == Sex.Female;
        var companyRowId = loaded ? PlayerState.GrandCompany.RowId : 0;
        var companyRank = loaded
            ? PlayerState.GetGrandCompanyRank(PlayerState.GrandCompany.Value)
            : 0;
        var characterName = loaded ? PlayerState.CharacterName : null;
        var conversion = _configuration.Conversion;
        var evaluate = CreateConditionEvaluator(loaded, isFemale, companyRowId, companyRank);

        return text => ChineseConverter.Convert(
            MacroNormalizer.CleanForDisplay(text, evaluate, characterName),
            conversion);
    }

    private static unsafe MenuExclusionContext CurrentMenuExclusions()
    {
        var playerName = CurrentPlayerName();
        var localPlayer = ObjectTable?.LocalPlayer;
        var fcTag = localPlayer?.CompanyTag.TextValue;
        string? fcName = null;
        try
        {
            var fcProxy = InfoProxyFreeCompany.Instance();
            if (fcProxy is not null)
                fcName = fcProxy->NameString;
        }
        catch (Exception)
        {
            // Optional safety exclusion; fail open if InfoProxy is unavailable during boot.
        }

        string? worldName = null;
        string? homeWorldName = null;
        if (PlayerState is { IsLoaded: true })
        {
            worldName = PlayerState.CurrentWorld.ValueNullable?.Name.ExtractText();
            homeWorldName = PlayerState.HomeWorld.ValueNullable?.Name.ExtractText();
        }
        else if (localPlayer is not null)
        {
            worldName = localPlayer.CurrentWorld.ValueNullable?.Name.ExtractText();
            homeWorldName = localPlayer.HomeWorld.ValueNullable?.Name.ExtractText();
        }

        return new MenuExclusionContext(playerName, fcName, fcTag, worldName, homeWorldName);
    }

    /// <summary>
    /// Turns nameplate translation on or off for the current settings. A new store or a
    /// changed English-name setting needs a fresh lookup, so every plate is laid out again.
    /// </summary>
    private void RefreshNamePlates(bool namesChanged = false)
    {
        var shouldEnable = _configuration.Enabled
            && (NativeUiPolicy.IsInGameText(_configuration, TranslationSurface.Nameplates)
                || NativeUiPolicy.IsInGameText(_configuration, TranslationSurface.Interactables)
                || NativeUiPolicy.IsInGameText(_configuration, TranslationSurface.MinionsAndPets));

        if (shouldEnable)
        {
            if (namesChanged)
                _namePlateNameWriter.Reset();

            _namePlateNameWriter.Enable();
        }
        else
        {
            _namePlateNameWriter.Disable();
        }
    }

    private void SaveConfiguration()
        => PluginInterface.SavePluginConfig(_configuration);

    private void RefreshSurfaceHandlers(bool includeLookupOnlyHandlers, bool clearChatCache)
    {
        RefreshNamePlates(namesChanged: true);
        _itemNameHandler.Refresh();
        if (includeLookupOnlyHandlers)
        {
            _actionStatusHandler.Refresh();
            _placeNameHandler.Refresh();
        }

        _questHandler.Refresh();
        _dutyHandler.Refresh();
        _targetHudHandler.Refresh();
        _shopHandler.Refresh();
        _collectibleHandler.Refresh();
        _codexHandler.Refresh();
        _menuChromeHandler.Refresh();
        _chatLogPanelHandler.Refresh(clearCache: clearChatCache);
    }

    private void OnFontReloaded()
    {
        RefreshSurfaceHandlers(includeLookupOnlyHandlers: true, clearChatCache: false);
        if (_nativeFontPreview.IsActive)
            _nativeFontPreview.Show();
    }

    private void OnQuickToggleMaskChanged(ulong changedMask)
    {
        if (_disposed || changedMask == 0UL)
            return;

        _log.Debug(
            "Quick-toggle changed mask 0x{ChangedMask:X} (paused mask=0x{PausedMask:X}, count={PausedCount}).",
            changedMask,
            QuickToggleRuntime.State.PausedMask,
            QuickToggleRuntime.State.PausedCount);

        RefreshHandlersForQuickToggleMask(changedMask);
    }

    internal static ulong CollectEligibleQuickToggleMask(Configuration configuration)
    {
        if (!configuration.Enabled || configuration.PageAllSheets)
            return 0UL;

        var mask = 0UL;
        foreach (var descriptor in SurfaceRegistry.All)
        {
            if (QuickTogglePolicy.IsSurfaceEligible(configuration, descriptor.Surface))
                mask |= QuickToggleState.SurfaceMask(descriptor.Surface);
        }

        return mask;
    }

    private void PauseAllQuickToggles()
    {
        if (_disposed)
            return;

        var eligibleMask = CollectEligibleQuickToggleMask(_configuration);
        var toPause = eligibleMask & ~QuickToggleRuntime.State.PausedMask;
        if (toPause == 0UL)
            return;

        QuickToggleRuntime.State.ToggleMask(toPause);
        _log.Debug("Paused all eligible quick-toggle surfaces (mask=0x{PausedMask:X}).", toPause);
        RefreshHandlersForQuickToggleMask(toPause);
    }

    private void ResumeAllQuickToggles()
    {
        if (_disposed)
            return;

        var clearedMask = QuickToggleRuntime.State.Clear();
        if (clearedMask == 0UL)
            return;

        _log.Debug("Resumed all quick-toggled surfaces (cleared mask=0x{ClearedMask:X}).", clearedMask);
        RefreshHandlersForQuickToggleMask(clearedMask);
    }

    private void RefreshHandlersForQuickToggleMask(ulong changedMask)
    {
        if (changedMask == 0UL)
            return;

        var refreshCodex = QuickToggleState.ContainsSurface(changedMask, TranslationSurface.CodexAndNotes);
        var refreshMinions = QuickToggleState.ContainsSurface(changedMask, TranslationSurface.MinionsAndPets);
        var refreshCollectibles = QuickToggleState.ContainsSurface(changedMask, TranslationSurface.CollectibleNames);
        var refreshMap = QuickToggleState.ContainsSurface(changedMask, TranslationSurface.Map);
        var refreshActions = QuickToggleState.ContainsSurface(changedMask, TranslationSurface.Actions)
                             || QuickToggleState.ContainsSurface(changedMask, TranslationSurface.ActionDescriptions)
                             || refreshMinions
                             || refreshCollectibles;
        var refreshMenus = QuickToggleState.ContainsSurface(changedMask, TranslationSurface.Menus)
                           || refreshCollectibles;
        var refreshQuests = QuickToggleState.ContainsSurface(changedMask, TranslationSurface.Quests)
                            || QuickToggleState.ContainsSurface(changedMask, TranslationSurface.QuestDetails);
        var refreshDuties = QuickToggleState.ContainsSurface(changedMask, TranslationSurface.Duties)
                            || QuickToggleState.ContainsSurface(changedMask, TranslationSurface.DutyDescriptions)
                            || refreshMap;
        var refreshItems = QuickToggleState.ContainsSurface(changedMask, TranslationSurface.Items);
        var refreshShops = QuickToggleState.ContainsSurface(changedMask, TranslationSurface.Shops)
                           || refreshItems;
        var refreshChatLog = QuickToggleState.ContainsSurface(changedMask, TranslationSurface.ChatLog);

        if (refreshCodex)
            _codexHandler.Refresh();
        if (refreshMinions)
        {
            RefreshNamePlates(namesChanged: true);
            _targetHudHandler.Refresh();
        }

        if (refreshMinions || refreshCollectibles)
            _collectibleHandler.Refresh();
        if (refreshMap)
            _placeNameHandler.Refresh();
        if (refreshActions)
            _actionStatusHandler.Refresh();
        if (refreshMenus)
            _menuChromeHandler.Refresh();
        if (refreshQuests)
            _questHandler.Refresh();
        if (refreshDuties)
            _dutyHandler.Refresh();
        if (refreshItems)
            _itemNameHandler.Refresh();
        if (refreshShops)
            _shopHandler.Refresh();
        if (refreshChatLog)
            _chatLogPanelHandler.Refresh(clearCache: false);
    }

    private void RefreshAllHandlersForServingTransition()
    {
        _requiredSurfaceSections = SurfaceLookupSectionMap.RequiredFor(_configuration);
        _needsSurfaceLookup = _requiredSurfaceSections != SurfaceLookupSections.None;
        if (!_needsSurfaceLookup)
            ReleaseSurfaceLookup();

        var prunedMask = QuickToggleRuntime.State.PruneIneligible(
            s => QuickTogglePolicy.IsSurfaceEligible(_configuration, s));
        if (prunedMask != 0UL)
            _log.Debug("Pruned quick-toggle pauses on game-page serving transition (mask=0x{PrunedMask:X}).", prunedMask);

        RefreshSurfaceHandlers(includeLookupOnlyHandlers: true, clearChatCache: false);
        _talkHandler.RestoreNativeText();
        _selectionDialogHandler.RestoreAll();
        _chatBubbleHandler.RestoreAll();
        _overlay.Hide();
    }

    private void ApplyGamePages()
    {
        // Game-page route changes take effect after the next game restart.
        _nativePageService.ApplyPendingChanges();
        _overlay.Hide();
    }

    private void ApplyFirstRunProfile()
    {
        var pagesRequested = _configuration.NativeUiEnabled
                             && NativeUiPolicy.EnabledRules(_configuration).Count > 0;

        ApplySettings();
        _configWindow.OnBulkSettingsChanged();

        if (pagesRequested)
        {
            _log.Info("First-run profile applied; applying game pages.");
            _nativePageService.ApplyPendingChanges();
        }
        else
        {
            _log.Info("First-run profile applied; no native page is requested.");
        }

        SaveConfiguration();

        if (_configuration.CheckForDataUpdates || _nativeRawStore.IsMissingRequiredFile())
            _nativeRawStore.EnsureAutomaticUpdate(_gameDataVersion);
    }

    private void ApplySettings()
    {
        var current = SettingsSnapshot.Capture(_configuration);
        var changes = current.Diff(_settings);
        _settings = current;

        NativeUiRuntime.SyncNonPageModes(_configuration);
        _requiredSurfaceSections = SurfaceLookupSectionMap.RequiredFor(_configuration);
        _needsSurfaceLookup = _requiredSurfaceSections != SurfaceLookupSections.None;
        if (!_needsSurfaceLookup)
            ReleaseSurfaceLookup();

        var quickToggleClearedMask = QuickTogglePolicy.ShouldClearAll(changes)
            ? QuickToggleRuntime.State.Clear()
            : QuickToggleRuntime.State.PruneIneligible(s => QuickTogglePolicy.IsSurfaceEligible(_configuration, s));
        if (quickToggleClearedMask != 0UL)
        {
            _log.Debug(
                "Cleared ineligible quick-toggle pauses after settings change (mask=0x{ClearedMask:X}).",
                quickToggleClearedMask);
        }

        if (changes.PageSettingsChanged)
            _log.Info("Page settings changed; apply game pages to update active routes.");

        if (changes.NativeTextModeChanged
            || changes.ChatBubbleSettingsChanged
            || changes.SelectionSettingsChanged
            || changes.TargetRefresh
            || changes.ItemRefresh)
        {
            _log.Info(
                "Surface modes: Talk={Talk}, Selection={Selection}, BattleTalk={BattleTalk}, " +
                "Bubbles={Bubbles}, Nameplates={Nameplates}, Items={Items}.",
                _configuration.SurfaceSettingsFor(TranslationSurface.Talk).Mode,
                _configuration.SurfaceSettingsFor(TranslationSurface.Selection).Mode,
                _configuration.SurfaceSettingsFor(TranslationSurface.BattleTalk).Mode,
                _configuration.SurfaceSettingsFor(TranslationSurface.ChatBubbles).Mode,
                _configuration.SurfaceSettingsFor(TranslationSurface.Nameplates).Mode,
                _configuration.SurfaceSettingsFor(TranslationSurface.Items).Mode);
        }

        if (changes.NativeTextModeChanged || changes.PluginDisabled)
        {
            // Turning native mode off, or disabling the plugin, must put the game's own
            // line back instead of leaving Chinese in the dialogue box until the next line.
            // Turning native mode on hides the overlay, which it replaces. The restore is
            // a no-op when native mode wrote nothing.
            _talkHandler.RestoreNativeText();
            _overlay.Hide();
        }

        if (changes.ChatBubbleSettingsChanged || changes.PluginDisabled)
        {
            // Put the game's own bubble text back now; the handler translates the next bubble
            // when the setting is on.
            _chatBubbleHandler.RestoreAll();
            _log.Debug("Chat bubble settings changed; restored the game's text.");
        }

        if (!changes.PluginDisabled && NeedsBattleTalkHooks(_configuration))
        {
            // The plugin can load before the UI module is up, so a load that found none retries
            // here rather than staying English until the next reload.
            _battleTalkHandler.EnsureHooks();
        }

        if (changes.SelectionSettingsChanged || changes.PluginDisabled)
        {
            // Put the game's own prompt back now; the handler re-translates on the
            // next dialog event when the setting is on.
            _selectionDialogHandler.RestoreAll();
            _log.Debug("Selection dialog settings changed; restored the game's text.");
        }

        if (changes.FontPackChanged || changes.PluginPowerChanged)
        {
            // Refresh selection status; hot-reload happens explicitly via Apply & reload font.
            _fontReplacement.RefreshSelection(_configuration.Enabled);
        }

        if (changes.StoreReload)
        {
            // Variant, conversion, or fallback changed. Invalidate any in-flight surface lookup
            // before Poll disposes the old raw sources, and let Poll's background worker open
            // the newly selected local SqPack off the UiBuilder.Draw thread.
            _dataSourceCacheValid = false;
            InvalidateSurfaceLookup();
            var targetVersion = _gameDataVersion;
            _nativeRawStore.Poll(targetVersion);
            StartStoreLoad();

            // The user now needs a variant that is not on disk.
            if (_nativeRawStore.IsMissingRequiredFile())
                _nativeRawStore.EnsureAutomaticUpdate(targetVersion);
        }

        // Turning DownloadBothVariants on needs the opposite variant's archive if it isn't on disk yet.
        if (changes.DownloadCheck)
        {
            _dataSourceCacheValid = false;
            if (_nativeRawStore.IsMissingRequiredFile())
                _nativeRawStore.EnsureAutomaticUpdate(_gameDataVersion);
        }

        if (changes.FontRebuild)
            _fontManager.Rebuild();

        var refreshedNamePlates = changes.TargetRefresh || changes.TargetNameEnglishChanged || changes.PluginDisabled;
        if (refreshedNamePlates)
        {
            RefreshNamePlates(namesChanged: true);
            _targetHudHandler.Refresh();
        }

        if (changes.ItemRefresh)
            _itemNameHandler.Refresh();

        if (changes.ShopRefresh || changes.PluginDisabled)
            _shopHandler.Refresh();

        if (changes.ActionsRefresh || changes.PluginDisabled)
            _actionStatusHandler.Refresh();

        if (changes.MapRefresh || changes.PluginDisabled)
            _placeNameHandler.Refresh();

        if (changes.QuestRefresh || changes.PluginDisabled)
            _questHandler.Refresh();

        if (changes.DutyRefresh || changes.MapRefresh || changes.PluginDisabled)
            _dutyHandler.Refresh();

        if (changes.CollectibleRefresh || changes.PluginDisabled)
            _collectibleHandler.Refresh();

        if (changes.CodexRefresh || changes.PluginDisabled)
            _codexHandler.Refresh();

        if (changes.MenuRefresh || changes.PluginDisabled)
            _menuChromeHandler.Refresh();

        if (changes.ChatLogRefresh || changes.PluginDisabled)
            _chatLogPanelHandler.Refresh(clearCache: changes.StoreReload || changes.PluginDisabled);

        if (!changes.PluginDisabled && quickToggleClearedMask != 0UL)
            RefreshHandlersForQuickToggleMask(quickToggleClearedMask);

        _nativePageService.ApplySettings(changes.PageSettingsChanged);
        if (!refreshedNamePlates)
            RefreshNamePlates();
        SaveConfiguration();
    }

    public void Dispose()
    {
        // Drop loads in flight so they never publish into a disposed plugin.
        _disposed = true;
        try
        {
            _disposeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        CancelAndDisposeCts(ref _storeLoadCts);
        CancelAndDisposeCts(ref _surfaceLookupCts);
        ObserveDroppedTask(_pendingParse);
        ObserveDroppedTask(_pendingBuild);
        ObserveDroppedTask(_surfacePreWarmTask);
        ObserveDroppedTask(_pendingSurfaceLookup);
        _pendingParse = null;
        _pendingBuild = null;
        _surfacePreWarmTask = null;
        _surfaceExtraction = null;
        _surfaceInFlightTarget = null;
        _pendingSurfaceLookup = null;
        _parsedForLoad = null;
        _loadExtraction = null;
        _loadDescriptors = null;

        PluginInterface.UiBuilder.Draw -= _quickToggleOverlay.PrepareFrame;
        PluginInterface.UiBuilder.Draw -= _windowSystem.Draw;
        PluginInterface.UiBuilder.Draw -= OnTick;
        PluginInterface.UiBuilder.OpenConfigUi -= OpenConfigUi;
        PluginInterface.UiBuilder.OpenMainUi -= OpenConfigUi;
        CommandManager.RemoveHandler(CommandName);

        // Dispose probes and handlers before tearing down shared stores and native services
        // so no live addon callback or hook can touch released state.
#if SINOPHONE_TESTING
        _nativeProbe.Dispose();
        _talkContextProbe.Dispose();
        _identityProbe.Dispose();
        _nativePageProbe.Dispose();
        _harnessHost?.Dispose();
#endif
        _chatLogPanelHandler.Dispose();
        _chatLogRestorer.Dispose();
        _chatBubbleHandler.Dispose();
        _battleTalkHandler.Dispose();
        _selectionDialogHandler.Dispose();
        _talkHandler.Dispose();
        _eventYieldReader.Dispose();
        _instanceContentTextClipTracker.Dispose();
        _namePlateNameWriter.Dispose();
        _itemNameHandler.Dispose();
        _actionStatusHandler.Dispose();
        _placeNameHandler.Dispose();
        _questHandler.Dispose();
        _dutyHandler.Dispose();
        _targetHudHandler.Dispose();
        _shopHandler.Dispose();
        _collectibleHandler.Dispose();
        _codexHandler.Dispose();
        _menuChromeHandler.Dispose();

        Volatile.Write(ref _store, null);
        Interlocked.Exchange(ref _surfaceLookup, null)?.Dispose();
        _nativePageService.Dispose();
        _nativeRawStore.Dispose();
        QuickToggleRuntime.Reset();
        NativeUiRuntime.Reset();

        _failures?.Dispose();
        _fontPackOps.Dispose();
        _fontReplacement.Dispose();
        _nativeFontPreview.Dispose();
        _configWindow.Dispose();
        _firstRunWindow.Dispose();
        _windowSystem.RemoveAllWindows();
        _fontManager.Dispose();
        _disposeCts.Dispose();
        if (_devLogPath.Length > 0)
            _log.Info("Sinophone dev session ending.");
        SinophoneLogFile.Stop();
    }

    /// <summary>
    /// What the worker task found: a usable index cache, or the parsed artifacts
    /// that still need their sheet reads and build.
    /// </summary>
    private sealed record StoreLoadResult(TranslationStore? Cached, ParsedArtifacts? Parsed);
}
