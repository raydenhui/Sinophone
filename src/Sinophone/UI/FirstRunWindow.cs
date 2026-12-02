using Action = System.Action;
using Sinophone.Display;

namespace Sinophone.UI;

/// <summary>The one-time setup window. It applies a profile and can be reopened.</summary>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed class FirstRunWindow : Window
{
    private readonly Configuration _configuration;
    private readonly InterfaceText _text;
    private readonly FontManager _fontManager;
    private readonly PluginLog _log;
    private readonly Action _applySettings;
    private FirstRunProfile _profile = FirstRunProfile.NativeStory;

    public FirstRunWindow(
        Configuration configuration,
        InterfaceText text,
        FontManager fontManager,
        PluginLog log,
        Action applySettings)
        : base("Sinophone setup###SinophoneFirstRun", ImGuiWindowFlags.NoCollapse)
    {
        _configuration = configuration;
        _text = text;
        _fontManager = fontManager;
        _log = log;
        _applySettings = applySettings;

        Size = new Vector2(560f, 560f);
        SizeCondition = ImGuiCond.FirstUseEver;
        AllowPinning = false;
        ShowCloseButton = true;
        RespectCloseHotkey = true;
    }

    public void Open()
    {
        IsOpen = true;
        _log.Info("First-run setup opened.");
    }

    public override void Draw()
    {
        _fontManager.EnsureUiFont();
        var uiFont = _fontManager.UiHandle;
        using var font = uiFont is { Available: true } ? uiFont.Push() : null;

        var text = _text.Strings;
        ImGui.TextWrapped(text.FirstRunIntro);
        ImGui.TextWrapped(text.FirstRunFontHint);

        Section(text.FirstRunNativeStory);
        ProfileChoice(text.FirstRunNativeStory, FirstRunProfile.NativeStory, text.FirstRunNativeStoryHint);
        ProfileChoice(text.FirstRunNativeText, FirstRunProfile.NativeText, text.FirstRunNativeTextHint);
        ProfileChoice(text.FirstRunOverlay, FirstRunProfile.Overlay, text.FirstRunOverlayHint);

        ImGui.Spacing();
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 0.72f, 0.35f, 1f));
        ImGui.TextWrapped(text.FirstRunWarning);
        ImGui.PopStyleColor();
        ImGui.TextDisabled(text.FirstRunRestart);

        ImGui.Spacing();
        if (ImGui.Button(text.FirstRunApply))
        {
            FirstRunProfiles.Apply(_configuration, _profile);
            _log.Info("First-run profile selected: {Profile}.", _profile);
            _applySettings();
            IsOpen = false;
        }

        ImGui.SameLine();
        if (ImGui.Button(text.FirstRunLater))
        {
            FirstRunProfiles.Apply(_configuration, FirstRunProfile.Overlay);
            _configuration.FirstRunCompleted = false;
            _log.Info("First-run setup deferred; Overlay profile applied.");
            _applySettings();
            IsOpen = false;
        }
    }

    private void ProfileChoice(string label, FirstRunProfile profile, string hint)
    {
        if (ImGui.RadioButton(label, _profile == profile))
            _profile = profile;

        ImGui.Indent();
        ImGui.TextDisabled(hint);
        ImGui.Unindent();
    }

    private static void Section(string label)
    {
        ImGui.Spacing();
        ImGui.TextColored(new Vector4(1f, 0.82f, 0.38f, 1f), label);
    }
}
