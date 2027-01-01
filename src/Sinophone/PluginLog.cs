namespace Sinophone;

/// <summary>
/// Writes the plugin's own messages through one settings group. Turning the group off
/// hides its detail messages. Warnings and errors always show, so a failure is never
/// silent.
/// </summary>
public readonly struct PluginLog
{
    private readonly IPluginLog _log;
    private readonly Configuration? _configuration;
    private readonly LogCategory _category;

    public PluginLog(IPluginLog log, Configuration configuration, LogCategory category)
    {
        _log = log;
        _configuration = configuration;
        _category = category;
    }

    /// <summary>
    /// Writes every message. Used where no settings are available, such as the test
    /// seams in <see cref="TranslationStore"/>.
    /// </summary>
    public PluginLog(IPluginLog log)
    {
        _log = log;
        _configuration = null;
        _category = LogCategory.Plugin;
    }

    private bool IsCategoryEnabled => _configuration is null || _configuration.IsLogEnabled(_category);

    /// <summary>
    /// True when either the category is enabled in Dalamud logs or the dev session log file is
    /// active, so callers can skip expensive debug formatting when neither sink is listening.
    /// </summary>
    public bool IsEnabled => IsCategoryEnabled || SinophoneLogFile.IsEnabled;

    /// <summary>Per-event detail. Hidden when the group is off.</summary>
    public void Debug(string messageTemplate)
    {
        if (!IsEnabled)
            return;

        if (SinophoneLogFile.IsEnabled)
            SinophoneLogFile.Write(_category, "DEBUG", messageTemplate, []);
        if (IsCategoryEnabled)
            _log.Debug(messageTemplate);
    }

    /// <summary>Per-event detail. Hidden when the group is off.</summary>
    public void Debug<T0>(string messageTemplate, T0 arg0)
    {
        if (!IsEnabled)
            return;

        if (SinophoneLogFile.IsEnabled)
            SinophoneLogFile.Write(_category, "DEBUG", messageTemplate, [arg0!]);
        if (IsCategoryEnabled)
            _log.Debug(messageTemplate, arg0!);
    }

    /// <summary>Per-event detail. Hidden when the group is off.</summary>
    public void Debug<T0, T1>(string messageTemplate, T0 arg0, T1 arg1)
    {
        if (!IsEnabled)
            return;

        if (SinophoneLogFile.IsEnabled)
            SinophoneLogFile.Write(_category, "DEBUG", messageTemplate, [arg0!, arg1!]);
        if (IsCategoryEnabled)
            _log.Debug(messageTemplate, arg0!, arg1!);
    }

    /// <summary>Per-event detail. Hidden when the group is off.</summary>
    public void Debug<T0, T1, T2>(string messageTemplate, T0 arg0, T1 arg1, T2 arg2)
    {
        if (!IsEnabled)
            return;

        if (SinophoneLogFile.IsEnabled)
            SinophoneLogFile.Write(_category, "DEBUG", messageTemplate, [arg0!, arg1!, arg2!]);
        if (IsCategoryEnabled)
            _log.Debug(messageTemplate, arg0!, arg1!, arg2!);
    }

    /// <summary>Per-event detail. Hidden when the group is off.</summary>
    public void Debug(string messageTemplate, params object[] propertyValues)
    {
        if (!IsEnabled)
            return;

        if (SinophoneLogFile.IsEnabled)
            SinophoneLogFile.Write(_category, "DEBUG", messageTemplate, propertyValues);
        if (IsCategoryEnabled)
            _log.Debug(messageTemplate, propertyValues);
    }

    /// <summary>Per-event detail. Hidden when the group is off.</summary>
    public void Debug(Exception? exception, string messageTemplate)
    {
        if (!IsEnabled)
            return;

        if (SinophoneLogFile.IsEnabled)
            SinophoneLogFile.Write(_category, "DEBUG", messageTemplate, [], exception);
        if (IsCategoryEnabled)
            _log.Debug(exception, messageTemplate);
    }

    /// <summary>Per-event detail. Hidden when the group is off.</summary>
    public void Debug<T0>(Exception? exception, string messageTemplate, T0 arg0)
    {
        if (!IsEnabled)
            return;

        if (SinophoneLogFile.IsEnabled)
            SinophoneLogFile.Write(_category, "DEBUG", messageTemplate, [arg0!], exception);
        if (IsCategoryEnabled)
            _log.Debug(exception, messageTemplate, arg0!);
    }

    /// <summary>Per-event detail. Hidden when the group is off.</summary>
    public void Debug(Exception? exception, string messageTemplate, params object[] propertyValues)
    {
        if (!IsEnabled)
            return;

        if (SinophoneLogFile.IsEnabled)
            SinophoneLogFile.Write(_category, "DEBUG", messageTemplate, propertyValues, exception);
        if (IsCategoryEnabled)
            _log.Debug(exception, messageTemplate, propertyValues);
    }

    /// <summary>Once-per-load detail. Hidden when the group is off.</summary>
    public void Info(string messageTemplate)
    {
        if (!IsEnabled)
            return;

        if (SinophoneLogFile.IsEnabled)
            SinophoneLogFile.Write(_category, "INFO", messageTemplate, []);
        if (IsCategoryEnabled)
            _log.Info(messageTemplate);
    }

    /// <summary>Once-per-load detail. Hidden when the group is off.</summary>
    public void Info<T0>(string messageTemplate, T0 arg0)
    {
        if (!IsEnabled)
            return;

        if (SinophoneLogFile.IsEnabled)
            SinophoneLogFile.Write(_category, "INFO", messageTemplate, [arg0!]);
        if (IsCategoryEnabled)
            _log.Info(messageTemplate, arg0!);
    }

    /// <summary>Once-per-load detail. Hidden when the group is off.</summary>
    public void Info<T0, T1>(string messageTemplate, T0 arg0, T1 arg1)
    {
        if (!IsEnabled)
            return;

        if (SinophoneLogFile.IsEnabled)
            SinophoneLogFile.Write(_category, "INFO", messageTemplate, [arg0!, arg1!]);
        if (IsCategoryEnabled)
            _log.Info(messageTemplate, arg0!, arg1!);
    }

    /// <summary>Once-per-load detail. Hidden when the group is off.</summary>
    public void Info<T0, T1, T2>(string messageTemplate, T0 arg0, T1 arg1, T2 arg2)
    {
        if (!IsEnabled)
            return;

        if (SinophoneLogFile.IsEnabled)
            SinophoneLogFile.Write(_category, "INFO", messageTemplate, [arg0!, arg1!, arg2!]);
        if (IsCategoryEnabled)
            _log.Info(messageTemplate, arg0!, arg1!, arg2!);
    }

    /// <summary>Once-per-load detail. Hidden when the group is off.</summary>
    public void Info(string messageTemplate, params object[] propertyValues)
    {
        if (!IsEnabled)
            return;

        if (SinophoneLogFile.IsEnabled)
            SinophoneLogFile.Write(_category, "INFO", messageTemplate, propertyValues);
        if (IsCategoryEnabled)
            _log.Info(messageTemplate, propertyValues);
    }

    /// <summary>Something missing that the plugin works around. Always shown.</summary>
    public void Warning(string messageTemplate, params object[] propertyValues)
    {
        SinophoneLogFile.Write(_category, "WARN", messageTemplate, propertyValues);
        _log.Warning(messageTemplate, propertyValues);
    }

    /// <summary>Something missing that the plugin works around. Always shown.</summary>
    public void Warning(Exception? exception, string messageTemplate, params object[] propertyValues)
    {
        SinophoneLogFile.Write(_category, "WARN", messageTemplate, propertyValues, exception);
        _log.Warning(exception, messageTemplate, propertyValues);
    }

    /// <summary>A feature is broken and the user will notice it. Always shown.</summary>
    public void Error(string messageTemplate, params object[] propertyValues)
    {
        SinophoneLogFile.Write(_category, "ERROR", messageTemplate, propertyValues);
        _log.Error(messageTemplate, propertyValues);
    }

    /// <summary>A feature is broken and the user will notice it. Always shown.</summary>
    public void Error(Exception? exception, string messageTemplate, params object[] propertyValues)
    {
        SinophoneLogFile.Write(_category, "ERROR", messageTemplate, propertyValues, exception);
        _log.Error(exception, messageTemplate, propertyValues);
    }
}
