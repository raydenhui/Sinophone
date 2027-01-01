namespace Sinophone.UI;

/// <summary>
/// An axis-aligned rectangle in viewport-local pixel coordinates.
/// </summary>
public readonly record struct QuickToggleRect(float MinX, float MinY, float MaxX, float MaxY)
{
    public float Width => MaxX - MinX;

    public float Height => MaxY - MinY;

    public bool IsValid => MaxX > MinX && MaxY > MinY;

    public bool Intersects(in QuickToggleRect other)
        => MinX < other.MaxX && MaxX > other.MinX && MinY < other.MaxY && MaxY > other.MinY;
}

/// <summary>
/// A quick-toggle button's viewport-local position and whether it had to flip inside the window.
/// Coordinates are viewport-local (0..viewportWidth, 0..viewportHeight) so Dalamud's
/// ForceMainWindow offset does not add MainViewport.Pos a second time.
/// </summary>
public readonly record struct QuickTogglePlacement(float X, float Y, bool FlippedInside)
{
    public QuickToggleRect ToRect(float width, float height) => new(X, Y, X + width, Y + height);
}

/// <summary>
/// Pure geometry helpers that map game addon bounds to viewport-local coordinates, place a
/// quick-toggle button at a window corner, and check whether higher-layer windows cover it.
/// </summary>
public static class QuickToggleAnchorLayout
{
    public const float DefaultEdgeGap = 2f;
    public const float DefaultViewportMargin = 4f;

    // Insets used when flipping inside a corner so the button clears FFXIV's window chrome:
    // the resize grip (bottom-right), close X button (top-right), and title bar (top-left).
    private const float InsideEdgeInset = 6f;
    private const float InsideBottomRightResizeInset = 22f;
    private const float InsideTopRightCloseInset = 38f;
    private const float InsideTopLeftTitleInset = 28f;
    private const float MinAddonScale = 0.1f;

    /// <summary>
    /// Scales a game-space bounds rectangle into viewport-local pixel coordinates.
    /// Falls back to a 1:1 scale on an axis when either screen or viewport size is non-positive.
    /// </summary>
    public static QuickToggleRect ConvertGameBoundsToViewportLocal(
        float pos1X,
        float pos1Y,
        float pos2X,
        float pos2Y,
        float gameScreenWidth,
        float gameScreenHeight,
        float viewportWidth,
        float viewportHeight)
    {
        var scaleX = gameScreenWidth > 0f && viewportWidth > 0f ? viewportWidth / gameScreenWidth : 1f;
        var scaleY = gameScreenHeight > 0f && viewportHeight > 0f ? viewportHeight / gameScreenHeight : 1f;
        return new QuickToggleRect(pos1X * scaleX, pos1Y * scaleY, pos2X * scaleX, pos2Y * scaleY);
    }

    /// <summary>
    /// Places a quick-toggle button flush outside the chosen corner of <paramref name="windowRect"/>,
    /// flipping inside the corner when the outside position overflows the viewport vertically, and
    /// clamps the result inside the viewport margin.
    /// </summary>
    public static QuickTogglePlacement ComputePosition(
        in QuickToggleRect windowRect,
        float buttonWidth,
        float buttonHeight,
        QuickToggleCorner corner,
        float addonScale,
        float viewportWidth,
        float viewportHeight,
        float edgeGap = DefaultEdgeGap,
        float viewportMargin = DefaultViewportMargin)
    {
        var scale = addonScale > MinAddonScale ? addonScale : 1f;
        float x;
        float y;
        var flippedInside = false;

        switch (corner)
        {
            case QuickToggleCorner.BottomLeft:
                x = windowRect.MinX;
                y = windowRect.MaxY + edgeGap;
                if (y + buttonHeight > viewportHeight - viewportMargin)
                {
                    x = windowRect.MinX + InsideEdgeInset * scale;
                    y = windowRect.MaxY - buttonHeight - InsideEdgeInset * scale;
                    flippedInside = true;
                }

                break;

            case QuickToggleCorner.TopRight:
                x = windowRect.MaxX - buttonWidth;
                y = windowRect.MinY - buttonHeight - edgeGap;
                if (y < viewportMargin)
                {
                    x = windowRect.MaxX - buttonWidth - InsideTopRightCloseInset * scale;
                    y = windowRect.MinY + InsideEdgeInset * scale;
                    flippedInside = true;
                }

                break;

            case QuickToggleCorner.TopLeft:
                x = windowRect.MinX;
                y = windowRect.MinY - buttonHeight - edgeGap;
                if (y < viewportMargin)
                {
                    x = windowRect.MinX + InsideEdgeInset * scale;
                    y = windowRect.MinY + InsideTopLeftTitleInset * scale;
                    flippedInside = true;
                }

                break;

            case QuickToggleCorner.BottomRight:
            default:
                x = windowRect.MaxX - buttonWidth;
                y = windowRect.MaxY + edgeGap;
                if (y + buttonHeight > viewportHeight - viewportMargin)
                {
                    x = windowRect.MaxX - buttonWidth - InsideBottomRightResizeInset * scale;
                    y = windowRect.MaxY - buttonHeight - InsideEdgeInset * scale;
                    flippedInside = true;
                }

                break;
        }

        var maxX = Math.Max(viewportMargin, viewportWidth - buttonWidth - viewportMargin);
        var maxY = Math.Max(viewportMargin, viewportHeight - buttonHeight - viewportMargin);
        x = Math.Clamp(x, viewportMargin, maxX);
        y = Math.Clamp(y, viewportMargin, maxY);

        return new QuickTogglePlacement(x, y, flippedInside);
    }

    /// <summary>
    /// Returns true when any valid rectangle in <paramref name="occluders"/> overlaps
    /// <paramref name="buttonRect"/>.
    /// </summary>
    public static bool IsOccluded(in QuickToggleRect buttonRect, ReadOnlySpan<QuickToggleRect> occluders)
    {
        if (!buttonRect.IsValid)
            return false;

        foreach (ref readonly var occluder in occluders)
        {
            if (occluder.IsValid && buttonRect.Intersects(in occluder))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Returns true when <paramref name="rect"/> covers nearly the entire viewport (at least 95% of
    /// both width and height), such as transparent screen-wide HUD or filter containers that should
    /// not occlude window-attached quick-toggle buttons.
    /// </summary>
    public static bool IsFullscreenOverlay(in QuickToggleRect rect, float viewportWidth, float viewportHeight)
        => rect.IsValid
           && viewportWidth > 0f
           && viewportHeight > 0f
           && rect.Width >= viewportWidth * 0.95f
           && rect.Height >= viewportHeight * 0.95f;

    /// <summary>
    /// Orders candidates from highest window Z-order to lowest so topmost windows win the pool
    /// slots first when more candidates are visible than slots exist.
    /// </summary>
    public static int CompareZOrderDescending(byte depthA, ushort drawOrderA, byte depthB, ushort drawOrderB)
    {
        if (depthA != depthB)
            return depthB.CompareTo(depthA);

        return drawOrderB.CompareTo(drawOrderA);
    }
}
