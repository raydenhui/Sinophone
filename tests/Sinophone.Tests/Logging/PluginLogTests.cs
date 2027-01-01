using Serilog.Events;

namespace Sinophone.Tests;

public class PluginLogTests
{
    [Fact]
    public void Debug_Writes_WhenTheGroupIsOn()
    {
        var sink = new FakePluginLog();
        var log = new PluginLog(sink, new Configuration(), LogCategory.NamePlates);

        log.Debug("Native name: {English} -> {Chinese}.", "Mytesyn", "米泰辛");

        Assert.True(sink.Contains(LogEventLevel.Debug, "Native name"));
    }

    [Fact]
    public void Debug_Drops_WhenTheGroupIsOff()
    {
        var configuration = new Configuration { LogNamePlates = false };
        var sink = new FakePluginLog();
        var log = new PluginLog(sink, configuration, LogCategory.NamePlates);

        log.Debug("Native name: {English} -> {Chinese}.", "Mytesyn", "米泰辛");

        Assert.Empty(sink.Entries);
    }

    [Fact]
    public void Info_Drops_WhenTheGroupIsOff()
    {
        var configuration = new Configuration { LogData = false };
        var sink = new FakePluginLog();
        var log = new PluginLog(sink, configuration, LogCategory.Data);

        log.Info("Loaded {Count} lines.", 1);

        Assert.Empty(sink.Entries);
    }

    [Fact]
    public void GroupsAreIndependent()
    {
        var configuration = new Configuration { LogDialogue = false };
        var sink = new FakePluginLog();

        new PluginLog(sink, configuration, LogCategory.Dialogue).Debug("hidden");
        new PluginLog(sink, configuration, LogCategory.Data).Debug("shown");

        var entry = Assert.Single(sink.Entries);
        Assert.Equal("shown", entry.Message);
    }

    [Fact]
    public void Warning_And_Error_AlwaysWrite()
    {
        var configuration = new Configuration { LogData = false };
        var sink = new FakePluginLog();
        var log = new PluginLog(sink, configuration, LogCategory.Data);

        log.Warning("No data for this line.");
        log.Error("The artifact is broken.");

        Assert.True(sink.Contains(LogEventLevel.Warning, "No data for this line"));
        Assert.True(sink.Contains(LogEventLevel.Error, "The artifact is broken"));
    }

    [Fact]
    public void WithoutConfiguration_EveryMessageWrites()
    {
        var sink = new FakePluginLog();
        var log = new PluginLog(sink);

        log.Debug("detail");
        log.Info("summary");

        Assert.Contains(sink.Entries, e => e.Level == LogEventLevel.Debug && e.Message == "detail");
        Assert.Contains(sink.Entries, e => e.Level == LogEventLevel.Information && e.Message == "summary");
    }

    [Fact]
    public void GenericOverloads_DropWhenDisabled_AndWriteWhenEnabled()
    {
        var disabled = new Configuration { LogData = false };
        var disabledSink = new FakePluginLog();
        var disabledLog = new PluginLog(disabledSink, disabled, LogCategory.Data);

        disabledLog.Debug("zero");
        disabledLog.Debug("one {A}", 1);
        disabledLog.Debug("two {A} {B}", 1, "x");
        disabledLog.Debug("three {A} {B} {C}", 1, "x", true);
        disabledLog.Debug(new InvalidOperationException("boom"), "err0");
        disabledLog.Debug(new InvalidOperationException("boom"), "err1 {A}", 42);
        disabledLog.Info("izero");
        disabledLog.Info("ione {A}", 2);
        disabledLog.Info("itwo {A} {B}", 2, "y");
        disabledLog.Info("ithree {A} {B} {C}", 2, "y", false);
        Assert.Empty(disabledSink.Entries);

        var enabledSink = new FakePluginLog();
        var enabledLog = new PluginLog(enabledSink, new Configuration(), LogCategory.Data);
        enabledLog.Debug("zero");
        enabledLog.Debug("{A}", 1);
        enabledLog.Debug("{A}{B}", 1, "x");
        enabledLog.Debug("{A}{B}{C}", 1, "x", true);
        enabledLog.Debug(new InvalidOperationException("boom"), "err0");
        enabledLog.Debug(new InvalidOperationException("boom"), "{A}", 42);
        enabledLog.Info("izero");
        enabledLog.Info("{A}", 2);
        enabledLog.Info("{A}{B}", 2, "y");
        enabledLog.Info("{A}{B}{C}", 2, "y", false);

        Assert.Equal(10, enabledSink.Entries.Count);
        Assert.Equal(2, enabledSink.Exceptions.Count(e => e is InvalidOperationException));
        Assert.True(enabledSink.Contains(LogEventLevel.Debug, "1"));
        Assert.True(enabledSink.Contains(LogEventLevel.Debug, "1xtrue"));
        Assert.True(enabledSink.Contains(LogEventLevel.Debug, "42"));
        Assert.True(enabledSink.Contains(LogEventLevel.Information, "2yfalse"));
    }
}
