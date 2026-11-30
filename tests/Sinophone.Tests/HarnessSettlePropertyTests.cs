using Sinophone.Diagnostics;

namespace Sinophone.Tests;

/// <summary>
/// The settle rule decides when a harness case can assert. It is a pure function of the
/// samples: four equal looks settle a line, a line that keeps changing times out. These
/// hold the rule over generated sequences against a simple model.
/// </summary>
public class HarnessSettlePropertyTests
{
    [Fact]
    public void Observe_MatchesASimpleModel_ForEveryGeneratedSequence()
    {
        var random = new Random(20261130);

        for (var run = 0; run < 300; run++)
        {
            var settle = new HarnessSettle();
            var model = new Model();

            foreach (var text in Generate(random, random.Next(0, 700)))
            {
                var expectedStop = model.Observe(text);
                var stop = settle.Observe(text);

                Assert.Equal(expectedStop, stop);
                Assert.Equal(model.IsSettled, settle.IsSettled);
                Assert.Equal(model.HasTimedOut, settle.HasTimedOut);
                Assert.Equal(model.Changes, settle.Changes);
                Assert.Equal(model.Last, settle.Last);
                Assert.Equal(model.Samples, settle.Samples);
            }
        }
    }

    [Fact]
    public void Observe_SettlesAfterTheRequiredRepeats()
    {
        var settle = new HarnessSettle();

        for (var i = 0; i < HarnessSettle.SettleFrames - 1; i++)
            Assert.False(settle.Observe("line"));

        Assert.True(settle.Observe("line"));
        Assert.True(settle.IsSettled);
    }

    [Fact]
    public void Observe_TimesOutWhenTheLineKeepsChanging()
    {
        var settle = new HarnessSettle();

        for (var i = 0; i < HarnessSettle.TimeoutFrames - 1; i++)
            Assert.False(settle.Observe("line" + i));

        Assert.True(settle.Observe("line" + (HarnessSettle.TimeoutFrames - 1)));
        Assert.True(settle.HasTimedOut);
        Assert.False(settle.IsSettled);
    }

    [Fact]
    public void Reset_ClearsEveryValue()
    {
        var settle = new HarnessSettle();
        settle.Observe("a");
        settle.Observe("a");

        settle.Reset();

        Assert.False(settle.IsSettled);
        Assert.False(settle.HasTimedOut);
        Assert.Equal(0, settle.Changes);
        Assert.Empty(settle.Samples);
        Assert.Equal(string.Empty, settle.Last);
    }

    private static List<string> Generate(Random random, int length)
    {
        var texts = new List<string>(length);
        var current = "line0";

        for (var i = 0; i < length; i++)
        {
            if (random.Next(5) == 0)
            {
                texts.Add(current);
                continue;
            }

            current = "line" + i;
            texts.Add(current);
        }

        return texts;
    }

    private sealed class Model
    {
        public int Changes;
        public bool IsSettled;
        public int Observations;
        public string Last = string.Empty;
        public int Repeats;
        public readonly List<string> Samples = [];

        public bool HasTimedOut => Observations >= HarnessSettle.TimeoutFrames && !IsSettled;

        public bool Observe(string text)
        {
            Observations++;

            if (!string.Equals(text, Last, StringComparison.Ordinal))
            {
                if (Samples.Count > 0)
                    Changes++;

                Samples.Add(text);
                Last = text;
                Repeats = 1;
            }
            else
            {
                Repeats++;
            }

            if (Repeats >= HarnessSettle.SettleFrames && Samples.Count > 0)
                IsSettled = true;

            return IsSettled || HasTimedOut;
        }
    }
}
