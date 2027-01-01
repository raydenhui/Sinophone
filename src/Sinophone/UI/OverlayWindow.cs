namespace Sinophone.UI;

/// <summary>
/// Renders the Chinese translation above the game's Talk dialog. The game's own
/// dialog cannot display CJK glyphs, so translated text is drawn in an ImGui window
/// positioned over the bottom of the screen.
/// </summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed class OverlayWindow : Window
{
    private readonly Configuration _configuration;
    private readonly FontManager _fontManager;
    private readonly List<TextBlock> _blocks = new(4);

    private bool _hasContent;
    private bool _isSubtitle;
    private bool _applyPosition;
    private bool _positionInitialized;
    private float _lastHeight;
    private Vector2 _lastWindowPos;
    private bool _hasLastWindowPos;
    private DateTime? _previewExpiresAtUtc;
    private float _cachedHeight;
    private float _cachedHeightWidth = -1f;
    private IFontHandle? _cachedHeightFont;
    private bool _cachedHeightFontAvailable;
    private bool _heightDirty = true;

    public OverlayWindow(Configuration configuration, FontManager fontManager)
        : base("Sinophone Overlay###SinophoneOverlay", ImGuiWindowFlags.NoTitleBar)
    {
        _configuration = configuration;
        _fontManager = fontManager;

        IsOpen = true;
        RespectCloseHotkey = false;
        ShowCloseButton = false;
        AllowPinning = false;
        DisableWindowSounds = true;
        var clickthrough = ShouldBeClickthrough(
            configuration.Clickthrough,
            isSubtitle: false,
            configuration.LockOverlay);
        AllowClickthrough = clickthrough;
        IsClickthrough = clickthrough;
        BgAlpha = configuration.GetTalkOpacity();
    }

    /// <summary>
    /// Click-through stays active for subtitles and locked overlays, and yields when the user
    /// unlocks the Talk overlay so it can be dragged to a new spot.
    /// </summary>
    internal static bool ShouldBeClickthrough(bool clickthrough, bool isSubtitle, bool lockOverlay)
        => clickthrough && (isSubtitle || lockOverlay);

    internal static Vector2 ClampPositionToViewport(
        Vector2 position,
        Vector2 windowSize,
        Vector2 viewportPos,
        Vector2 viewportSize)
    {
        var maxX = MathF.Max(viewportPos.X, viewportPos.X + viewportSize.X - windowSize.X);
        var maxY = MathF.Max(viewportPos.Y, viewportPos.Y + viewportSize.Y - windowSize.Y);
        return new Vector2(
            Math.Clamp(position.X, viewportPos.X, maxX),
            Math.Clamp(position.Y, viewportPos.Y, maxY));
    }

    internal static float ComputeBottomAnchoredY(
        float currentY,
        float previousHeight,
        float nextHeight,
        float viewportTopY,
        float viewportHeight)
    {
        var nextY = currentY - (nextHeight - previousHeight);
        var maxY = MathF.Max(viewportTopY, viewportTopY + viewportHeight - nextHeight);
        return Math.Clamp(nextY, viewportTopY, maxY);
    }

    public bool IsShowing => _hasContent;

    public void SetContent(
        string chineseText,
        string originalText,
        string chineseName,
        bool isSubtitle)
    {
        _previewExpiresAtUtc = null;
        SetContentCore(chineseText, originalText, chineseName, isSubtitle);
    }

    /// <summary>Shows a preview line that hides automatically after <paramref name="duration"/>.</summary>
    public void ShowPreview(
        string chineseText,
        string originalText,
        string chineseName,
        bool isSubtitle,
        TimeSpan duration)
    {
        SetContentCore(chineseText, originalText, chineseName, isSubtitle);
        _previewExpiresAtUtc = _hasContent ? DateTime.UtcNow + duration : null;
    }

    private void SetContentCore(
        string chineseText,
        string originalText,
        string chineseName,
        bool isSubtitle)
    {
        _blocks.Clear();

        if (_configuration.ShowSpeakerName && !string.IsNullOrWhiteSpace(chineseName))
            _blocks.Add(new TextBlock(chineseName.Trim(), TextKind.SpeakerName));

        if (!string.IsNullOrWhiteSpace(chineseText))
        {
            _blocks.Add(new TextBlock(chineseText, TextKind.Translation));
        }
        else if (!string.IsNullOrWhiteSpace(originalText))
        {
            // No translation: show the English line only when the user asked to
            // keep untranslated lines visible.
            _blocks.Add(new TextBlock(originalText, TextKind.Original));
        }

        _hasContent = _blocks.Count > 0;
        if (_isSubtitle != isSubtitle)
        {
            _lastHeight = 0f;
            _hasLastWindowPos = false;
            _isSubtitle = isSubtitle;
        }

        // Only snap to the computed position the first time the overlay appears or while
        // the user asked to lock it. Subtitles always use their fixed bottom-anchored spot.
        _applyPosition = _hasContent && (_isSubtitle || _configuration.LockOverlay || !_positionInitialized);
        _heightDirty = true;
    }

    public void Hide()
    {
        _hasContent = false;
        _applyPosition = false;
        _lastHeight = 0f;
        _hasLastWindowPos = false;
        _previewExpiresAtUtc = null;
        _blocks.Clear();
        _heightDirty = true;
    }

    public override bool DrawConditions()
    {
        if (!_hasContent || !_configuration.Enabled || !_fontManager.IsReady)
            return false;

        if (_previewExpiresAtUtc is { } expiresAt && DateTime.UtcNow >= expiresAt)
        {
            Hide();
            return false;
        }

        return true;
    }

    public override void PreDraw()
    {
        base.PreDraw();

        var flags = ImGuiWindowFlags.NoTitleBar
                    | ImGuiWindowFlags.NoResize
                    | ImGuiWindowFlags.NoScrollbar
                    | ImGuiWindowFlags.NoScrollWithMouse
                    | ImGuiWindowFlags.NoCollapse
                    | ImGuiWindowFlags.NoSavedSettings
                    | ImGuiWindowFlags.NoBringToFrontOnFocus
                    | ImGuiWindowFlags.NoNavFocus
                    | ImGuiWindowFlags.NoFocusOnAppearing;

        if (_isSubtitle || _configuration.LockOverlay)
            flags |= ImGuiWindowFlags.NoMove;

        var effectiveClickthrough = ShouldBeClickthrough(
            _configuration.Clickthrough,
            _isSubtitle,
            _configuration.LockOverlay);
        if (effectiveClickthrough)
            flags |= ImGuiWindowFlags.NoInputs;

        Flags = flags;
        AllowClickthrough = effectiveClickthrough;
        IsClickthrough = effectiveClickthrough;
        BgAlpha = _configuration.GetTalkOpacity();

        var scale = ImGuiHelpers.GlobalScale;
        var configuredWidth = _isSubtitle ? _configuration.SubtitleOverlayWidth : _configuration.OverlayWidth;
        var width = MathF.Max(240f * scale, configuredWidth * scale);
        var height = MeasureHeight(width);

        // Leave Window.Size null so WindowSystem does not multiply already-scaled pixels by GlobalScale again.
        Size = null;
        ImGui.SetNextWindowSize(new Vector2(width, height), ImGuiCond.Always);

        var viewport = ImGuiHelpers.MainViewport;
        var windowSize = new Vector2(width, height);

        if (_isSubtitle || _configuration.LockOverlay || _applyPosition)
        {
            var offsetX = _isSubtitle ? _configuration.SubtitleOverlayOffsetX : _configuration.OverlayOffsetX;
            var offsetBottom = _isSubtitle ? _configuration.SubtitleOffsetFromBottom : _configuration.OffsetFromBottom;
            var x = viewport.Pos.X + (viewport.Size.X - width) * 0.5f + offsetX * scale;
            var y = viewport.Pos.Y + viewport.Size.Y - offsetBottom * scale - height;

            Position = ClampPositionToViewport(new Vector2(x, y), windowSize, viewport.Pos, viewport.Size);
            PositionCondition = ImGuiCond.Always;
            _applyPosition = false;
            if (!_isSubtitle)
                _positionInitialized = true;

            _lastHeight = height;
            _hasLastWindowPos = false;
        }
        else if (_configuration.AnchorOverlayBottom
                 && _hasLastWindowPos
                 && _lastHeight > 0f
                 && MathF.Abs(height - _lastHeight) > 0.5f)
        {
            var nextY = ComputeBottomAnchoredY(_lastWindowPos.Y, _lastHeight, height, viewport.Pos.Y, viewport.Size.Y);
            var nextPos = new Vector2(_lastWindowPos.X, nextY);
            Position = nextPos;
            PositionCondition = ImGuiCond.Always;
            _lastWindowPos = nextPos;
            _lastHeight = height;
        }
        else
        {
            // Dalamud keeps applying a non-null Position every frame. Clear it so the
            // window keeps the spot the user dragged it to.
            Position = null;
            _lastHeight = height;
        }
    }

    public override void Draw()
    {
        var fontHandle = _fontManager.Handle;
        using var font = fontHandle?.Push();

        for (var i = 0; i < _blocks.Count; i++)
        {
            var block = _blocks[i];

            ImGui.PushStyleColor(ImGuiCol.Text, ColorFor(block.Kind));
            ImGui.TextWrapped(block.Text);
            ImGui.PopStyleColor();
        }

        // Record final rendered position and height so PreDraw applies any bottom-anchor
        // delta before ImGui.Begin() on the next height change without a 1-frame jump.
        _lastWindowPos = ImGui.GetWindowPos();
        _hasLastWindowPos = true;
        _lastHeight = ImGui.GetWindowSize().Y;
    }

    private Vector4 ColorFor(TextKind kind)
        => kind switch
        {
            TextKind.SpeakerName => _configuration.GetTalkSpeakerNameColor(),
            TextKind.Original => _configuration.GetTalkOriginalTextColor(),
            _ => _configuration.GetTalkTranslatedTextColor(),
        };

    private float MeasureHeight(float width)
    {
        var fontHandle = _fontManager.Handle;
        var fontAvailable = fontHandle is { Available: true };
        if (!_heightDirty
            && MathF.Abs(_cachedHeightWidth - width) < 0.5f
            && ReferenceEquals(_cachedHeightFont, fontHandle)
            && _cachedHeightFontAvailable == fontAvailable)
        {
            return _cachedHeight;
        }

        using var font = fontHandle?.Push();

        var style = ImGui.GetStyle();
        var wrapWidth = MathF.Max(1f, width - style.WindowPadding.X * 2f);
        var height = style.WindowPadding.Y * 2f;

        for (var i = 0; i < _blocks.Count; i++)
        {
            height += ImGui.CalcTextSize(_blocks[i].Text, false, wrapWidth).Y;

            if (i < _blocks.Count - 1)
                height += style.ItemSpacing.Y;
        }

        _cachedHeight = height;
        _cachedHeightWidth = width;
        _cachedHeightFont = fontHandle;
        _cachedHeightFontAvailable = fontAvailable;
        _heightDirty = false;
        return height;
    }

    private enum TextKind
    {
        SpeakerName,
        Translation,
        Original,
    }

    private readonly record struct TextBlock(string Text, TextKind Kind);
}
