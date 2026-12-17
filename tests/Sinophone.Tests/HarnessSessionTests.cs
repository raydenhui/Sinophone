using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Sinophone.Data;
using Sinophone.Diagnostics;

namespace Sinophone.Tests;

/// <summary>
/// The run session: one run at a time, ticked per frame, with the report written at the end.
/// Nothing here needs the game, so the whole schedule is checked against a fake driver.
/// </summary>
public class HarnessSessionTests
{
    private static HarnessCase Case(string id)
        => new(id, HarnessSurface.ChatBubble, "Hello");

    private static HarnessMeasurement Translated => new() { Drawn = "你好", English = "Hello" };

    private static HarnessSession Session(Func<string>? directory = null)
        => new(() => null, directory ?? new Func<string>(static () => string.Empty));

    private static void Drain(HarnessSession session, int frames = 100)
    {
        for (var index = 0; index < frames && session.IsRunning; index++)
            session.Tick();
    }

    [Fact]
    public void Start_RefusesASecondRun()
    {
        var session = Session();

        var first = session.Start([Case("a")], new FakeHarnessDriver(), "Traditional", null);
        var second = session.Start([Case("b")], new FakeHarnessDriver(), "Traditional", null);

        Assert.True(first);
        Assert.False(second);
    }

    [Fact]
    public void Start_RefusesWithNoCases()
        => Assert.False(Session().Start([], new FakeHarnessDriver(), "Traditional", null));

    [Fact]
    public void Tick_FinishesTheRun_AndKeepsTheReport()
    {
        var session = Session();
        var driver = new FakeHarnessDriver().Repeating(Translated);

        session.Start([Case("a")], driver, "Traditional", null);
        Drain(session);

        Assert.False(session.IsRunning);
        Assert.Null(session.Run);
        Assert.NotNull(session.LastReport);
        Assert.Equal(1, session.LastReport!.PassedCount);
    }

    [Fact]
    public void Tick_WithNoRun_DoesNothing()
    {
        var session = Session();

        session.Tick();

        Assert.Null(session.LastReport);
    }

    [Fact]
    public void Start_KeepsTheVariantAndVersion_InTheReport()
    {
        var session = Session();
        session.Start([Case("a")], new FakeHarnessDriver().Repeating(Translated), "Traditional", "7.2");
        Drain(session);

        Assert.Equal("Traditional", session.LastReport!.Variant);
        Assert.Equal("7.2", session.LastReport.GameVersion);
    }

    [Fact]
    public void Cancel_StopsTheRun_AndKeepsTheReport()
    {
        var session = Session();
        session.Start([Case("a"), Case("b")], new FakeHarnessDriver().Repeating(Translated), "Traditional", null);
        session.Tick();

        session.Cancel("Stopped.");

        Assert.False(session.IsRunning);
        Assert.Contains(session.LastReport!.Results, static result => result.Detail == "Stopped.");
    }

    [Fact]
    public void Cancel_WithNoRun_DoesNothing()
    {
        var session = Session();

        session.Cancel("Stopped.");

        Assert.Null(session.LastReport);
    }

    [Fact]
    public void Dispose_CancelsTheRun()
    {
        var session = Session();
        session.Start([Case("a")], new FakeHarnessDriver().Repeating(Translated), "Traditional", null);
        session.Tick();

        session.Dispose();

        Assert.False(session.IsRunning);
    }

    [Fact]
    public void Dispose_IsSafe_Twice()
    {
        var session = Session();

        session.Dispose();
        session.Dispose();
    }

    [Fact]
    public void Tick_AfterDispose_DoesNothing()
    {
        var session = Session();
        session.Start([Case("a")], new FakeHarnessDriver().Repeating(Translated), "Traditional", null);
        session.Dispose();

        session.Tick();

        Assert.Null(session.LastReport);
    }

    [Fact]
    public void BuildCases_FromTheBuiltInSample_NeedsNoStore()
    {
        var cases = Session().BuildCases(HarnessSurface.ChatBubble, 10, fromStore: false);

        Assert.NotEmpty(cases);
        Assert.All(cases, static harnessCase => Assert.Equal(HarnessSurface.ChatBubble, harnessCase.Surface));
    }

    [Fact]
    public void BuildCases_FromTheStore_IsEmpty_WithNoStore()
        => Assert.Empty(Session().BuildCases(HarnessSurface.Talk, 10, fromStore: true));

    [Fact]
    public void BuildCases_ReturnsTheBuiltInSample_ForTalk()
    {
        var cases = Session().BuildCases(HarnessSurface.Talk, 10, fromStore: false);

        Assert.NotEmpty(cases);
        Assert.All(cases, static harnessCase => Assert.Equal(HarnessSurface.Talk, harnessCase.Surface));
    }

    [Fact]
    public void BuildCases_IsCached_ForTheSameRequest()
    {
        var session = Session();

        var first = session.BuildCases(HarnessSurface.Talk, 10, fromStore: false);
        var second = session.BuildCases(HarnessSurface.Talk, 10, fromStore: false);

        Assert.Same(first, second);
    }

    [Fact]
    public void BuildCases_KeepsEachRequestApart()
    {
        var session = Session();

        var talk = session.BuildCases(HarnessSurface.Talk, 10, fromStore: false);
        var bubbles = session.BuildCases(HarnessSurface.ChatBubble, 10, fromStore: false);

        Assert.NotSame(talk, bubbles);
        Assert.All(bubbles, static harnessCase => Assert.Equal(HarnessSurface.ChatBubble, harnessCase.Surface));
    }

    [Fact]
    public void SaveReport_ReturnsNull_WithNoDirectory()
        => Assert.Null(Session().SaveReport(new HarnessReport()));

