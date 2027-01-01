using System.Text.RegularExpressions;
using Sinophone.Localization;

namespace Sinophone.Tests;

public class InterfaceStringsTests
{
    public static TheoryData<InterfaceLanguage> Languages => new()
    {
        InterfaceLanguage.English,
        InterfaceLanguage.SimplifiedChinese,
        InterfaceLanguage.TraditionalChinese,
        InterfaceLanguage.Japanese,
    };

    [Theory]
    [MemberData(nameof(Languages))]
    public void EveryString_IsFilled(InterfaceLanguage language)
    {
        var strings = InterfaceStrings.For(language);

        foreach (var property in typeof(InterfaceStrings).GetProperties())
        {
            var value = (string)property.GetValue(strings)!;
            Assert.False(
                string.IsNullOrWhiteSpace(value),
                $"{language}.{property.Name} is empty");
        }
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void FormatPlaceholders_MatchEnglish(InterfaceLanguage language)
    {
        var english = InterfaceStrings.For(InterfaceLanguage.English);
        var translated = InterfaceStrings.For(language);

        foreach (var property in typeof(InterfaceStrings).GetProperties())
        {
            var expected = Placeholders((string)property.GetValue(english)!);
            var actual = Placeholders((string)property.GetValue(translated)!);

            Assert.True(
                expected.SetEquals(actual),
                $"{language}.{property.Name} uses {string.Join(", ", actual)}, " +
                $"English uses {string.Join(", ", expected)}");
        }
    }

    [Fact]
    public void Auto_UsesTheEnglishTable()
        => Assert.Same(InterfaceStrings.For(InterfaceLanguage.English),
            InterfaceStrings.For(InterfaceLanguage.Auto));

    [Theory]
    [MemberData(nameof(Languages))]
    public void ComponentGroupHeadersAndSubLabels_AreDistinct(InterfaceLanguage language)
    {
        var strings = InterfaceStrings.For(language);

        string[] groupHeaders =
        [
            strings.GroupQuests,
            strings.GroupNames,
            strings.GroupItems,
            strings.GroupActions,
            strings.GroupStatuses,
            strings.GroupMap,
            strings.GroupMenus,
            strings.GroupDuties,
            strings.GroupSocial,
        ];
        Assert.Equal(groupHeaders.Length, groupHeaders.Distinct(StringComparer.Ordinal).Count());

        string[][] siblingGroups =
        [
            [strings.SurfaceQuestNames, strings.SurfaceQuestDetails, strings.SurfaceOverworldActivities],
            [strings.SurfaceNameplates, strings.SurfaceInteractables, strings.SurfaceMinionsAndPets, strings.SurfaceCollectibleNames],
            [strings.SurfaceItemNames, strings.SurfaceItemDescriptions, strings.SurfaceShops, strings.SurfaceCraftingLogs],
            [strings.SurfaceActionNames, strings.SurfaceActionDescriptions],
            [strings.SurfaceStatusNames, strings.SurfaceStatusDescriptions],
            [strings.NativeMap, strings.SurfaceVoyages],
            [strings.NativeMenus, strings.SurfaceGuides],
            [strings.SurfaceDutyNames, strings.SurfaceDutyDescriptions, strings.SurfaceAchievements],
            [strings.SurfaceSocial, strings.SurfaceHousing, strings.SurfacePortraits, strings.SurfaceGoldSaucer],
        ];

        foreach (var group in siblingGroups)
            Assert.Equal(group.Length, group.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void CjkFontHint_HasNoStrayNewlines(InterfaceLanguage language)
        => Assert.DoesNotContain('\n', InterfaceStrings.For(language).CjkFontHint);

    [Fact]
    public void DeadSectionQuickToggle_IsRemovedAndTerminologyIsConsistent()
    {
        Assert.Null(typeof(InterfaceStrings).GetProperty("SectionQuickToggle"));

        var tc = InterfaceStrings.For(InterfaceLanguage.TraditionalChinese);
        var sc = InterfaceStrings.For(InterfaceLanguage.SimplifiedChinese);
        foreach (var prop in typeof(InterfaceStrings).GetProperties())
        {
            var tcValue = (string)prop.GetValue(tc)!;
            Assert.DoesNotContain("懸浮視窗", tcValue);
            Assert.DoesNotContain("快捷切換", tcValue);

            var scValue = (string)prop.GetValue(sc)!;
            Assert.DoesNotContain("悬浮窗", scValue);
            Assert.DoesNotContain("快捷切换", scValue);
        }
    }

    private static HashSet<int> Placeholders(string text)
        => Regex.Matches(text, @"\{(\d+)")
            .Select(static match => int.Parse(match.Groups[1].Value))
            .ToHashSet();
}
