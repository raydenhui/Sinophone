using Sinophone.Handlers;

namespace Sinophone.Tests;

public class DrawNodeWrapPolicyTests
{
    [Fact]
    public void ComputeWrapWidth_ExpandsShrunkActionDetailWidthToContainerBudget()
    {
        // ActionDetail Node 19: x=17 inside Node 17 (w=374), shrunk by FFXIV to 118px for short English.
        var wrapWidth = DrawNodeWrapPolicy.ComputeWrapWidth(
            originalWidth: 118,
            explicitFitWidth: 0,
            nodeX: 17f,
            parentWidth: 374f,
            rightSiblingX: float.MaxValue);

        Assert.Equal(340, wrapWidth);
    }

    [Fact]
    public void ComputeWrapWidth_RespectsExplicitWidthAndNeverShrinksBelowOriginal()
    {
        Assert.Equal(280, DrawNodeWrapPolicy.ComputeWrapWidth(118, 280, 17f, 374f, float.MaxValue));
        Assert.Equal(300, DrawNodeWrapPolicy.ComputeWrapWidth(300, 220, 17f, 374f, float.MaxValue));
        Assert.Equal(342, DrawNodeWrapPolicy.ComputeWrapWidth(342, 0, 17f, 374f, float.MaxValue));
    }

    [Fact]
    public void ComputeWrapWidth_RespectsBlockingRightSiblingWithGap()
    {
        var wrapWidth = DrawNodeWrapPolicy.ComputeWrapWidth(
            originalWidth: 118,
            explicitFitWidth: 0,
            nodeX: 17f,
            parentWidth: 374f,
            rightSiblingX: 250f);

        Assert.Equal(225, wrapWidth);
    }

    [Fact]
    public void ComputeWrapWidth_KeepsOriginalWhenParentIsMissingOrTooNarrow()
    {
        Assert.Equal(118, DrawNodeWrapPolicy.ComputeWrapWidth(118, 0, 17f, 0f, float.MaxValue));
        Assert.Equal(118, DrawNodeWrapPolicy.ComputeWrapWidth(118, 0, 17f, 130f, float.MaxValue));
    }

    [Fact]
    public void TryChooseWrapFit_KeepsOriginalFontSizeWhenTextFitsAtWrapWidth()
    {
        var ok = DrawNodeWrapPolicy.TryChooseWrapFit(
            originalFontSize: 12,
            originalLineSpacing: 14,
            maxHeight: 50,
            measureHeight: static (size, spacing) => (ushort)(3 * (spacing > 0 ? spacing : size)),
            out var fittedSize,
            out var fittedSpacing,
            out var fittedHeight);

        Assert.True(ok);
        Assert.Equal(12, fittedSize);
        Assert.Equal(14, fittedSpacing);
        Assert.Equal(42, fittedHeight);
    }

    [Fact]
    public void TryChooseWrapFit_TightensLineSpacingAtNativeFontSizeBeforeShrinkingFont()
    {
        var ok = DrawNodeWrapPolicy.TryChooseWrapFit(
            originalFontSize: 12,
            originalLineSpacing: 14,
            maxHeight: 50,
            measureHeight: static (_, spacing) => (ushort)(4 * spacing),
            out var fittedSize,
            out var fittedSpacing,
            out var fittedHeight);

        Assert.True(ok);
        Assert.Equal(12, fittedSize);
        Assert.Equal(12, fittedSpacing);
        Assert.Equal(48, fittedHeight);
    }

    [Fact]
    public void TryChooseWrapFit_StepsFontSizeDownOnlyWhenFullSizeOverflows()
    {
        var ok = DrawNodeWrapPolicy.TryChooseWrapFit(
            originalFontSize: 12,
            originalLineSpacing: 14,
            maxHeight: 44,
            measureHeight: static (size, spacing) => (ushort)(size * 2 + spacing * 2),
            out var fittedSize,
            out var fittedSpacing,
            out var fittedHeight);

        // At 12/12 -> 48 (> 44). At 11 -> round(14 * 11 / 12) = 13 -> 22 + 26 = 48 (> 44).
        // At 10 -> max(12, round(14 * 10 / 12)) = 12 -> 20 + 24 = 44 (<= 44).
        Assert.True(ok);
        Assert.Equal(10, fittedSize);
        Assert.Equal(12, fittedSpacing);
        Assert.Equal(44, fittedHeight);
    }