    [Fact]
    public void SaveReport_WritesTheFile_AndTheReportCanBeRead()
    {
        var directory = Path.Combine(Path.GetTempPath(), "sinophone-harness-" + Guid.NewGuid().ToString("N"));
        try
        {
            var session = Session(() => directory);
            var report = new HarnessReport();
            report.Add(new HarnessResult("one", HarnessSurface.Talk, HarnessOutcome.Passed, "Hello"));

            var path = session.SaveReport(report);

            Assert.NotNull(path);
            Assert.True(File.Exists(path));

            var read = HarnessReport.FromJson(File.ReadAllText(path!));
            Assert.NotNull(read);
            Assert.Equal(1, read!.PassedCount);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Tick_WritesTheReport_ToTheDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "sinophone-harness-" + Guid.NewGuid().ToString("N"));
        try
        {
            var session = Session(() => directory);
            session.Start([Case("a")], new FakeHarnessDriver().Repeating(Translated), "Traditional", null);
            Drain(session);

            Assert.NotNull(session.LastReportPath);
            Assert.True(File.Exists(session.LastReportPath));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void SaveReport_KeepsTwoRunsApart()
    {
        var directory = Path.Combine(Path.GetTempPath(), "sinophone-harness-" + Guid.NewGuid().ToString("N"));
        try
        {
            var session = Session(() => directory);
            var first = new HarnessReport { StartedAt = DateTimeOffset.UtcNow.AddSeconds(-1) };
            var second = new HarnessReport { StartedAt = DateTimeOffset.UtcNow };

            var firstPath = session.SaveReport(first);
            var secondPath = session.SaveReport(second);

            Assert.NotEqual(firstPath, secondPath);
            Assert.True(File.Exists(firstPath));
            Assert.True(File.Exists(secondPath));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Start_AfterFinish_IsAllowed()
    {
        var session = Session();
        session.Start([Case("a")], new FakeHarnessDriver().Repeating(Translated), "Traditional", null);
        Drain(session);

        var restarted = session.Start([Case("b")], new FakeHarnessDriver().Repeating(Translated), "Traditional", null);

        Assert.True(restarted);
    }

    [Fact]
    public void Tick_CatchesDriverException_LogsWarningAndCancelsRun()
    {
        var warnings = new List<(Exception Ex, string Message)>();
        var session = new HarnessSession(
            () => null,
            static () => string.Empty,
            logWarning: (ex, msg) => warnings.Add((ex, msg)));

        session.Start([Case("a")], new ThrowingDriver(), "Traditional", null);
        session.Tick();

        Assert.False(session.IsRunning);
        Assert.NotNull(session.LastReport);
        Assert.Single(warnings);
        Assert.IsType<InvalidOperationException>(warnings[0].Ex);
        Assert.Contains(session.LastReport!.Results, r => r.Detail?.Contains("error", StringComparison.OrdinalIgnoreCase) == true);
    }

    [Fact]
    public void BuildCases_InvalidatesCache_WhenTranslationStoreInstanceChanges()
    {
        TranslationStore? current = BuildStore("First line.", "第一句。");
        var session = new HarnessSession(() => current, static () => string.Empty);

        var firstCases = session.BuildCases(HarnessSurface.Talk, 10, fromStore: true);
        Assert.Single(firstCases);
        Assert.Equal("First line.", firstCases[0].English);
        Assert.Same(firstCases, session.BuildCases(HarnessSurface.Talk, 10, fromStore: true));

        current = BuildStore("Second line.", "第二句。");
        var secondCases = session.BuildCases(HarnessSurface.Talk, 10, fromStore: true);
        Assert.NotSame(firstCases, secondCases);
        Assert.Single(secondCases);
        Assert.Equal("Second line.", secondCases[0].English);
    }

    [Fact]
    public void SaveReport_LogsWarningAndReturnsNull_WhenDirectoryIsUnwritable()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), "sinophone-harness-blocker-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(tempFile, "blocker");
        try
        {
            var warnings = new List<string>();
            var session = new HarnessSession(
                () => null,
                () => Path.Combine(tempFile, "nested"),
                logWarning: (_, msg) => warnings.Add(msg));

            var path = session.SaveReport(new HarnessReport());

            Assert.Null(path);
            Assert.Single(warnings);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    private static TranslationStore BuildStore(string english, string chinese)
    {
        var descriptor = new FakeSheetDescriptor(
            "DefaultTalk",
            "Text[0]",
            false,
            new Dictionary<uint, string[]> { [1] = [english] });
        var json = JsonSerializer.Serialize(new
        {
            FormatVersion = 1,
            Language = "TC",
            GeneratedAt = "test",
            GameVersion = "test",
            Sheets = new Dictionary<string, object>
            {
                ["DefaultTalk"] = new Dictionary<string, object>
                {
                    ["1"] = new Dictionary<string, string[]> { ["Text[0]"] = [chinese] },
                },
            },
            Scripts = new Dictionary<string, ScriptEntry>(),
        });
        var stream = new MemoryStream();
        using (var gzip = new GZipStream(stream, CompressionMode.Compress, leaveOpen: true))
        using (var writer = new StreamWriter(gzip, new UTF8Encoding(false)))
            writer.Write(json);
        stream.Position = 0;

        return TranslationStore.Load([descriptor], ChineseVariant.Traditional, false, _ => stream, new FakePluginLog())!;
    }

    private sealed class ThrowingDriver : IHarnessDriver
    {
        public bool Begin(HarnessCase harnessCase, out string reason)
            => throw new InvalidOperationException("driver boom");
        public HarnessMeasurement Measure(HarnessCase harnessCase) => new();
        public void End(HarnessCase harnessCase) { }
        public void Finish() { }
    }
}
