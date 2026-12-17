using Dalamud.Game;
using Sinophone.Data;

namespace Sinophone.Tests;

/// <summary>
/// The index is keyed on the live client's text, so the client language must be
/// part of the cache key. Without it a language switch reuses the old index and
/// every lookup misses.
/// </summary>
public class StoreCacheKeyTests
{
    [Fact]
    public void Build_ChangesWhenTheClientLanguageChanges()
    {
        var english = Build(ClientLanguage.English);
        var japanese = Build(ClientLanguage.Japanese);

        Assert.NotEqual(english, japanese);
    }

    [Fact]
    public void Build_IsStableForTheSameInputs()
    {
        Assert.Equal(Build(ClientLanguage.English), Build(ClientLanguage.English));
    }

    [Theory]
    [InlineData("game-1", "cn-1", "tc-1")]
    [InlineData("game-2", "cn-1", "tc-1")]
    [InlineData("game-1", "cn-2", "tc-1")]
    [InlineData("game-1", "cn-1", "tc-2")]
    public void Build_ChangesWhenAnyInputChanges(string game, string cn, string tc)
    {
        var baseline = Build(ClientLanguage.English, game: "game-0", cn: "cn-0", tc: "tc-0");
        var changed = Build(ClientLanguage.English, game: game, cn: cn, tc: tc);

        Assert.NotEqual(baseline, changed);
    }

    [Fact]
    public void Build_ChangesWithTheIndexFormatVersion()
    {
        var current = StoreCacheKey.Build(
            ChineseVariant.Simplified, false, ChineseConversion.None, 9,
            "game", ClientLanguage.English, "cn", "tc");
        var next = StoreCacheKey.Build(
            ChineseVariant.Simplified, false, ChineseConversion.None, 10,
            "game", ClientLanguage.English, "cn", "tc");

        Assert.NotEqual(current, next);
    }

    [Fact]
    public void Build_DoesNotCollide_WhenAFieldHoldsTheSeparator()
    {
        var first = StoreCacheKey.Build(
            ChineseVariant.Simplified, false, ChineseConversion.None, 12,
            "game", ClientLanguage.English, "y|z", "w");
        var second = StoreCacheKey.Build(
            ChineseVariant.Simplified, false, ChineseConversion.None, 12,
            "game", ClientLanguage.English, "y", "z|w");

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Build_IsInjective_AcrossGeneratedTuples()
    {
        ChineseConversion[] conversions =
        [
            ChineseConversion.None,
            ChineseConversion.SimplifiedToTraditional,
            ChineseConversion.TraditionalToSimplified,
        ];
        ClientLanguage[] languages =
        [
            ClientLanguage.English,
            ClientLanguage.Japanese,
            ClientLanguage.German,
            ClientLanguage.French,
        ];
        string[] pool = ["", "a", "|", ":", "game", "cn", "tc", "1"];

        var random = new Random(20261130);

        string RandomPart()
        {
            var length = random.Next(0, 5);
            var builder = new System.Text.StringBuilder();
            for (var i = 0; i < length; i++)
                builder.Append(pool[random.Next(pool.Length)]);
            return builder.ToString();
        }

        (ChineseVariant, bool, ChineseConversion, int, string, ClientLanguage, string, string) RandomTuple()
            => (
                random.Next(2) == 0 ? ChineseVariant.Simplified : ChineseVariant.Traditional,
                random.Next(2) == 0,
                conversions[random.Next(conversions.Length)],
                random.Next(0, 20),
                RandomPart(),
                languages[random.Next(languages.Length)],
                RandomPart(),
                RandomPart());

        for (var run = 0; run < 50; run++)
        {
            var a = RandomTuple();
            var b = RandomTuple();
            var keyA = StoreCacheKey.Build(a.Item1, a.Item2, a.Item3, a.Item4, a.Item5, a.Item6, a.Item7, a.Item8);
            var keyB = StoreCacheKey.Build(b.Item1, b.Item2, b.Item3, b.Item4, b.Item5, b.Item6, b.Item7, b.Item8);

            Assert.Equal(a == b, keyA == keyB);
        }
    }

    private static string Build(
        ClientLanguage language,
        string game = "game",
        string cn = "cn",
        string tc = "tc")
        => StoreCacheKey.Build(
            ChineseVariant.Simplified,
            false,
            ChineseConversion.None,
            TranslationStore.IndexFormatVersion,
            game,
            language,
            cn,
            tc);
}
