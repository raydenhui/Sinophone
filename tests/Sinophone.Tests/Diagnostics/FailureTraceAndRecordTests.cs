using Sinophone.Diagnostics;

namespace Sinophone.Tests;

public class FailureTraceAndRecordTests : IDisposable
{
    private readonly TempDirectory _temp = new("sinophone-trace-");

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData("miss", FailureLevel.Miss)]
    [InlineData("MISSES", FailureLevel.Miss)]
    [InlineData("  all  ", FailureLevel.All)]
    [InlineData("fallback", FailureLevel.Fallback)]
    [InlineData("", FailureLevel.Fallback)]
    [InlineData(null, FailureLevel.Fallback)]
    [InlineData("unknown-value", FailureLevel.Fallback)]
    public void FailureLevels_Parse_MapsAliasesAndDefaultsToFallback(string? input, FailureLevel expected)
        => Assert.Equal(expected, FailureLevels.Parse(input));

    [Fact]
    public void FailureText_Fit_HandlesNullEmptyBoundaryAndTruncatesWithEllipsis()
    {
        Assert.Equal(string.Empty, FailureText.Fit(null));
        Assert.Equal(string.Empty, FailureText.Fit(string.Empty));

        var exact = new string('a', FailureText.MaxLength);
        Assert.Equal(exact, FailureText.Fit(exact));

        var over = new string('b', FailureText.MaxLength + 25);
        var fitted = FailureText.Fit(over);
        Assert.Equal(FailureText.MaxLength + 1, fitted.Length);
        Assert.EndsWith("…", fitted, StringComparison.Ordinal);
        Assert.Equal(new string('b', FailureText.MaxLength), fitted[..FailureText.MaxLength]);
    }

    [Fact]
    public void FailureTrace_RecordsInputDataStepsApproximateAndIgnoresPostFinishCalls()
    {
        using var recorder = new FailureRecorder(
            _temp.Path,
            new FailureBuildInfo("1.0", "art", "7.0", "English", 10),
            FailureLevel.All);

        var trace = recorder.Begin("Talk", "TalkHandler", "Hello, world!");
        Assert.NotNull(trace);
        Assert.False(trace!.Finished);

        trace.Input("speaker", "Alphinaud");
        trace.Data("sheet", "DefaultTalk");
        trace.Step("id", "miss", "row 42 absent");
        Assert.False(trace.Case.Approximate);

        trace.Step("text", "hit", "normalized fallback", approximate: true);
        Assert.True(trace.Case.Approximate);

        trace.Finish(FailureOutcome.Fallback, "loose-match");
        Assert.True(trace.Finished);
        Assert.Equal(FailureOutcome.Fallback, trace.Case.Outcome);
        Assert.Equal("loose-match", trace.Case.Reason);

        // Post-finish mutations must be ignored and Finish must be idempotent.
        trace.Step("late", "ignored");
        trace.Finish(FailureOutcome.Error, "overwrite-attempt");

        Assert.Equal(2, trace.Case.Steps.Count);
        Assert.Equal(FailureOutcome.Fallback, trace.Case.Outcome);
        Assert.Equal("loose-match", trace.Case.Reason);
        Assert.Equal("Alphinaud", trace.Case.Input["speaker"]);
        Assert.Equal("DefaultTalk", trace.Case.Data["sheet"]);
    }

    [Fact]
    public void FailureTrace_CapsStepsAt64AndAddsTruncatedMarker()
    {
        using var recorder = new FailureRecorder(
            _temp.Path,
            new FailureBuildInfo("1.0", "art", "7.0", "English", 10),
            FailureLevel.All);

        var trace = recorder.Begin("Selection", "SelectionDialogHandler", "Choose an option");
        Assert.NotNull(trace);

        for (var i = 0; i < 80; i++)
            trace!.Step($"s{i}", "miss", $"detail-{i}");

        Assert.Equal(65, trace!.Case.Steps.Count);
        Assert.Equal("truncated", trace.Case.Steps[^1].Result);
    }
}
