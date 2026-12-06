using Action = System.Action;

namespace Sinophone.UI;

/// <summary>
/// Shared palette and ImGui layout primitives for Sinophone's settings and setup windows.
/// </summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
internal static class UiTheme
{
    public static readonly Vector4 SectionColor = new(1f, 0.82f, 0.38f, 1f);
    public static readonly Vector4 ErrorColor = new(1f, 0.45f, 0.45f, 1f);
    public static readonly Vector4 WarningColor = new(1f, 0.72f, 0.35f, 1f);
    public static readonly Vector4 ActiveGreenColor = new(0.36f, 0.84f, 0.48f, 1f);
    public static readonly Vector4 MutedTextColor = new(0.65f, 0.67f, 0.72f, 1f);
    public static readonly Vector4 CardHeaderBg = new(0.16f, 0.18f, 0.23f, 0.92f);
    public static readonly Vector4 CardBodyBg = new(0.11f, 0.12f, 0.15f, 0.60f);
    public static readonly Vector4 SidebarNavActiveBg = new(0.24f, 0.42f, 0.64f, 0.65f);
    public static readonly Vector4 AccentButtonBg = new(0.24f, 0.48f, 0.74f, 0.90f);
    public static readonly Vector4 AccentButtonHoverBg = new(0.30f, 0.56f, 0.84f, 0.95f);

    public const float SidebarWidth = 194f;

    public static void DrawCard(
        FontManager fontManager,
        string id,
        string title,
        Action drawBody,
        FontAwesomeIcon? icon = null)
    {
        if (!ImGui.BeginTable($"###card_{id}", 1,
                ImGuiTableFlags.BordersOuter | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.PadOuterX))
        {
            return;
        }

        ImGui.TableNextRow();
        ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(CardHeaderBg));
        ImGui.TableNextColumn();

        if (icon is { } cardIcon)
        {
            using (fontManager.IconFixedHandle.Push())
            {
                ImGui.TextColored(SectionColor, cardIcon.ToIconString());
            }

            ImGui.SameLine(0f, 8f);
        }

        ImGui.TextColored(SectionColor, title);

        ImGui.TableNextRow();
        ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(CardBodyBg));
        ImGui.TableNextColumn();
        drawBody();

        ImGui.EndTable();
    }

    public static void DrawStatusPill(Vector4 color, string label)
    {
        var drawList = ImGui.GetWindowDrawList();
        var cursor = ImGui.GetCursorScreenPos();
        var radius = 4.5f;
        var center = new Vector2(cursor.X + radius, cursor.Y + ImGui.GetTextLineHeight() * 0.5f);
        drawList.AddCircleFilled(center, radius, ImGui.GetColorU32(color));

        ImGui.Dummy(new Vector2(radius * 2f + 2f, ImGui.GetTextLineHeight()));
        ImGui.SameLine(0f, 4f);
        ImGui.TextColored(color, label);
    }

    public static void DrawAlertBanner(
        FontManager fontManager,
        Vector4 color,
        FontAwesomeIcon icon,
        string message)
    {
        var bg = new Vector4(color.X, color.Y, color.Z, 0.12f);
        if (!ImGui.BeginTable($"###banner_{message.GetHashCode()}", 1,
                ImGuiTableFlags.BordersOuter | ImGuiTableFlags.PadOuterX))
        {
            return;
        }

        ImGui.TableNextRow();
        ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(bg));
        ImGui.TableNextColumn();

        using (fontManager.IconFixedHandle.Push())
        {
            ImGui.TextColored(color, icon.ToIconString());
        }

        ImGui.SameLine(0f, 8f);
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextWrapped(message);
        ImGui.PopStyleColor();

        ImGui.EndTable();
    }

    public static bool DrawAccentButton(string label, Vector2 size = default)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, AccentButtonBg);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, AccentButtonHoverBg);
        try
        {
            return ImGui.Button(label, size);
        }
        finally
        {
            ImGui.PopStyleColor(2);
        }
    }

    public static bool DrawSidebarNavItem(
        FontManager fontManager,
        string id,
        FontAwesomeIcon icon,
        string label,
        bool selected,
        Vector4? iconColorOverride = null)
    {
        var startPos = ImGui.GetCursorScreenPos();
        var rowHeight = ImGui.GetFrameHeight() + 2f;

        if (selected)
            ImGui.PushStyleColor(ImGuiCol.Header, SidebarNavActiveBg);

        var clicked = ImGui.Selectable($"###{id}", selected, ImGuiSelectableFlags.None,
            new Vector2(0f, rowHeight));
        if (selected)
            ImGui.PopStyleColor();

        var rectMin = ImGui.GetItemRectMin();
        var rectMax = ImGui.GetItemRectMax();
        var nextCursor = ImGui.GetCursorScreenPos();

        using (fontManager.IconFixedHandle.Push())
        {
            var iconY = rectMin.Y + (rectMax.Y - rectMin.Y - ImGui.GetTextLineHeight()) * 0.5f;
            ImGui.SetCursorScreenPos(new Vector2(startPos.X + 4f, iconY));
            ImGui.TextColored(iconColorOverride ?? (selected ? SectionColor : MutedTextColor), icon.ToIconString());
        }

        var labelY = rectMin.Y + (rectMax.Y - rectMin.Y - ImGui.GetTextLineHeight()) * 0.5f;
        ImGui.SetCursorScreenPos(new Vector2(startPos.X + 30f, labelY));
        ImGui.TextUnformatted(label);

        ImGui.SetCursorScreenPos(nextCursor);
        return clicked;
    }
}
