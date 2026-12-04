using Dalamud.Game;
using Sinophone.Data;

namespace Sinophone.Tests;

/// <summary>
/// The cache key must change when any input changes and must not collide when a string
/// input holds the separator. A stale key serves an index built for other data.
/// </summary>
public class StoreCacheKeyPropertyTests
{
    private static readonly ChineseConversion[] Conversions =
    [
        ChineseConversion.None,
        ChineseConversion.SimplifiedToTraditional,
        ChineseConversion.TraditionalToSimplified,
    ];

    private static readonly ClientLanguage[] Languages =
    [
        ClientLanguage.English,
        ClientLanguage.Japanese,
        ClientLanguage.German,
        ClientLanguage.French,
    ];

    [Fact]
    public void Build_IsInjective_ForEveryGeneratedTuple()
    {
        var random = new Random(20261130);

        for (var run = 0; run < 500; run++)
        {
            var first = RandomInput(random);
            var second = RandomInput(random);

            Assert.Equal(first == second, Build(first) == Build(second));
        }
    }

    [Fact]
    public void Build_DoesNotCollide_WhenAFieldHoldsTheSeparator()
    {
        var first = new Input(
            ChineseVariant.Simplified,
            false,
            ChineseConversion.None,
            12,
            "game",
            ClientLanguage.English,
            "y|z",
            "w");
        var second = first with { Cn = "y", Tc = "z|w" };

        Assert.NotEqual(Build(first), Build(second));
    }

    private static string Build(Input input)
        => StoreCacheKey.Build(
            input.Variant,
            input.Fallback,
            input.Conversion,
            input.Version,
            input.Game,
            input.Language,
            input.Cn,
            input.Tc);

    private static Input RandomInput(Random random)
        => new(
            random.Next(2) == 0 ? ChineseVariant.Simplified : ChineseVariant.Traditional,
            random.Next(2) == 0,
            Conversions[random.Next(Conversions.Length)],
            random.Next(0, 20),
            RandomPart(random),
            Languages[random.Next(Languages.Length)],
            RandomPart(random),
            RandomPart(random));

    private static string RandomPart(Random random)
    {
        string[] pool = ["", "a", "|", ":", "game", "cn", "tc", "1"];
        var length = random.Next(0, 5);
        var builder = new System.Text.StringBuilder();

        for (var i = 0; i < length; i++)
            builder.Append(pool[random.Next(pool.Length)]);

        return builder.ToString();
    }

    private readonly record struct Input(
        ChineseVariant Variant,
        bool Fallback,
        ChineseConversion Conversion,
        int Version,
        string Game,
        ClientLanguage Language,
        string Cn,
        string Tc);
}
