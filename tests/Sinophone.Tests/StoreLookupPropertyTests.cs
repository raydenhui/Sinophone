using System.IO.Compression;
using System.Text;
using System.Text.Json;

using Sinophone.Data;

namespace Sinophone.Tests;

/// <summary>
/// The lookup must never throw, must miss a line it does not have, and must fail open
/// rather than guess when a shared line has two different Chinese lines and no hint.
/// These are the rules behind the recurring shared-dialogue fixes.
/// </summary>
public class StoreLookupPropertyTests
{
    private const string Chars = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 .,!?";
    private static readonly string[] Names = ["Alphinaud", "Thancred", "Urianger", "Estinien"];

    [Fact]
    public void Lookup_NeverThrows_AndMissesAnUnknownLine()
    {
        var store = TinyStore();
        var random = new Random(20261130);

        for (var run = 0; run < 2_000; run++)
        {
            var text = "property-test " + RandomText(random, 0, 40);
            Assert.False(store.TryGetDialogue(text, out _));
        }
    }

    [Fact]
    public void Lookup_FailsOpen_WhenTheRowIdIsUnknown()
    {
        var store = TinyStore();

        var known = new DialogueContext(new DialogueRowId("DefaultTalk", 1, "Text[0]", 0));
        Assert.True(store.TryGetDialogue("Hello there.", known, out var chinese));
        Assert.Equal("你好。", chinese);

        var unknown = new DialogueContext(new DialogueRowId("DefaultTalk", 999, "Text[0]", 0));
        Assert.True(store.TryGetDialogue("Hello there.", unknown, out chinese));
        Assert.Equal("你好。", chinese);
    }

    [Fact]
    public void Lookup_DoesNotGuessASharedScriptLine_ForEveryGeneratedPair()
    {
        var pairs = GenerateAmbiguousPairs();
        var store = AmbiguousStore(pairs);

        foreach (var (_, english, first, second, firstName, secondName) in pairs)
        {
            Assert.False(store.TryGetDialogue(english, out _));

            Assert.True(store.TryGetDialogue(english, default, firstName, out var chinese));
            Assert.Equal(first, chinese);

            Assert.True(store.TryGetDialogue(english, default, secondName, out chinese));
            Assert.Equal(second, chinese);
        }
    }

    private static TranslationStore TinyStore()
    {
        var descriptor = new FakeSheetDescriptor(
            "DefaultTalk",
            "Text[0]",
            false,
            new Dictionary<uint, string[]> { [1] = ["Hello there."] });

        var artifact = JsonSerializer.Serialize(new
        {
            FormatVersion = 1,
            Language = "TC",
            GeneratedAt = "test",
            GameVersion = "test",
            Sheets = new Dictionary<string, object>
            {
                ["DefaultTalk"] = new Dictionary<string, object>
                {
                    ["1"] = new Dictionary<string, string[]> { ["Text[0]"] = ["你好。"] },
                },
            },
            Scripts = new Dictionary<string, ScriptEntry>(),
        });

        var store = TranslationStore.Load(
            [descriptor],
            ChineseVariant.Traditional,
            false,
            _ => Gzip(artifact),
            new FakePluginLog());

        Assert.NotNull(store);
        return store!;
    }

    private static TranslationStore AmbiguousStore(IReadOnlyList<AmbiguousPair> pairs)
    {
        var scripts = new Dictionary<string, ScriptEntry>(StringComparer.Ordinal);

        foreach (var pair in pairs)
        {
            scripts[$"TEXT_PROPERTY_{pair.Index}_{pair.FirstName.ToUpperInvariant()}"] =
                new ScriptEntry { English = pair.English, Text = pair.First };
            scripts[$"TEXT_PROPERTY_{pair.Index}_{pair.SecondName.ToUpperInvariant()}"] =
                new ScriptEntry { English = pair.English, Text = pair.Second };
        }

        var artifact = JsonSerializer.Serialize(new
        {
            FormatVersion = 1,
            Language = "TC",
            GeneratedAt = "test",
            GameVersion = "test",
            Sheets = new Dictionary<string, object>(),
            Scripts = scripts,
        });

        var store = TranslationStore.Load(
            [],
            ChineseVariant.Traditional,
            false,
            _ => Gzip(artifact),
            new FakePluginLog());

        Assert.NotNull(store);
        return store!;
    }

    private static List<AmbiguousPair> GenerateAmbiguousPairs()
    {
        var pairs = new List<AmbiguousPair>(100);

        for (var i = 0; i < 100; i++)
        {
            pairs.Add(new AmbiguousPair(
                i,
                $"Property question {i}?",
                $"甲{i}",
                $"乙{i}",
                Names[i % Names.Length],
                Names[(i + 1) % Names.Length]));
        }

        return pairs;
    }

    private static string RandomText(Random random, int min, int max)
    {
        var length = random.Next(min, max);
        var builder = new StringBuilder(length);

        for (var i = 0; i < length; i++)
            builder.Append(Chars[random.Next(Chars.Length)]);

        return builder.ToString();
    }

    private static Stream Gzip(string json)
    {
        var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionMode.Compress, leaveOpen: true))
        using (var writer = new StreamWriter(gzip, new UTF8Encoding(false)))
        {
            writer.Write(json);
        }

        output.Position = 0;
        return output;
    }

    private readonly record struct AmbiguousPair(
        int Index,
        string English,
        string First,
        string Second,
        string FirstName,
        string SecondName);
}
