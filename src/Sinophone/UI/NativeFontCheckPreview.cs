using FFXIVClientStructs.FFXIV.Client.UI;

namespace Sinophone.UI;

/// <summary>
/// Shows a live native FFXIV notification window (<c>_TextGimmickHint</c>) containing
/// Traditional and Simplified Chinese text so the user can directly verify whether the
/// game font renders Chinese glyphs instead of missing-glyph marks.
/// </summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed unsafe class NativeFontCheckPreview : IDisposable
{
    public const string AddonName = "_TextGimmickHint";

    public const string SampleText =
        "Sinophone 字型測試 / 字体测试\n" +
        "繁體中文：你好，艾歐澤亞！歡迎來到最終幻想XIV。\n" +
        "简体中文：你好，艾欧泽亚！欢迎来到最终幻想XIV。";

    private const int DurationDeciseconds = 100;
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(7.5);
    private static readonly TimeSpan ActiveWindowLifetime = TimeSpan.FromSeconds(DurationDeciseconds / 10.0 + 2.0);

    private readonly IClientState _clientState;
    private readonly IGameGui _gameGui;
    private readonly PluginLog _log;

    private DateTime _lastShownUtc;

    public NativeFontCheckPreview(IClientState clientState, IGameGui gameGui, PluginLog log)
    {
        _clientState = clientState;
        _gameGui = gameGui;
        _log = log;
    }

    public bool IsActive { get; private set; }

    public bool CanShowNativeWindow
    {
        get
        {
            try
            {
                return _clientState.IsLoggedIn;
            }
            catch
            {
                return false;
            }
        }
    }

    public bool Show()
    {
        var shown = TriggerHint(logAction: true);
        IsActive = shown;
        return shown;
    }

    public void Tick()
    {
        if (!IsActive || !CanShowNativeWindow)
            return;

        if (DateTime.UtcNow - _lastShownUtc < RefreshInterval)
            return;

        TriggerHint(logAction: false);
    }

    public void Hide()
    {
        if (!IsActive)
            return;

        var withinLifetime = DateTime.UtcNow - _lastShownUtc < ActiveWindowLifetime;
        IsActive = false;

        if (!withinLifetime)
            return;

        try
        {
            var addon = (AtkUnitBase*)_gameGui.GetAddonByName(AddonName, 1).Address;
            if (addon is not null)
                addon->Close(true);
        }
        catch (Exception ex)
        {
            _log.Debug("Could not close native font preview addon: {Error}", ex.Message);
        }
    }

    private bool TriggerHint(bool logAction)
    {
        if (!CanShowNativeWindow)
            return false;

        try
        {
            var atkModule = RaptureAtkModule.Instance();
            if (atkModule is null)
                return false;

            atkModule->ShowTextGimmickHint(
                SampleText,
                RaptureAtkModule.TextGimmickHintStyle.Info,
                DurationDeciseconds);

            var addon = (AtkUnitBase*)_gameGui.GetAddonByName(AddonName, 1).Address;
            if (addon is not null && !addon->IsVisible && addon->VisibilityState != AtkUnitBaseVisibilityState.Show)
                addon->Show(false, 0);

            _lastShownUtc = DateTime.UtcNow;

            if (logAction)
            {
                _log.Debug(
                    "Displayed native font check hint window (addonPresent={Present}, visible={Visible}).",
                    addon is not null,
                    addon is not null && addon->IsVisible);
            }

            return true;
        }
        catch (Exception ex)
        {
            if (logAction)
                _log.Warning(ex, "Failed to display native font check window.");

            return false;
        }
    }

    public void Dispose() => Hide();
}
