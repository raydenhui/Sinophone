using System.Text.Json;
using Sinophone.Diagnostics;

namespace Sinophone.Tests;

public class FailureRecorderTests
{
    private static FailureBuildInfo Build()
        => new("test", "tc", "7.4", "en", 11);

    [Theory]
    [InlineData("miss", FailureLevel.Miss)]
    [InlineData("MISS", FailureLevel.Miss)]
    [InlineData("all", FailureLevel.All)]
    [InlineData("fallback", FailureLevel.Fallback)]
    [InlineData("", FailureLevel.Fallback)]
    [InlineData(null, FailureLevel.Fallback)]
    public void Level_ParsesTheEnvironmentValue(string? value, FailureLevel expected)
        => Assert.Equal(expected, FailureLevels.Parse(value));

    [Fact]
    public void Id_IsStableForOneSubjectAndDiffersForAnother()
    {
        var first = FailureRecorder.MakeId("talk\u001ftest\u001fHello.");
        var again = FailureRecorder.MakeId("talk\u001ftest\u001fHello.");
        var other = FailureRecorder.MakeId("talk\u001ftest\u001fHello!");

        Assert.Equal(first, again);
        Assert.NotEqual(first, other);
        Assert.StartsWith("c-", first);
    }

    [Fact]
    public void Miss_WritesTheCaseIndexLatestAndSummary()
    {
        using var folder = new TempDirectory("sinophone-failure-");
        var written = new List<string>();
        using var recording = new FailureRecorder(folder.Path, Build(), wroteFile: written.Add);

        var trace = recording.Begin("talk", "test", "Hello there.");
        Assert.NotNull(trace);

        trace!.Step("lookup", "enter");
        trace.Finish(FailureOutcome.Miss, "no-translation");
        recording.Flush();

        var casePath = Path.Combine(recording.SessionDirectory, "cases", trace.Case.Id + ".json");
        Assert.True(File.Exists(casePath));
        Assert.Equal(new[] { casePath }, written);

        using var json = JsonDocument.Parse(File.ReadAllText(casePath));
        var root = json.RootElement;
        Assert.Equal("miss", root.GetProperty("outcome").GetString());
        Assert.Equal("no-translation", root.GetProperty("reason").GetString());
        Assert.Equal("talk", root.GetProperty("surface").GetString());
        Assert.Equal("Hello there.", root.GetProperty("input").GetProperty("text").GetString());
        Assert.Equal("lookup", root.GetProperty("steps")[0].GetProperty("stage").GetString());

        Assert.True(File.Exists(Path.Combine(recording.SessionDirectory, "index.jsonl")));
        Assert.True(File.Exists(Path.Combine(recording.SessionDirectory, "summary.json")));
        Assert.True(File.Exists(Path.Combine(folder.Path, "latest.json")));
    }

    [Fact]
    public void Repeat_KeepsOneFileAndCountsTheCopies()
    {
        using var folder = new TempDirectory("sinophone-failure-");
        using var recorder = new FailureRecorder(folder.Path, Build());

        var first = recorder.Begin("talk", "test", "Hello there.");
        Assert.NotNull(first);
        first!.Finish(FailureOutcome.Miss);
        recorder.Flush();

        Assert.Null(recorder.Begin("talk", "test", "Hello there."));
        Assert.Null(recorder.Begin("talk", "test", "Hello there."));
        recorder.Flush();

        var path = Path.Combine(recorder.SessionDirectory, "cases", first.Case.Id + ".json");
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal(3, json.RootElement.GetProperty("repeat").GetInt32());
        Assert.Single(Directory.GetFiles(Path.Combine(recorder.SessionDirectory, "cases"), "*.json"));
    }

    [Fact]
    public void FallbackLevel_KeepsAMissAndDropsAnExactHit()
    {
        using var folder = new TempDirectory("sinophone-failure-");
        using var recorder = new FailureRecorder(folder.Path, Build(), FailureLevel.Fallback);

        var hit = recorder.Begin("talk", "test", "A hit.");
        hit!.Finish(FailureOutcome.Hit);

        var miss = recorder.Begin("talk", "test", "A miss.");
        miss!.Finish(FailureOutcome.Miss);

        recorder.Flush();

        var cases = Directory.GetFiles(Path.Combine(recorder.SessionDirectory, "cases"), "*.json");
        Assert.Single(cases);
        using var json = JsonDocument.Parse(File.ReadAllText(cases[0]));
        Assert.Equal("A miss.", json.RootElement.GetProperty("input").GetProperty("text").GetString());
    }

