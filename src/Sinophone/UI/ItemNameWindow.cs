using Sinophone.NativeUi;
using Sinophone.Display;
namespace Sinophone.UI;

/// <summary>
/// Small window that shows the Chinese name of the hovered item next to the
/// mouse cursor. The game cannot draw the characters, so this uses the same
/// font atlas as the dialogue overlay.
/// </summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed class ItemNameWindow : Window
{
    /// <summary>Distance from the cursor to the window, in unscaled pixels.</summary>
    private const float CursorOffset = 18f;

    private readonly Configuration _configuration;
    private readonly FontManager _fontManager;

    private string _chineseName = string.Empty;
    private string _englishName = string.Empty;
    private string _englishDisplay = string.Empty;
    private bool _hasContent;

    private Vector2 _cachedSize;
    private IFontHandle? _cachedFontHandle;
    private bool _cachedShowEnglish;
    private float _cachedScale = -1f;
    private bool _sizeDirty = true;

    public ItemNameWindow(Configuration configuration, FontManager fontManager)
        : base("Sinophone Item###SinophoneItemName", ImGuiWindowFlags.NoTitleBar)
    {
        _configuration = configuration;
        _fontManager = fontManager;

        IsOpen = true;
        RespectCloseHotkey = false;
        ShowCloseButton = false;
        AllowPinning = false;
        DisableWindowSounds = true;
        AllowClickthrough = true;
        BgAlpha = configuration.GetItemNameOpacity();
    }

    public void SetName(string chineseName, string englishName)
    {
        if (string.Equals(_chineseName, chineseName, StringComparison.Ordinal)
            && string.Equals(_englishName, englishName, StringComparison.Ordinal))
        {
            return;
        }

        _chineseName = chineseName;
        _englishName = englishName;
        _englishDisplay = string.IsNullOrWhiteSpace(englishName) ? string.Empty : $"({englishName})";
        _hasContent = !string.IsNullOrWhiteSpace(chineseName);
        _sizeDirty = true;
    }

    public void Hide()
    {
        _hasContent = false;
        _chineseName = string.Empty;
        _englishName = string.Empty;
        _englishDisplay = string.Empty;
        _sizeDirty = true;
    }

    public override bool DrawConditions()
        => _hasContent
           && _configuration.Enabled
           && _fontManager.IsReady
           && NativeUiPolicy.IsOverlay(_configuration, TranslationSurface.Items);

    public override void PreDraw()
    {
        base.PreDraw();

        Flags = ImGuiWindowFlags.NoTitleBar
                | ImGuiWindowFlags.NoResize
                | ImGuiWindowFlags.NoMove
                | ImGuiWindowFlags.NoScrollbar
                | ImGuiWindowFlags.NoScrollWithMouse
                | ImGuiWindowFlags.NoCollapse
                | ImGuiWindowFlags.NoSavedSettings
                | ImGuiWindowFlags.NoBringToFrontOnFocus
                | ImGuiWindowFlags.NoNavFocus
                | ImGuiWindowFlags.NoFocusOnAppearing;

        AllowClickthrough = true;
        BgAlpha = _configuration.GetItemNameOpacity();

        var scale = ImGuiHelpers.GlobalScale;
        var size = MeasureSize(scale);
        Size = size;
        SizeCondition = ImGuiCond.Always;

        // Sit above the cursor: the game draws the item tooltip below it, so this
        // does not cover the tooltip. Keep the window on screen near an edge.
        var viewport = ImGuiHelpers.MainViewport;
        var mouse = ImGui.GetMousePos();
        var x = MathF.Min(mouse.X + CursorOffset * scale, viewport.Pos.X + viewport.Size.X - size.X);
        var y = MathF.Max(mouse.Y - size.Y - CursorOffset * scale, viewport.Pos.Y);

        Position = new Vector2(x, y);
        PositionCondition = ImGuiCond.Always;
    }

    public override void Draw()
    {
        var fontHandle = _fontManager.Handle;
        using var font = fontHandle?.Push();

        ImGui.PushStyleColor(ImGuiCol.Text, _configuration.GetItemNameColor());
        ImGui.TextUnformatted(_chineseName);
        ImGui.PopStyleColor();

        // One line, the same shape as a nameplate: the English name follows the
        // Chinese name in brackets.
        if (ShowEnglish)
        {
            ImGui.SameLine(0f, ImGui.GetStyle().ItemInnerSpacing.X);
            ImGui.PushStyleColor(ImGuiCol.Text, _configuration.GetItemNameOriginalColor());
            ImGui.TextUnformatted(_englishDisplay);
            ImGui.PopStyleColor();
        }
    }

    private bool ShowEnglish
        => _configuration.SurfaceSettingsFor(TranslationSurface.Items).ShowEnglish && _englishDisplay.Length > 0;

    private Vector2 MeasureSize(float scale)
    {
        var fontHandle = _fontManager.Handle;
        var showEnglish = ShowEnglish;
        if (!_sizeDirty
            && ReferenceEquals(_cachedFontHandle, fontHandle)
            && _cachedShowEnglish == showEnglish
            && MathF.Abs(_cachedScale - scale) < 0.001f)
        {
            return _cachedSize;
        }

        using var font = fontHandle?.Push();

        var style = ImGui.GetStyle();
        var chineseSize = ImGui.CalcTextSize(_chineseName, false, -1f);
        var width = chineseSize.X;
        var height = chineseSize.Y;

        if (showEnglish)
        {
            var englishSize = ImGui.CalcTextSize(_englishDisplay, false, -1f);
            width += style.ItemInnerSpacing.X + englishSize.X;
            height = MathF.Max(height, englishSize.Y);
        }

        _cachedSize = new Vector2(
            width + style.WindowPadding.X * 2f,
            height + style.WindowPadding.Y * 2f);
        _cachedFontHandle = fontHandle;
        _cachedShowEnglish = showEnglish;
        _cachedScale = scale;
        _sizeDirty = false;
        return _cachedSize;
    }
}
