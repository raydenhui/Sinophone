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
    public void FormatReplacesPlaceholders(string template, object[] values, string expected)
        => Assert.Equal(expected, SinophoneLogFile.Format(template, values));
}