    [Fact]
    public void TryChooseWrapFit_ReturnsFalseAndRestoresOriginalsWhenMinimumOverflows()
    {
        var ok = DrawNodeWrapPolicy.TryChooseWrapFit(
            originalFontSize: 12,
            originalLineSpacing: 14,
            maxHeight: 30,
            measureHeight: static (size, spacing) => (ushort)(size + spacing * 3),
            out var fittedSize,
            out var fittedSpacing,
            out _);

        Assert.False(ok);
        Assert.Equal(12, fittedSize);
        Assert.Equal(14, fittedSpacing);
    }

    [Fact]
    public void TryChooseWrapFit_HandlesZeroFontSizeAndZeroLineSpacing()
    {
        var seen = new List<(byte Size, byte Spacing)>();
        var ok = DrawNodeWrapPolicy.TryChooseWrapFit(
            originalFontSize: 0,
            originalLineSpacing: 0,
            maxHeight: 22,
            measureHeight: (size, spacing) =>
            {
                seen.Add((size, spacing));
                return (ushort)(size * 2);
            },
            out var fittedSize,
            out var fittedSpacing,
            out var fittedHeight);

        Assert.True(ok);
        Assert.Equal(11, fittedSize);
        Assert.Equal(0, fittedSpacing);
        Assert.Equal(22, fittedHeight);
        Assert.Equal([(12, 0), (11, 0)], seen);
    }

    [Fact]
    public void SelectActionDetailDescriptionIndex_PicksNode19EvenWhenNode6Or29IsLonger()
    {
        ActionDetailNodeInfo[] nodes =
        [
            new(5, IsVisible: true, IsMultiLine: true, IsTitle: true, "Observe"),
            new(6, IsVisible: true, IsMultiLine: false, IsTitle: false, "DoH Ability \u0002\u0013[100099]\u0002\u0013"),
            new(19, IsVisible: true, IsMultiLine: true, IsTitle: false, "Do nothing for one step."),
            new(29, IsVisible: true, IsMultiLine: false, IsTitle: false, "CRP BSM ARM GSM LTW WVR ALC CUL"),
        ];

        var index = DrawNodeWrapPolicy.SelectActionDetailDescriptionIndex(nodes, IsMetadataLabel);

        Assert.Equal(2, index);
    }

    [Fact]
    public void SelectActionDetailDescriptionIndex_PicksShortDescriptionsUnder20CharsOnNode19()
    {
        ActionDetailNodeInfo[] nodes =
        [
            new(5, IsVisible: true, IsMultiLine: true, IsTitle: true, "Attack"),
            new(6, IsVisible: true, IsMultiLine: false, IsTitle: false, "Ability [7]"),
            new(19, IsVisible: true, IsMultiLine: true, IsTitle: false, "Attacks target."),
        ];

        var index = DrawNodeWrapPolicy.SelectActionDetailDescriptionIndex(nodes, IsMetadataLabel);

        Assert.Equal(2, index);
    }

    [Fact]
    public void SelectActionDetailDescriptionIndex_MixedModeBilingualTitleDoesNotBeatNode19OrMultiLineFallback()
    {
        ActionDetailNodeInfo[] nodesWith19 =
        [
            new(5, IsVisible: true, IsMultiLine: true, IsTitle: false, "製作 (Basic Synthesis) [Extra Long Plugin Title]"),
            new(6, IsVisible: true, IsMultiLine: false, IsTitle: false, "DoH Ability [100090]"),
            new(19, IsVisible: true, IsMultiLine: true, IsTitle: false, "Increases progress."),
        ];

        Assert.Equal(2, DrawNodeWrapPolicy.SelectActionDetailDescriptionIndex(nodesWith19, IsMetadataLabel));

        ActionDetailNodeInfo[] fallbackWithout19 =
        [
            new(5, IsVisible: true, IsMultiLine: true, IsTitle: false, "製作 (Basic Synthesis) [Extra Long Plugin Title]"),
            new(6, IsVisible: true, IsMultiLine: false, IsTitle: false, "DoH Ability [100090]"),
            new(29, IsVisible: true, IsMultiLine: false, IsTitle: false, "CRP BSM ARM GSM LTW WVR ALC CUL"),
            new(99, IsVisible: true, IsMultiLine: true, IsTitle: false, "Increases progress."),
        ];

        Assert.Equal(3, DrawNodeWrapPolicy.SelectActionDetailDescriptionIndex(fallbackWithout19, IsMetadataLabel));
    }

