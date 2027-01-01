using System.Text.RegularExpressions;
using Sinophone.Display;
using Sinophone.Localization;
using Sinophone.UI;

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

    [Theory]
    [MemberData(nameof(Languages))]
    public void NewlineCount_MatchesEnglish(InterfaceLanguage language)
    {
        var english = InterfaceStrings.For(InterfaceLanguage.English);
        var translated = InterfaceStrings.For(language);

        foreach (var property in typeof(InterfaceStrings).GetProperties())
        {
            var expectedCount = CountNewlines((string)property.GetValue(english)!);
            var actualCount = CountNewlines((string)property.GetValue(translated)!);

            Assert.True(
                expectedCount == actualCount,
                $"{language}.{property.Name} has {actualCount} newline(s), English has {expectedCount}");
        }
    }

    [Fact]
    public void EveryInterfaceStringProperty_IsReferencedInSource()
    {
        var srcRoot = Path.Combine(RepoPaths.FindRepoRoot(), "src", "Sinophone");
        var localizationDir = Path.Combine(srcRoot, "Localization") + Path.DirectorySeparatorChar;
        var sourceText = string.Join(
            "\n",
            Directory.EnumerateFiles(srcRoot, "*.cs", SearchOption.AllDirectories)
                .Where(path => !path.StartsWith(localizationDir, StringComparison.OrdinalIgnoreCase))
                .Select(File.ReadAllText));

        var unreferenced = new List<string>();
        foreach (var property in typeof(InterfaceStrings).GetProperties())
        {
            if (!Regex.IsMatch(sourceText, $@"\b{Regex.Escape(property.Name)}\b"))
                unreferenced.Add(property.Name);
        }

        Assert.True(
            unreferenced.Count == 0,
            $"Unreferenced InterfaceStrings properties: {string.Join(", ", unreferenced)}");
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

        var groupHeaders = SurfaceRegistry.Groups
            .Select(group => SurfaceLabels.GroupLabel(strings, group.Group))
            .ToArray();
        Assert.Equal(groupHeaders.Length, groupHeaders.Distinct(StringComparer.Ordinal).Count());

        foreach (var group in SurfaceRegistry.Groups)
        {
            var children = SurfaceRegistry.ChildrenOf(group.Group)
                .Select(descriptor => SurfaceLabels.SurfaceLabel(strings, descriptor.Surface))
                .ToArray();
            Assert.Equal(children.Length, children.Distinct(StringComparer.Ordinal).Count());
        }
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

    private static HashSet<string> Placeholders(string text)
        => Regex.Matches(text, @"\{(\d+(?::[^}]+)?)\}")
            .Select(static match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);

    private static int CountNewlines(string text)
    {
        var count = 0;
        foreach (var ch in text)
        {
            if (ch == '\n')
                count++;
        }

        return count;
    }
}
