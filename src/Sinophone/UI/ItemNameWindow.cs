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
    private bool _hasContent;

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
        _chineseName = chineseName;
        _englishName = englishName;
        _hasContent = !string.IsNullOrWhiteSpace(chineseName);
    }

    public void Hide()
    {
        _hasContent = false;
        _chineseName = string.Empty;
        _englishName = string.Empty;
    }

    public override bool DrawConditions()
        => _hasContent && _configuration.Enabled && NativeUiPolicy.IsOverlay(_configuration, TranslationSurface.Items);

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

        var size = MeasureSize();
        Size = size;
        SizeCondition = ImGuiCond.Always;

        // Sit above the cursor: the game draws the item tooltip below it, so this
        // does not cover the tooltip. Keep the window on screen near an edge.
        var scale = ImGuiHelpers.GlobalScale;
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
            ImGui.TextUnformatted(EnglishText);
            ImGui.PopStyleColor();
        }
    }

    private bool ShowEnglish
        => _configuration.SurfaceSettingsFor(TranslationSurface.Items).ShowEnglish && !string.IsNullOrWhiteSpace(_englishName);

    private string EnglishText => $"({_englishName})";

    private Vector2 MeasureSize()
    {
        var fontHandle = _fontManager.Handle;
        using var font = fontHandle?.Push();

        var style = ImGui.GetStyle();
        var chineseSize = ImGui.CalcTextSize(_chineseName, false, -1f);
        var width = chineseSize.X;
        var height = chineseSize.Y;

        if (ShowEnglish)
        {
            var englishSize = ImGui.CalcTextSize(EnglishText, false, -1f);
            width += style.ItemInnerSpacing.X + englishSize.X;
            height = MathF.Max(height, englishSize.Y);
        }

        return new Vector2(
            width + style.WindowPadding.X * 2f,
            height + style.WindowPadding.Y * 2f);
    }
}
