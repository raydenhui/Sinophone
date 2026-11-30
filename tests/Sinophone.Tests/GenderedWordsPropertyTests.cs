using Sinophone.Data;

namespace Sinophone.Tests;

/// <summary>
/// The three branch-neutral layers collapse a word of address, a pronoun, or a time of
/// day to one token. The examples pin one pair each; these hold the rule for every pair
/// the tables know, in many contexts, and check that a word that only contains a pair
/// word is left alone.
/// </summary>
public class GenderedWordsPropertyTests
{
    private static readonly (string Male, string Female)[] NounPairs =
    [
        ("lad", "lass"), ("sir", "madam"), ("master", "mistress"), ("milord", "milady"),
        ("prince", "princess"), ("man", "woman"), ("men", "women"),
    ];

    private static readonly (string Male, string Female)[] PronounPairs =
    [
        ("he", "she"), ("him", "her"), ("his", "hers"), ("himself", "herself"),
        ("he's", "she's"),
    ];

    private static readonly (string First, string Second)[] TimePairs =
    [
        ("morning", "afternoon"), ("morning", "evening"), ("morning", "night"),
        ("day", "evening"), ("mornin", "morning"), ("evenin", "evening"), ("noon", "night"),
    ];

    private static readonly string[] Prefixes = ["", "Well, ", "Greetin's, ", "\"", "It was "];
    private static readonly string[] Suffixes = ["", ".", "!", "?", ", friend.", " ..."];

    private static readonly string[] NeutralWords =
    [
        "Sundhimal", "welcome", "Gridania", "aether", "adventurer", "friend", "here",
        "please", "and", "you",
    ];

    private static readonly string[] WordsThatOnlyContainAPairWord =
    [
        "ladybug", "mankind", "princesses", "womanhood", "history", "therapist",
        "sherry", "hero", "heron", "today", "daytime", "morningstar", "knight", "fortnight",
    ];

    [Fact]
    public void Nouns_GiveTheSameKey_ForEveryPair()
        => AssertPairs(GenderedNouns.Neutralize, NounPairs);

    [Fact]
    public void Pronouns_GiveTheSameKey_ForEveryPair()
        => AssertPairs(GenderedPronouns.Neutralize, PronounPairs);

    [Fact]
    public void TimeOfDay_GivesTheSameKey_ForEveryPair()
        => AssertPairs(TimeOfDayWords.Neutralize, TimePairs);

    [Fact]
    public void Neutralize_IsIdempotent_ForEveryGeneratedLine()
    {
        AssertIdempotent(GenderedNouns.Neutralize, NounPairs);
        AssertIdempotent(GenderedPronouns.Neutralize, PronounPairs);
        AssertIdempotent(TimeOfDayWords.Neutralize, TimePairs);
    }

    [Fact]
    public void Neutralize_ReturnsTheSameInstance_WhenNoPairWordIsPresent()
    {
        var random = new Random(20261130);

        for (var run = 0; run < 1_000; run++)
        {
            var text = string.Join(
                " ",
                Enumerable.Range(0, random.Next(1, 7))
                    .Select(_ => NeutralWords[random.Next(NeutralWords.Length)]));

            Assert.Same(text, GenderedNouns.Neutralize(text));
            Assert.Same(text, GenderedPronouns.Neutralize(text));
            Assert.Same(text, TimeOfDayWords.Neutralize(text));
        }
    }

    [Fact]
    public void Neutralize_LeavesAWordThatOnlyContainsAPairWord()
    {
        foreach (var word in WordsThatOnlyContainAPairWord)
        {
            Assert.Same(word, GenderedNouns.Neutralize(word));
            Assert.Same(word, GenderedPronouns.Neutralize(word));
            Assert.Same(word, TimeOfDayWords.Neutralize(word));
        }
    }

    private static void AssertPairs(
        Func<string, string> neutralize,
        IReadOnlyList<(string First, string Second)> pairs)
    {
        var random = new Random(20261130);

        foreach (var (first, second) in pairs)
        {
            for (var run = 0; run < 20; run++)
            {
                var prefix = Prefixes[random.Next(Prefixes.Length)];
                var suffix = Suffixes[random.Next(Suffixes.Length)];

                Assert.Equal(
                    neutralize(prefix + first + suffix),
                    neutralize(prefix + second + suffix));
            }
        }
    }

    private static void AssertIdempotent(
        Func<string, string> neutralize,
        IReadOnlyList<(string First, string Second)> pairs)
    {
        var random = new Random(20261130);

        for (var run = 0; run < 500; run++)
        {
            var (first, second) = pairs[random.Next(pairs.Count)];
            var prefix = Prefixes[random.Next(Prefixes.Length)];
            var suffix = Suffixes[random.Next(Suffixes.Length)];
            var text = prefix + first + " and " + second + suffix;

            var once = neutralize(text);
            Assert.Equal(once, neutralize(once));
        }
    }
}
