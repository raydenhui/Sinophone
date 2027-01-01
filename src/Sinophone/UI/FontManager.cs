using System.Text.Unicode;

namespace Sinophone.UI;

/// <summary>
/// Owns the ImGui font used to render Chinese text. The game's bundled fonts do
/// not contain CJK glyphs, so a Windows system CJK font (or a user-supplied file)
/// is merged into a dedicated atlas handle.
/// </summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed class FontManager : IDisposable
{
    private static readonly string[] TraditionalFontCandidates = ["msjh.ttc", "msjh.ttf", "mingliub.ttc"];
    private static readonly string[] SimplifiedFontCandidates = ["msyh.ttc", "msyh.ttf", "simsun.ttc"];

    /// <summary>
    /// The glyphs the overlay can draw: Latin, punctuation, and CJK. Building the
    /// atlas for all of Unicode stalled the game at load, because ImGui tries every
    /// codepoint in the range before drawing a frame.
    /// </summary>
    private static readonly UnicodeRange[] GlyphRanges =
    [
        UnicodeRanges.BasicLatin,
        UnicodeRanges.Latin1Supplement,
        UnicodeRanges.LatinExtendedA,
        UnicodeRanges.LatinExtendedB,
        UnicodeRanges.LatinExtendedAdditional,
        UnicodeRanges.GreekandCoptic,
        UnicodeRanges.Cyrillic,
        UnicodeRanges.GeneralPunctuation,
        UnicodeRanges.CjkSymbolsandPunctuation,
        UnicodeRanges.Hiragana,
        UnicodeRanges.Katakana,
        UnicodeRanges.CjkUnifiedIdeographsExtensionA,
        UnicodeRanges.CjkUnifiedIdeographs,
        UnicodeRanges.CjkCompatibilityIdeographs,
        UnicodeRanges.HalfwidthandFullwidthForms,
    ];

    private readonly IUiBuilder _uiBuilder;
    private readonly IFontAtlas _atlas;
    private readonly Configuration _configuration;
    private readonly InterfaceText _text;
    private readonly PluginLog _log;

    private readonly object _buildGate = new();
    private readonly List<IFontHandle> _retiredHandles = [];
    private IFontHandle? _handle;
    private int _handleGen;
    private string? _activePath;
    private float _activeSize;
    private volatile bool _buildFailed;
    private volatile bool _disposed;
    private bool _buildInFlight;
    private bool _rebuildRequested;
    private Task _activeBuildTask = Task.CompletedTask;

    private IFontHandle? _uiHandle;
    private int _uiGen;
    private IFontHandle? _cjkUiHandle;
    private int _cjkUiGen;
    private string? _uiPath;
    private string? _cjkUiPath;
    private InterfaceLanguage? _uiLanguage;
    private bool _uiResolved;
    private bool _cjkUiResolved;

    public FontManager(IUiBuilder uiBuilder, Configuration configuration, InterfaceText text, PluginLog log)
    {
        _uiBuilder = uiBuilder;
        _configuration = configuration;
        _text = text;
        _log = log;

        // A private atlas in async mode builds on a worker task. The plugin-private
        // UiBuilder atlas rebuilds on the draw thread, where rasterizing the CJK
        // ranges froze the game for seconds at load.
        _atlas = uiBuilder.CreateFontAtlas(FontAtlasAutoRebuildMode.Async, debugName: "Sinophone");
        Rebuild();
    }

    /// <summary>Font handle to push while drawing Chinese text. Null when no usable font was found.</summary>
    public IFontHandle? Handle => _handle;

    /// <summary>Proportional FontAwesome icon handle provided by Dalamud (resolved lazily during Draw after Scene init).</summary>
    public IFontHandle IconHandle => _uiBuilder.IconFontHandle;

    /// <summary>Fixed-width FontAwesome icon handle for aligned sidebar/card headers (resolved lazily during Draw after Scene init).</summary>
    public IFontHandle IconFixedHandle => _uiBuilder.IconFontFixedWidthHandle;

    /// <summary>
    /// Font for the settings window when its language is Chinese. Null for English and
    /// Japanese, which the default Dalamud font already draws.
    /// </summary>
    public IFontHandle? UiHandle => _uiHandle;

    /// <summary>
    /// Font for native CJK sample text and CJK language labels even when the current settings
    /// UI language is English.
    /// </summary>
    public IFontHandle? CjkUiHandle => InterfaceLanguageResolver.NeedsCjkFont(_text.Language) && _uiHandle is { Available: true }
        ? _uiHandle
        : _cjkUiHandle;

    /// <summary>
    /// True when the handle can draw. A failed build counts as ready, so a broken
    /// font never holds the translation back forever.
    /// </summary>
    public bool IsReady
        => _handle is null || _handle.Available || _handle.LoadException is not null || _buildFailed;

    /// <summary>Path of the font currently loaded, or null when a system font was unavailable.</summary>
    public string? ActiveFontPath => _activePath;

    /// <summary>True when the active font came from Windows rather than the user's custom path.</summary>
    public bool UsingSystemFont { get; private set; }

    /// <summary>
    /// Rebuilds the atlas when the configured font path, size, or variant changed.
    /// Safe to call every time the config window saves.
    /// </summary>
    public void Rebuild()
    {
        if (_disposed)
            return;

        // The settings-window font uses the same custom path, so it may need rebuilding too.
        _uiResolved = false;
        _cjkUiResolved = false;

        var path = ResolveFontPath(
            _configuration,
            _configuration.Variant == ChineseVariant.Traditional,
            out var isSystemFont);
        var size = _configuration.FontSize;

        if (ShouldSkipOverlayRebuild(_handle is not null, _activePath, _activeSize, path, size))
        {
            UsingSystemFont = isSystemFont;
            return;
        }

        RetireHandle(SlotKind.Overlay);
        _activePath = path;
        _activeSize = size;
        UsingSystemFont = isSystemFont;

        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return;

        var created = CreateFontHandle(path, size);
        lock (_buildGate)
        {
            _handle = created;
            _buildFailed = false;
        }

        // Async mode never rebuilds on its own. Coalescing builds keeps glyph
        // rasterization off the draw thread and defers old handle disposal.
        RequestBuild();
    }

    internal static bool ShouldSkipOverlayRebuild(
        bool hasHandle,
        string? activePath,
        float activeSize,
        string? resolvedPath,
        float resolvedSize)
        => hasHandle
           && string.Equals(activePath, resolvedPath, StringComparison.OrdinalIgnoreCase)
           && Math.Abs(activeSize - resolvedSize) < 0.01f;

    internal static bool ShouldMarkOverlayBuildFailed(bool isOverlaySlot, int buildGeneration, int currentGeneration)
        => isOverlaySlot && buildGeneration == currentGeneration;

    /// <summary>
    /// True when a UI font handle needs to be cleared or rebuilt because the resolved path changed.
    /// Prevents rebuilding CJK UI atlases on overlay font-size drags or invalid custom-path keystrokes.
    /// </summary>
    internal static bool ShouldReplaceUiFont(bool hasHandle, string? activePath, string? resolvedPath)
    {
        if (string.IsNullOrEmpty(resolvedPath))
            return hasHandle || !string.IsNullOrEmpty(activePath);

        return !hasHandle || !string.Equals(activePath, resolvedPath, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Keeps the settings-window font in step with its language. Call it while drawing the
    /// window: the language can change in Dalamud's settings without any event reaching us.
    /// </summary>
    public void EnsureUiFont()
    {
        if (_disposed)
            return;

        var language = _text.Language;
        if (_uiResolved && _uiLanguage == language)
            return;

        _uiResolved = true;
        _uiLanguage = language;

        var path = InterfaceLanguageResolver.NeedsCjkFont(language)
            ? ResolveFontPath(_configuration, language == InterfaceLanguage.TraditionalChinese, out _)
            : null;

        if (!ShouldReplaceUiFont(_uiHandle is not null, _uiPath, path))
            return;

        RetireHandle(SlotKind.Ui);
        _uiPath = null;

        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return;

        _uiPath = path;
        var created = CreateFontHandle(path, UiBuilder.DefaultFontSizePx);
        lock (_buildGate)
            _uiHandle = created;

        RequestBuild();
    }

    public void EnsureCjkUiFont()
    {
        if (_disposed || _cjkUiResolved)
            return;

        _cjkUiResolved = true;
        var path = ResolveFontPath(
            _configuration,
            _configuration.Variant == ChineseVariant.Traditional,
            out _);

        if (!ShouldReplaceUiFont(_cjkUiHandle is not null, _cjkUiPath, path))
            return;

        RetireHandle(SlotKind.CjkUi);
        _cjkUiPath = null;

        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return;

        _cjkUiPath = path;
        var created = CreateFontHandle(path, UiBuilder.DefaultFontSizePx);
        lock (_buildGate)
            _cjkUiHandle = created;

        RequestBuild();
    }

    private void RetireHandle(SlotKind slot)
    {
        IFontHandle? disposeNow = null;
        lock (_buildGate)
        {
            IFontHandle? previous;
            switch (slot)
            {
                case SlotKind.Overlay:
                    previous = _handle;
                    _handle = null;
                    _handleGen++;
                    _buildFailed = false;
                    break;
                case SlotKind.Ui:
                    previous = _uiHandle;
                    _uiHandle = null;
                    _uiGen++;
                    break;
                default:
                    previous = _cjkUiHandle;
                    _cjkUiHandle = null;
                    _cjkUiGen++;
                    break;
            }

            if (previous is not null)
            {
                if (_buildInFlight)
                    _retiredHandles.Add(previous);
                else
                    disposeNow = previous;
            }
        }

        disposeNow?.Dispose();
    }

    private void RequestBuild()
    {
        lock (_buildGate)
        {
            if (_disposed)
                return;

            if (_buildInFlight)
            {
                _rebuildRequested = true;
                return;
            }

            _buildInFlight = true;
            _activeBuildTask = RunCoalescedBuildAsync();
        }
    }

    private IFontHandle CreateFontHandle(string path, float sizePx)
        => _atlas.NewDelegateFontHandle(e => e.OnPreBuild(toolkit =>
        {
            var ranges = default(FluentGlyphRangeBuilder)
                .With(GlyphRanges)
                .Build();

            var fontConfig = new SafeFontConfig
            {
                SizePx = sizePx,
                GlyphRanges = ranges,
            };

            toolkit.Font = toolkit.AddFontFromFile(path, fontConfig);
        }));

    private async Task RunCoalescedBuildAsync()
    {
        while (!_disposed)
        {
            IFontHandle? overlayHandle;
            IFontHandle? uiHandle;
            IFontHandle? cjkHandle;
            int overlayGen;
            int uiGen;
            int cjkGen;

            lock (_buildGate)
            {
                overlayHandle = _handle;
                overlayGen = _handleGen;
                uiHandle = _uiHandle;
                uiGen = _uiGen;
                cjkHandle = _cjkUiHandle;
                cjkGen = _cjkUiGen;
            }

            var buildThrew = false;
            try
            {
                await _atlas.BuildFontsAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                buildThrew = true;
                if (!_disposed)
                {
                    lock (_buildGate)
                    {
                        if (ShouldMarkOverlayBuildFailed(isOverlaySlot: true, overlayGen, _handleGen))
                            _buildFailed = true;
                    }

                    _log.Error(ex, "Failed to build the CJK font atlas.");
                }
            }

            List<IFontHandle>? toDispose = null;
            var retry = false;
            var anyLoadError = false;

            lock (_buildGate)
            {
                if (!_disposed && !buildThrew)
                {
                    if (overlayHandle is not null && overlayGen == _handleGen && overlayHandle.LoadException is { } overlayEx)
                    {
                        anyLoadError = true;
                        _log.Error(overlayEx, "Failed to build the CJK font atlas.");
                    }

                    if (uiHandle is not null && uiGen == _uiGen && uiHandle.LoadException is { } uiEx)
                    {
                        anyLoadError = true;
                        _log.Error(uiEx, "Failed to build the CJK font atlas.");
                    }

                    if (cjkHandle is not null && cjkGen == _cjkUiGen && cjkHandle.LoadException is { } cjkEx)
                    {
                        anyLoadError = true;
                        _log.Error(cjkEx, "Failed to build the CJK font atlas.");
                    }
                }

                if (_retiredHandles.Count > 0)
                {
                    toDispose = [.. _retiredHandles];
                    _retiredHandles.Clear();
                }

                if (_rebuildRequested && !_disposed)
                {
                    _rebuildRequested = false;
                    retry = true;
                }
                else
                {
                    _buildInFlight = false;
                }
            }

            if (toDispose is not null)
            {
                foreach (var retired in toDispose)
                    retired.Dispose();
            }

            if (!_disposed && !buildThrew && !anyLoadError)
                _log.Debug("Built the CJK font atlas.");

            if (!retry)
                return;
        }

        lock (_buildGate)
            _buildInFlight = false;
    }

    private enum SlotKind
    {
        Overlay,
        Ui,
        CjkUi,
    }

    private static string? ResolveFontPath(Configuration configuration, bool traditional, out bool isSystemFont)
    {
        isSystemFont = false;

        var custom = configuration.CustomFontPath;
        if (!string.IsNullOrWhiteSpace(custom) && File.Exists(custom))
            return custom;

        var fontsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        if (string.IsNullOrEmpty(fontsDirectory))
            fontsDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts");

        if (FindFont(fontsDirectory, traditional ? TraditionalFontCandidates : SimplifiedFontCandidates) is { } path)
        {
            isSystemFont = true;
            return path;
        }

        // Last resort: use the other script's font rather than rendering tofu.
        if (FindFont(fontsDirectory, traditional ? SimplifiedFontCandidates : TraditionalFontCandidates) is { } other)
        {
            isSystemFont = true;
            return other;
        }

        return null;
    }

    private static string? FindFont(string directory, string[] candidates)
    {
        foreach (var candidate in candidates)
        {
            var path = Path.Combine(directory, candidate);
            if (File.Exists(path))
                return path;
        }

        return null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Task activeBuild;
        lock (_buildGate)
            activeBuild = _activeBuildTask;

        if (!activeBuild.IsCompleted)
        {
            try
            {
                activeBuild.Wait(TimeSpan.FromSeconds(2));
            }
            catch
            {
            }
        }

        List<IFontHandle> toDispose = [];
        lock (_buildGate)
        {
            if (_handle is not null)
            {
                toDispose.Add(_handle);
                _handle = null;
            }

            if (_uiHandle is not null)
            {
                toDispose.Add(_uiHandle);
                _uiHandle = null;
            }

            if (_cjkUiHandle is not null)
            {
                toDispose.Add(_cjkUiHandle);
                _cjkUiHandle = null;
            }

            if (_retiredHandles.Count > 0)
            {
                toDispose.AddRange(_retiredHandles);
                _retiredHandles.Clear();
            }
        }

        _uiPath = null;
        _cjkUiPath = null;
        foreach (var handle in toDispose)
            handle.Dispose();

        _atlas.Dispose();
    }
}
