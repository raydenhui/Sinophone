namespace Sinophone.Tests;

public class SinophoneLogFileTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"sinophone-log-{Guid.NewGuid():N}");

    public void Dispose()
    {
        SinophoneLogFile.Stop();
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void WritesEveryLevelToItsOwnFile()
    {
        var path = SinophoneLogFile.Start(_directory, "test session");
        var configuration = new Configuration { LogPlugin = false };
        var log = new PluginLog(new FakePluginLog(), configuration, LogCategory.Plugin);

        log.Debug("Line {Value}", "one");
        log.Info("Ready");
        log.Warning("Missing {Name}", "thing");
        log.Error("Broken");

        SinophoneLogFile.Stop();

        var text = File.ReadAllText(path);
        Assert.Contains("test session", text);
        Assert.Contains("[Plugin] [DEBUG] Line one", text);
        Assert.Contains("[Plugin] [INFO] Ready", text);
        Assert.Contains("[Plugin] [WARN] Missing thing", text);
        Assert.Contains("[Plugin] [ERROR] Broken", text);
    }

    [Theory]
    [InlineData("Line {Value}", new object[] { "one" }, "Line one")]
    [InlineData("No values", new object[0], "No values")]
    [InlineData("Two {A} {B}", new object[] { 1, 2 }, "Two 1 2")]
    [InlineData("Missing {A} {B}", new object[] { "only" }, "Missing only {B}")]
    [InlineData("Extra {A}", new object[] { "one", "two" }, "Extra one")]
    public void FormatReplacesPlaceholders(string template, object[] values, string expected)
        => Assert.Equal(expected, SinophoneLogFile.Format(template, values));

    [Fact]
    public void Format_TreatsNullValuesAsEmptyString()
        => Assert.Equal("A= B=ok", SinophoneLogFile.Format("A={A} B={B}", [null!, "ok"]));

    [Fact]
    public void Write_FormatsExceptions_IsNoOpWhileStopped_AndStartStopAreSafeTwice()
    {
        // Writing while stopped must be a no-op and not throw.
        SinophoneLogFile.Stop();
        SinophoneLogFile.Stop();
        Assert.False(SinophoneLogFile.IsEnabled);
        SinophoneLogFile.Write(LogCategory.Data, "INFO", "ignored", []);

        var dirA = Path.Combine(_directory, "a");
        var dirB = Path.Combine(_directory, "b");
        var pathA = SinophoneLogFile.Start(dirA, "session A");
        Assert.True(SinophoneLogFile.IsEnabled);
        Assert.Equal(pathA, SinophoneLogFile.Path);

        SinophoneLogFile.Write(
            LogCategory.Data,
            "ERROR",
            "Failed {Op}",
            ["load"],
            new InvalidOperationException("boom"));

        // Starting a second session flushes and closes the first cleanly.
        var pathB = SinophoneLogFile.Start(dirB, "session B");
        SinophoneLogFile.Write(LogCategory.Plugin, "INFO", "second", []);
        SinophoneLogFile.Stop();
        SinophoneLogFile.Stop();

        Assert.False(SinophoneLogFile.IsEnabled);
        var textA = File.ReadAllText(pathA);
        Assert.Contains("session A", textA);
        Assert.Contains("[Data] [ERROR] Failed load | InvalidOperationException: boom", textA);

        var textB = File.ReadAllText(pathB);
        Assert.Contains("session B", textB);
        Assert.Contains("[Plugin] [INFO] second", textB);
    }
}