    [Fact]
    public void AllLevel_KeepsAnExactHit()
    {
        using var folder = new TempDirectory("sinophone-failure-");
        using var recorder = new FailureRecorder(folder.Path, Build(), FailureLevel.All);

        var trace = recorder.Begin("talk", "test", "A hit.");
        trace!.Finish(FailureOutcome.Hit);
        recorder.Flush();

        Assert.Single(Directory.GetFiles(Path.Combine(recorder.SessionDirectory, "cases"), "*.json"));
    }

    [Fact]
    public void ApproximateHit_IsWrittenAsAFallback()
    {
        using var folder = new TempDirectory("sinophone-failure-");
        using var recorder = new FailureRecorder(folder.Path, Build(), FailureLevel.Fallback);

        var trace = recorder.Begin("talk", "test", "A loose hit.");
        trace!.Step("text.exact", "hit", approximate: true);
        trace.Finish(FailureOutcome.Hit);
        recorder.Flush();

        var path = Path.Combine(recorder.SessionDirectory, "cases", trace.Case.Id + ".json");
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal("fallback", json.RootElement.GetProperty("outcome").GetString());
        Assert.True(json.RootElement.GetProperty("approximate").GetBoolean());
    }

    [Fact]
    public void LongTextAndManySteps_AreCapped()
    {
        using var folder = new TempDirectory("sinophone-failure-");
        using var recorder = new FailureRecorder(folder.Path, Build());

        var trace = recorder.Begin("talk", "test", new string('a', 1_000));
        for (var i = 0; i < 100; i++)
            trace!.Step("step", i.ToString());

        trace!.Finish(FailureOutcome.Miss);
        recorder.Flush();

        var path = Path.Combine(recorder.SessionDirectory, "cases", trace.Case.Id + ".json");
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        var text = json.RootElement.GetProperty("input").GetProperty("text").GetString();

        Assert.NotNull(text);
        Assert.True(text!.Length <= FailureText.MaxLength + 1);
        Assert.True(json.RootElement.GetProperty("steps").GetArrayLength() <= 65);
    }

    [Fact]
    public void TryCreate_ReturnsNullAndWarns_WhenTheRootIsUnusable()
    {
        using var folder = new TempDirectory("sinophone-failure-");
        Directory.CreateDirectory(folder.Path);
        var blocker = Path.Combine(folder.Path, "blocker");
        File.WriteAllText(blocker, "not a folder");

        var warnings = new List<string>();
        var recorder = FailureRecorder.TryCreate(
            Path.Combine(blocker, "child"),
            Build(),
            FailureLevel.Fallback,
            null,
            warnings.Add);

        Assert.Null(recorder);
        Assert.Single(warnings);
    }

    [Fact]
    public void DisabledRecorder_ReturnsNoTrace()
    {
        using var folder = new TempDirectory("sinophone-failure-");
        using var recorder = new FailureRecorder(folder.Path, Build());
        recorder.Dispose();

        Assert.False(recorder.Enabled);
        Assert.Null(recorder.Begin("talk", "test", "Hello."));
    }

    [Fact]
    public void Begin_ReturnsNullForBlankSubject()
    {
        using var folder = new TempDirectory("sinophone-failure-");
        using var recorder = new FailureRecorder(folder.Path, Build());

        Assert.Null(recorder.Begin("talk", "test", null));
        Assert.Null(recorder.Begin("talk", "test", ""));
        Assert.Null(recorder.Begin("talk", "test", "   "));
    }

