extern alias Coverage;

using System.Text.Json;

using Coverage::Sinophone.Coverage;

namespace Sinophone.Tests;

/// <summary>
/// The coverage gate is the release gate. It must fail when a tracked count drops, and
/// only then; a baseline written before exact coverage existed must still gate the old
/// counts. The examples cover one drop each; these hold the rule over generated counts.
/// </summary>
public class CoverageGatePropertyTests
{
    [Fact]
    public void Gate_FailsExactlyWhenATrackedCountDrops()
    {
        var random = new Random(20261130);

        for (var run = 0; run < 300; run++)
        {
            var baseline = new Counts(
                random.Next(0, 100),
                random.Next(0, 100),
                random.Next(0, 100),
                random.Next(0, 100));
            var result = new Counts(
                random.Next(0, 100),
                random.Next(0, 100),
                random.Next(0, 100),
                random.Next(0, 100));

            var expectedFailure =
                result.Resolved < baseline.Resolved
                || result.ResolvedById < baseline.ResolvedById
                || result.Exact < baseline.Exact
                || result.ExactById < baseline.ExactById;

            var path = WriteBaseline(baseline);

            try
            {
                Assert.Equal(expectedFailure ? 1 : 0, Report.Gate(path, Results(result)));
            }
            finally
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void Gate_IgnoresAnOldBaselineWithoutExactCounts()
    {
        var passing = WriteBaseline(new Counts(9, 9, 0, 0), includeExact: false);
        var failing = WriteBaseline(new Counts(10, 10, 0, 0), includeExact: false);

        try
        {
            Assert.Equal(0, Report.Gate(passing, Results(new Counts(9, 9, 0, 0))));
            Assert.Equal(1, Report.Gate(failing, Results(new Counts(9, 9, 0, 0))));
        }
        finally
        {
            File.Delete(passing);
            File.Delete(failing);
        }
    }

    private static Dictionary<string, Tally> Results(Counts counts)
        => new(StringComparer.Ordinal)
        {
            ["Talk"] = new Tally
            {
                Resolved = counts.Resolved,
                ResolvedById = counts.ResolvedById,
                Exact = counts.Exact,
                ExactById = counts.ExactById,
            },
        };

    private static string WriteBaseline(Counts counts, bool includeExact = true)
    {
        object component = includeExact
            ? new
            {
                counts.Resolved,
                counts.ResolvedById,
                counts.Exact,
                counts.ExactById,
            }
            : new
            {
                counts.Resolved,
                counts.ResolvedById,
            };

        var json = JsonSerializer.Serialize(new
        {
            Components = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["Talk"] = component,
            },
        });

        var path = Path.GetTempFileName();
        File.WriteAllText(path, json);
        return path;
    }

    private readonly record struct Counts(int Resolved, int ResolvedById, int Exact, int ExactById);
}
