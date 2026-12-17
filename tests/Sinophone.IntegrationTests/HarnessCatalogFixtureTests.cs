using Sinophone.Diagnostics;

namespace Sinophone.IntegrationTests;

/// <summary>
/// Case building from a real store. The unit project has no store, so this is where a run's
/// cases are checked against the fixture: every case must hold English, the Chinese the store
/// actually answers with, and no line the harness would drop.
/// </summary>
public class HarnessCatalogFixtureTests
{
    [Fact]
    public void FromStore_BuildsValidStoreBackedCasesWithinLimit()
    {
        var store = FixtureStore.Load(ChineseVariant.Traditional);

        var cases = HarnessCatalog.FromStore(HarnessSurface.Talk, store, limit: 5);

        Assert.NotEmpty(cases);
        Assert.True(cases.Count <= 5);
        Assert.All(cases, harnessCase =>
        {
            Assert.False(string.IsNullOrWhiteSpace(harnessCase.English));
            Assert.False(string.IsNullOrWhiteSpace(harnessCase.ExpectedChinese));
            Assert.True(
                store.TryGetDialogue(harnessCase.English, out var chinese),
                $"The store did not answer '{harnessCase.English}'.");
            Assert.Equal(harnessCase.ExpectedChinese, chinese);
        });

        var smaller = HarnessCatalog.FromStore(HarnessSurface.Talk, store, limit: 2);
        Assert.True(smaller.Count <= 2);
    }

    [Fact]
    public void FromStore_CasesAreStable_BetweenCalls()
    {
        var store = FixtureStore.Load(ChineseVariant.Traditional);

        var first = HarnessCatalog.FromStore(HarnessSurface.Talk, store, limit: 5);
        var second = HarnessCatalog.FromStore(HarnessSurface.Talk, store, limit: 5);

        Assert.Equal(
            first.Select(static harnessCase => harnessCase.English).ToArray(),
            second.Select(static harnessCase => harnessCase.English).ToArray());
    }

    [Fact]
    public void FromStore_WithAZeroLimit_ReturnsNothing()
    {
        var store = FixtureStore.Load(ChineseVariant.Traditional);

        Assert.Empty(HarnessCatalog.FromStore(HarnessSurface.Talk, store, limit: 0));
    }

    [Fact]
    public void FromStore_DropsNoMarkupLines()
    {
        var store = FixtureStore.Load(ChineseVariant.Traditional);

        var cases = HarnessCatalog.FromStore(HarnessSurface.Talk, store, limit: 100);

        Assert.All(cases, harnessCase =>
        {
            Assert.False(HarnessAssertions.HasMacroLeak(harnessCase.English), harnessCase.English);
            Assert.False(HarnessAssertions.HasMacroLeak(harnessCase.ExpectedChinese), harnessCase.ExpectedChinese);
        });
    }

    [Fact]
    public void SheetTextEntries_AreSortedAndNonEmpty()
    {
        var store = FixtureStore.Load(ChineseVariant.Traditional);

        var entries = store.SheetTextEntries;
        var sorted = entries
            .Select(static entry => entry.English)
            .OrderBy(static english => english, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(sorted, entries.Select(static entry => entry.English).ToArray());
        Assert.All(entries, entry =>
        {
            Assert.False(string.IsNullOrWhiteSpace(entry.English));
            Assert.False(string.IsNullOrWhiteSpace(entry.Chinese));
        });
    }
}