    [Fact]
    public void MissLevel_KeepsMissAndError_DropsOthersAndAllowsRetryOnSameSubject()
    {
        using var folder = new TempDirectory("sinophone-failure-");
        using var recorder = new FailureRecorder(folder.Path, Build(), FailureLevel.Miss);

        // Fallback, Partial, and Hit are dropped and removed from _seen.
        var fallback = recorder.Begin("talk", "test", "Line A");
        fallback!.Finish(FailureOutcome.Fallback);
        var partial = recorder.Begin("talk", "test", "Line B");
        partial!.Finish(FailureOutcome.Partial);
        var hit = recorder.Begin("talk", "test", "Line C");
        hit!.Finish(FailureOutcome.Hit);

        // Because "Line A" was dropped, a subsequent Miss on "Line A" must be recorded.
        var miss = recorder.Begin("talk", "test", "Line A");
        Assert.NotNull(miss);
        miss!.Finish(FailureOutcome.Miss, "no-match");

        var error = recorder.Begin("item", "test", "Line E");
        error!.Finish(FailureOutcome.Error, "io-error");

        recorder.Flush();

        var caseFiles = Directory.GetFiles(Path.Combine(recorder.SessionDirectory, "cases"), "*.json");
        Assert.Equal(2, caseFiles.Length);

        using var summary = JsonDocument.Parse(File.ReadAllText(Path.Combine(recorder.SessionDirectory, "summary.json")));
        var root = summary.RootElement;
        Assert.Equal(2, root.GetProperty("cases").GetInt32());
        Assert.Equal(2, root.GetProperty("repeats").GetInt32());
        Assert.Equal(1, root.GetProperty("bySurface").GetProperty("talk").GetInt32());
        Assert.Equal(1, root.GetProperty("bySurface").GetProperty("item").GetInt32());
        Assert.Equal(1, root.GetProperty("byOutcome").GetProperty("Miss").GetInt32());
        Assert.Equal(1, root.GetProperty("byOutcome").GetProperty("Error").GetInt32());
        Assert.Equal(1, root.GetProperty("byReason").GetProperty("no-match").GetInt32());
        Assert.Equal(1, root.GetProperty("byReason").GetProperty("io-error").GetInt32());
    }

    [Fact]
    public void Trace_TruncatesInputDataMarksStep64AndIgnoresPostFinishCalls()
    {
        using var folder = new TempDirectory("sinophone-failure-");
        using var recorder = new FailureRecorder(folder.Path, Build());

        var trace = recorder.Begin("talk", "test", "Short");
        Assert.NotNull(trace);

        trace!.Input("extra", new string('x', FailureText.MaxLength + 100));
        trace.Data("payload", new string('y', FailureText.MaxLength + 100));
        for (var i = 0; i < 70; i++)
            trace.Step("s", i.ToString());

        trace.Finish(FailureOutcome.Miss, "first-reason");

        // Post-finish calls must be ignored.
        trace.Step("after", "ignored");
        trace.Finish(FailureOutcome.Error, "second-reason");

        Assert.Equal(FailureOutcome.Miss, trace.Case.Outcome);
        Assert.Equal("first-reason", trace.Case.Reason);
        Assert.Equal(FailureText.MaxLength + 1, trace.Case.Input["extra"]!.Length);
        Assert.Equal(FailureText.MaxLength + 1, trace.Case.Data["payload"]!.Length);
        Assert.Equal(65, trace.Case.Steps.Count);
        Assert.Equal("truncated", trace.Case.Steps[64].Result);
    }

    [Fact]
    public void Flush_WriteFailure_DisablesRecorderAndWarnsOnce()
    {
        using var folder = new TempDirectory("sinophone-failure-");
        var warnings = new List<string>();
        using var recorder = new FailureRecorder(folder.Path, Build(), warning: warnings.Add);

        var trace = recorder.Begin("talk", "test", "Will fail flush");
        trace!.Finish(FailureOutcome.Miss);

        // Replace the cases directory with a regular file so Directory.CreateDirectory/WriteCase fails.
        var casesPath = Path.Combine(recorder.SessionDirectory, "cases");
        Directory.Delete(casesPath, recursive: true);
        File.WriteAllText(casesPath, "blocker");

        recorder.Flush();
        recorder.Flush();

        Assert.False(recorder.Enabled);
        Assert.Single(warnings);
        Assert.Contains("file write failed", warnings[0]);
        Assert.Null(recorder.Begin("talk", "test", "After failure"));
    }

