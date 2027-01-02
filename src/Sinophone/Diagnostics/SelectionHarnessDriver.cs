#if SINOPHONE_TESTING
using System.Text;
using Sinophone.Handlers;

namespace Sinophone.Diagnostics;

/// <summary>
/// Armed driver for the six selection dialogs. Captures text during <c>PreDraw</c> and compares
/// it against between-frame node text in <see cref="Measure"/> to verify both translated display
/// and <c>PostDraw</c> English restoration.
/// </summary>
public sealed unsafe class SelectionHarnessDriver : IHarnessDriver
{
    private static readonly string[] SelectionAddons =
    [
        "SelectYesno",
        "DifficultySelectYesNo",
        "SelectString",
        "SelectIconString",
        "SelectOk",
        "CutSceneSelectString",
    ];

    private readonly IGameGui _gameGui;
    private readonly IAddonLifecycle _addonLifecycle;
    private readonly PluginLog _log;
    private readonly DrawNodeSwapper _walker = new();
    private readonly IAddonLifecycle.AddonEventDelegate _onPreDraw;

    private bool _listening;
    private string? _activeAddonName;
    private PreDrawSnapshot? _preDraw;

    public SelectionHarnessDriver(IGameGui gameGui, IAddonLifecycle addonLifecycle, PluginLog log)
    {
        _gameGui = gameGui;
        _addonLifecycle = addonLifecycle;
        _log = log;
        _onPreDraw = OnPreDraw;
    }

    /// <summary>When set, a screenshot is requested for each settled case.</summary>
    public HarnessCapture? Capture { get; set; }

    public bool Begin(HarnessCase harnessCase, out string reason)
    {
        _activeAddonName = null;
        _preDraw = null;

        if (!_listening)
        {
            for (var i = 0; i < SelectionAddons.Length; i++)
                _addonLifecycle.RegisterListener(AddonEvent.PreDraw, SelectionAddons[i], _onPreDraw);
            _listening = true;
        }

        reason = string.Empty;
        return true;
    }

    private void OnPreDraw(AddonEvent eventType, AddonArgs args)
    {
        HookGuard.Run(
            _log,
            "Selection harness PreDraw",
            (Self: this, Args: args),
            static state => state.Self.CapturePreDraw(state.Args.AddonName, state.Args.GetAddonPointer<AtkUnitBase>()));
    }

    private void CapturePreDraw(string addonName, AtkUnitBase* addon)
    {
        if (addon is null || !addon->IsVisible)
            return;

        if (_activeAddonName is not null && !string.Equals(_activeAddonName, addonName, StringComparison.Ordinal))
            return;

        var snapshot = CaptureSnapshot(addon);
        if (snapshot is null)
            return;

        _activeAddonName = addonName;
        _preDraw = snapshot;
    }

    public HarnessMeasurement Measure(HarnessCase harnessCase)
    {
        var addon = FindOpenAddon(out var addonName);
        if (addon is null || addonName is null)
            return new HarnessMeasurement { Drawn = null };

        var betweenFrame = CaptureSnapshot(addon);
        var preDraw = string.Equals(_activeAddonName, addonName, StringComparison.Ordinal) ? _preDraw : null;

        bool? postDrawRestored = null;
        if (preDraw is not null && NativePageFallbackText.ContainsHan(preDraw.Text) && betweenFrame is not null)
        {
            postDrawRestored = !string.Equals(betweenFrame.Text, preDraw.Text, StringComparison.Ordinal)
                               && !NativePageFallbackText.ContainsHan(betweenFrame.Text);
        }

        var drawnSnapshot = preDraw ?? betweenFrame;
        if (drawnSnapshot is null)
            return new HarnessMeasurement { Drawn = null };

        return new HarnessMeasurement
        {
            Drawn = drawnSnapshot.Text,
            English = postDrawRestored == true ? betweenFrame!.Text : null,
            RenderedLines = HarnessAssertions.ExplicitLines(drawnSnapshot.Text),
            TextWidth = drawnSnapshot.MaxTextWidth,
            TextHeight = drawnSnapshot.MaxTextHeight,
            BoxWidth = drawnSnapshot.MaxBoxWidth,
            BoxHeight = drawnSnapshot.MaxBoxHeight,
            MissingGlyphs = drawnSnapshot.MissingGlyphs,
            PostDrawRestored = postDrawRestored,
        };
    }

    public void End(HarnessCase harnessCase)
    {
        if (Capture is not null)
            Capture.Request($"selection-{harnessCase.Id}");
    }

    public void Finish()
    {
        if (!_listening)
            return;

        _listening = false;
        for (var i = 0; i < SelectionAddons.Length; i++)
            _addonLifecycle.UnregisterListener(AddonEvent.PreDraw, SelectionAddons[i], _onPreDraw);

        _activeAddonName = null;
        _preDraw = null;
    }

    private AtkUnitBase* FindOpenAddon(out string? addonName)
    {
        if (_activeAddonName is not null)
        {
            var active = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(_activeAddonName, 1);
            if (active is not null && active->IsVisible)
            {
                addonName = _activeAddonName;
                return active;
            }
        }

        for (var i = 0; i < SelectionAddons.Length; i++)
        {
            var name = SelectionAddons[i];
            var addon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(name, 1);
            if (addon is not null && addon->IsVisible)
            {
                addonName = name;
                return addon;
            }
        }

        addonName = null;
        return null;
    }

    private PreDrawSnapshot? CaptureSnapshot(AtkUnitBase* addon)
    {
        var nodes = _walker.CollectTextNodes(addon, skipEditableInputs: true, includeNestedListRenderers: true);
        if (nodes.Count == 0)
            return null;

        var builder = new StringBuilder();
        var maxTextWidth = 0;
        var maxTextHeight = 0;
        var maxBoxWidth = 0;
        var maxBoxHeight = 0;
        var missingGlyphs = 0;
        var sawFontError = false;

        for (var i = 0; i < nodes.Count; i++)
        {
            var node = (AtkTextNode*)nodes[i];
            if (!AtkNodeHelpers.IsNodeVisible(node))
                continue;

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (builder.Length > 0)
                builder.Append('\n');
            builder.Append(text);

            ushort tw = 0;
            ushort th = 0;
            node->GetTextDrawSize(&tw, &th);
            if (tw > maxTextWidth)
                maxTextWidth = tw;
            if (th > maxTextHeight)
                maxTextHeight = th;
            if (node->Width > maxBoxWidth)
                maxBoxWidth = node->Width;
            if (node->Height > maxBoxHeight)
                maxBoxHeight = node->Height;

            if (NativePageFallbackText.ContainsHan(text))
            {
                var missing = GlyphProbe.CountMissing(text, node->FontType);
                if (missing < 0)
                    sawFontError = true;
                else
                    missingGlyphs += missing;
            }
        }

        if (builder.Length == 0)
            return null;

        return new PreDrawSnapshot(
            builder.ToString(),
            maxTextWidth,
            maxTextHeight,
            maxBoxWidth,
            maxBoxHeight,
            sawFontError && missingGlyphs == 0 ? -1 : missingGlyphs);
    }

    private sealed record PreDrawSnapshot(
        string Text,
        int MaxTextWidth,
        int MaxTextHeight,
        int MaxBoxWidth,
        int MaxBoxHeight,
        int MissingGlyphs);
}
#endif
