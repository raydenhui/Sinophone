using Sinophone.Native;
using Sinophone.NativeUi;

namespace Sinophone.Tests;

public class NativeUiPolicyTests
{
    [Fact]
    public void MasterSwitchGatesEveryComponent()
    {
        var configuration = new Configuration { Enabled = true, NativeUiEnabled = false };

        Assert.False(NativeUiPolicy.IsComponentEnabled(configuration, NativeComponent.Talk));
        Assert.Empty(NativeUiPolicy.EnabledRules(configuration));
    }

    [Fact]
    public void TalkOwnsDefaultTalkAndAddonBelongsToSelection()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            NativeTalk = true,
            NativeSelection = true,
            NativeNames = false,
            NativeItems = false,
            NativeActions = false,
            NativeMap = false,
            NativeBattleTalk = false,
            NativeChatBubbles = false,
            NativeMenus = false,
        };

        var sheets = NativeUiPolicy.EnabledRules(configuration).Select(rule => rule.Sheet).ToHashSet();

        Assert.Contains("DefaultTalk", sheets);
        Assert.DoesNotContain("NpcYell", sheets);
        Assert.Contains("Addon", sheets);
        Assert.DoesNotContain("Item", sheets);
    }

    [Fact]
    public void SharedSheetIsServedWhenEitherOwnerIsOn()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            NativeBattleTalk = false,
            NativeChatBubbles = true,
        };

        var rule = NativeUiPolicy.RuleFor("NpcYell");

        Assert.NotNull(rule);
        Assert.True(rule.IsEnabled(configuration));
    }

    [Fact]
    public void BilingualIsOnlyForShortNames()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            NativeNames = true,
            NativeBilingualNames = true,
            NativeTalk = true,
        };

        Assert.Equal(NativePageTextMode.Bilingual, NativeUiPolicy.RuleFor("ENpcResident")!.Mode(configuration));
        Assert.Equal(NativePageTextMode.Chinese, NativeUiPolicy.RuleFor("DefaultTalk")!.Mode(configuration));
    }

    [Fact]
    public void ClaimsNeedsTheHookToBeServing()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            NativeTalk = true,
        };

        NativeUiRuntime.Serving = false;
        Assert.False(NativeUiPolicy.Claims(configuration, NativeComponent.Talk));

        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.Talk]);
        try
        {
            Assert.True(NativeUiPolicy.Claims(configuration, NativeComponent.Talk));
        }
        finally
        {
            NativeUiRuntime.Serving = false;
            NativeUiRuntime.SetServed(null);
        }
    }

    [Fact]
    public void ClaimsIsFalseForAComponentWhosePageWasNotServed()
    {
        var configuration = new Configuration
        {
            Enabled = true,
            NativeUiEnabled = true,
            NativeTalk = true,
            NativeItems = true,
        };

        NativeUiRuntime.Serving = true;
        NativeUiRuntime.SetServed([NativeComponent.Talk]);
        try
        {
            Assert.True(NativeUiPolicy.Claims(configuration, NativeComponent.Talk));
            Assert.False(NativeUiPolicy.Claims(configuration, NativeComponent.Items));
        }
        finally
        {
            NativeUiRuntime.Serving = false;
            NativeUiRuntime.SetServed(null);
        }
    }

    [Fact]
    public void EveryComponentHasAPrimarySheet()
        => Assert.All(
            Enum.GetValues<NativeComponent>(),
            component => Assert.False(string.IsNullOrEmpty(NativeUiPolicy.PrimarySheet(component))));

    [Fact]
    public void FilterKeepsOnlyTheNamedColumns()
    {
        var sheet = NativeTestData.BuildPack(
            "Item",
            [0, 4],
            new Dictionary<uint, string[]> { [1] = ["药品", "A potion."] }).Sheets["Item"];

        var filtered = NativeSheetFilter.Filter(sheet, ["Column0"]);

        Assert.NotNull(filtered);
        Assert.Single(filtered.Columns);
        Assert.Equal(["药品"], filtered.Rows["1"]);
    }

    [Fact]
    public void FilterWithNoMatchingColumnReturnsNull()
    {
        var sheet = NativeTestData.BuildPack("Item", [0], new Dictionary<uint, string[]>()).Sheets["Item"];

        Assert.Null(NativeSheetFilter.Filter(sheet, ["Name"]));
    }

    [Fact]
    public void EveryRuleHasAtLeastOneComponent()
        => Assert.All(NativeUiPolicy.Rules, rule => Assert.NotEmpty(rule.Components));

    [Fact]
    public void AlphaPresetSheetsAllHaveARule()
        => Assert.All(NativeSheetCatalog.Alpha, sheet => Assert.NotNull(NativeUiPolicy.RuleFor(sheet)));

    [Fact]
    public void SheetNamesAreUnique()
        => Assert.Equal(
            NativeUiPolicy.Rules.Count,
            NativeUiPolicy.Rules.Select(rule => rule.Sheet).Distinct(StringComparer.Ordinal).Count());
}