    [Fact]
    public async Task ConcurrentFlushAndDispose_SerializesDiskWritesAndStopsCallbacksAfterDispose()
    {
        using var folder = new TempDirectory("sinophone-failure-");
        var warnings = new System.Collections.Concurrent.ConcurrentBag<string>();
        var disposeDone = 0;
        var postDisposeCallback = 0;

        var recorder = new FailureRecorder(
            folder.Path,
            Build(),
            wroteFile: _ =>
            {
                if (Volatile.Read(ref disposeDone) != 0)
                    Interlocked.Increment(ref postDisposeCallback);
            },
            warning: message =>
            {
                warnings.Add(message);
                if (Volatile.Read(ref disposeDone) != 0)
                    Interlocked.Increment(ref postDisposeCallback);
            });

        var workers = new Task[4];
        for (var w = 0; w < workers.Length; w++)
        {
            var workerId = w;
            workers[w] = Task.Factory.StartNew(
                () =>
                {
                    for (var i = 0; i < 20; i++)
                    {
                        var trace = recorder.Begin("talk", $"worker-{workerId}", $"line-{workerId}-{i}");
                        trace?.Finish(FailureOutcome.Miss, "concurrent-test");
                        recorder.Flush();
                    }
                },
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
        }

        // Wait briefly for concurrent flushes to overlap, then dispose while workers are active.
        await Task.Delay(5);
        recorder.Dispose();
        Volatile.Write(ref disposeDone, 1);

        // Double dispose must also be a safe no-op.
        recorder.Dispose();

        await Task.WhenAll(workers);

        Assert.False(recorder.Enabled);
        Assert.Empty(warnings);
        Assert.Equal(0, Volatile.Read(ref postDisposeCallback));

        var summaryPath = Path.Combine(recorder.SessionDirectory, "summary.json");
        var indexPath = Path.Combine(recorder.SessionDirectory, "index.jsonl");
        if (File.Exists(summaryPath))
        {
            using var summary = JsonDocument.Parse(File.ReadAllText(summaryPath));
            Assert.True(summary.RootElement.GetProperty("cases").GetInt32() >= 1);
        }

        if (File.Exists(indexPath))
        {
            foreach (var line in File.ReadAllLines(indexPath))
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                using var doc = JsonDocument.Parse(line);
                Assert.True(doc.RootElement.TryGetProperty("id", out _));
            }
        }
    }

    [Fact]
    public void TwoRecordersCreatedBackToBack_UseDistinctSessionDirectories()
    {
        using var folder = new TempDirectory("sinophone-failure-");
        using var first = new FailureRecorder(folder.Path, Build());
        using var second = new FailureRecorder(folder.Path, Build());

        Assert.NotEqual(first.SessionDirectory, second.SessionDirectory);
        Assert.True(Directory.Exists(first.SessionDirectory));
        Assert.True(Directory.Exists(second.SessionDirectory));
    }

    [Fact]
    public void PruneOldSessions_CapsTotalSessionsAndKeepsActiveSession()
    {
        using var folder = new TempDirectory("sinophone-failure-");
        for (var i = 0; i < FailureRecorder.MaxSessions + 5; i++)
            Directory.CreateDirectory(Path.Combine(folder.Path, $"session-2026-01-01T00-00-{i:D2}-000-abcdef"));

        using var active = new FailureRecorder(folder.Path, Build());

        var remaining = Directory.GetDirectories(folder.Path, "session-*");
        Assert.Equal(FailureRecorder.MaxSessions, remaining.Length);
        Assert.Contains(active.SessionDirectory, remaining);
    }

    [Fact]
    public void Flush_BatchesIndexAndLeavesNoTempFilesBehind()
    {
        using var folder = new TempDirectory("sinophone-failure-");
        using var recorder = new FailureRecorder(folder.Path, Build());

        for (var i = 0; i < 5; i++)
        {
            var trace = recorder.Begin("talk", "test", $"Line {i}");
            Assert.NotNull(trace);
            trace!.Finish(FailureOutcome.Miss, "no-translation");
        }

        recorder.Flush();

        var indexLines = File.ReadAllLines(Path.Combine(recorder.SessionDirectory, "index.jsonl"))
            .Where(static l => !string.IsNullOrWhiteSpace(l))
            .ToArray();
        Assert.Equal(5, indexLines.Length);
        Assert.Empty(Directory.GetFiles(folder.Path, "*.tmp.*", SearchOption.AllDirectories));
    }

    [Fact]
    public void Dispose_DisablesRecorderFlushesQueuedCasesAndRejectsNewTraces()
    {
        using var folder = new TempDirectory("sinophone-failure-");
        var recorder = new FailureRecorder(folder.Path, Build());

        var trace = recorder.Begin("talk", "test", "Pending before dispose.");
        Assert.NotNull(trace);
        trace!.Finish(FailureOutcome.Miss, "pending");

        recorder.Dispose();

        Assert.False(recorder.Enabled);
        Assert.Null(recorder.Begin("talk", "test", "After dispose."));
        var casePath = Path.Combine(recorder.SessionDirectory, "cases", trace.Case.Id + ".json");
        Assert.True(File.Exists(casePath));
    }
}