    [Fact]
    public void ShouldResizeOnStyleRestore_SkipsResizeWhenOnlyTextFlagsChangedOrSkipResizeIsSet()
    {
        Assert.False(DrawNodeWrapPolicy.ShouldResizeOnStyleRestore(fontSizeRestored: false, lineSpacingRestored: false, skipResize: false));
        Assert.False(DrawNodeWrapPolicy.ShouldResizeOnStyleRestore(fontSizeRestored: true, lineSpacingRestored: false, skipResize: true));
        Assert.False(DrawNodeWrapPolicy.ShouldResizeOnStyleRestore(fontSizeRestored: false, lineSpacingRestored: true, skipResize: true));
        Assert.True(DrawNodeWrapPolicy.ShouldResizeOnStyleRestore(fontSizeRestored: true, lineSpacingRestored: false, skipResize: false));
        Assert.True(DrawNodeWrapPolicy.ShouldResizeOnStyleRestore(fontSizeRestored: false, lineSpacingRestored: true, skipResize: false));
    }

    [Fact]
    public void MatchesActionTitle_MatchesExactSecondaryAndWrappedTitles()
    {
        Assert.True(DrawNodeWrapPolicy.MatchesActionTitle("Basic Synthesis", "Basic Synthesis", null));
        Assert.True(DrawNodeWrapPolicy.MatchesActionTitle("observe", "Observe", null));
        Assert.True(DrawNodeWrapPolicy.MatchesActionTitle("Sprint", "Teleport", "Sprint"));
        Assert.True(DrawNodeWrapPolicy.MatchesActionTitle("Basic\nSynthesis", "Basic Synthesis", null));
        Assert.True(DrawNodeWrapPolicy.MatchesActionTitle("Basic\r\nSynthes\nis", "Basic Synthesis", null));
        Assert.True(DrawNodeWrapPolicy.MatchesActionTitle("Observ\ne", "Observe", null));
        Assert.False(DrawNodeWrapPolicy.MatchesActionTitle("Basic Touch", "Basic Synthesis", null));
        Assert.False(DrawNodeWrapPolicy.MatchesActionTitle("DoH Ability [100090]", "Basic Synthesis", null));
        Assert.False(DrawNodeWrapPolicy.MatchesActionTitle("", "Basic Synthesis", null));
        Assert.False(DrawNodeWrapPolicy.MatchesActionTitle("Basic Synthesis", null, null));
    }

    [Fact]
    public void TryRepairNarrowActionDetailTitleSize_RepairsShrunkNodeAndLeavesHealthyNodeAlone()
    {
        var repaired = DrawNodeWrapPolicy.TryRepairNarrowActionDetailTitleSize(
            currentWidth: 46,
            currentHeight: 48,
            nodeX: 64f,
            parentWidth: 376f,
            out var repairedWidth,
            out var repairedHeight);

        Assert.True(repaired);
        Assert.Equal(306, repairedWidth);
        Assert.Equal(30, repairedHeight);

        var untouched = DrawNodeWrapPolicy.TryRepairNarrowActionDetailTitleSize(
            currentWidth: 306,
            currentHeight: 30,
            nodeX: 64f,
            parentWidth: 376f,
            out var untouchedWidth,
            out var untouchedHeight);

        Assert.False(untouched);
        Assert.Equal(306, untouchedWidth);
        Assert.Equal(30, untouchedHeight);
    }

    private static bool IsMetadataLabel(string trimmed)
        => trimmed.StartsWith("Cast", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("Recast", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("Range", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("Radius", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("Acquired", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("Affinity", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("MP Cost", StringComparison.OrdinalIgnoreCase);
}
