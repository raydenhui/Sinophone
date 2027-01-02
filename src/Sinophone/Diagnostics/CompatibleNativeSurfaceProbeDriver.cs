#if SINOPHONE_TESTING
using Sinophone.Handlers;

namespace Sinophone.Diagnostics;

/// <summary>
/// Armed probe driver for any compatible-native addon backed by <see cref="DrawNodeSwapper"/>.
/// Measures visible node translation ratio, macro leaks, missing glyphs, and between-frame
/// <c>PostDraw</c> restoration.
/// </summary>
public sealed unsafe class CompatibleNativeSurfaceProbeDriver : IHarnessDriver
{
    private const int MaxSampleTexts = 4;

    private readonly IGameGui _gameGui;
    private readonly IAddonLifecycle _addonLifecycle;
    private readonly string _addonName;
    private readonly PluginLog _log;
    private readonly DrawNodeSwapper _walker = new();
    private readonly IAddonLifecycle.AddonEventDelegate _onPreDraw;
    private readonly List<nint> _preDrawTranslatedNodes = [];

    private bool _listening;
    private ProbeSnapshot? _preDraw;

    public CompatibleNativeSurfaceProbeDriver(
        IGameGui gameGui,
        IAddonLifecycle addonLifecycle,
        string addonName,
        PluginLog log)
    {
        _gameGui = gameGui;
        _addonLifecycle = addonLifecycle;
        _addonName = addonName;
        _log = log;
        _onPreDraw = OnPreDraw;
    }

    /// <summary>When set, a screenshot is requested for each settled case.</summary>
    public HarnessCapture? Capture { get; set; }

    public bool Begin(HarnessCase harnessCase, out string reason)
    {
        _preDraw = null;
        _preDrawTranslatedNodes.Clear();

        if (string.IsNullOrWhiteSpace(_addonName))
        {
            reason = "Pick an addon name first.";
            return false;
        }

        if (!_listening)
        {
            _addonLifecycle.RegisterListener(AddonEvent.PreDraw, _addonName, _onPreDraw);
            _listening = true;
        }

        reason = string.Empty;
        return true;
    }

    private void OnPreDraw(AddonEvent eventType, AddonArgs args)
    {
        HookGuard.Run(
            _log,
            "Compatible-native harness PreDraw",
            (Self: this, Args: args),
            static state => state.Self.CapturePreDraw(state.Args.GetAddonPointer<AtkUnitBase>()));
    }

    private void CapturePreDraw(AtkUnitBase* addon)
    {
        if (addon is null || !addon->IsVisible)
            return;

        _preDrawTranslatedNodes.Clear();
        _preDraw = CaptureSnapshot(addon, _preDrawTranslatedNodes);
    }

    public HarnessMeasurement Measure(HarnessCase harnessCase)
    {
        var addon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(_addonName, 1);
        if (addon is null || !addon->IsVisible)
            return new HarnessMeasurement { Drawn = null };

        var snapshot = _preDraw ?? CaptureSnapshot(addon, recordTranslatedNodes: null);
        if (snapshot is null)
            return new HarnessMeasurement { Drawn = null };

        bool? postDrawRestored = null;
        if (_preDraw is not null && _preDrawTranslatedNodes.Count > 0)
        {
            var allRestored = true;
            var currentNodes = _walker.CollectTextNodes(addon, skipEditableInputs: true, includeNestedListRenderers: true);
            var liveSet = new HashSet<nint>(currentNodes);
            for (var i = 0; i < _preDrawTranslatedNodes.Count; i++)
            {
                var address = _preDrawTranslatedNodes[i];
                if (!liveSet.Contains(address))
                    continue;

                var node = (AtkTextNode*)address;
                var liveText = SeStringNodeText.ReadNodePlainText(node);
                if (NativePageFallbackText.ContainsHan(liveText))
                {
                    allRestored = false;
                    break;
                }
            }

            postDrawRestored = allRestored;
        }

        return new HarnessMeasurement
        {
            Drawn = snapshot.RepresentativeText,
            TranslatedNodes = snapshot.TranslatedNodes,
            TotalNodes = snapshot.TotalNodes,
            MissingGlyphs = snapshot.MissingGlyphs,
            PostDrawRestored = postDrawRestored,
        };
    }

    public void End(HarnessCase harnessCase)
    {
        if (Capture is not null)
            Capture.Request($"compat-{_addonName}-{harnessCase.Id}");
    }

    public void Finish()
    {
        if (!_listening)
            return;

        _listening = false;
        _addonLifecycle.UnregisterListener(AddonEvent.PreDraw, _addonName, _onPreDraw);
        _preDraw = null;
        _preDrawTranslatedNodes.Clear();
    }

    private ProbeSnapshot? CaptureSnapshot(AtkUnitBase* addon, List<nint>? recordTranslatedNodes)
    {
        var nodes = _walker.CollectTextNodes(addon, skipEditableInputs: true, includeNestedListRenderers: true);
        if (nodes.Count == 0)
            return null;

        var totalNodes = 0;
        var translatedNodes = 0;
        var missingGlyphs = 0;
        var sawFontError = false;
        string? macroLeakText = null;
        List<string>? samples = null;

        for (var i = 0; i < nodes.Count; i++)
        {
            var address = nodes[i];
            var node = (AtkTextNode*)address;
            if (!AtkNodeHelpers.IsNodeVisible(node))
                continue;

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            totalNodes++;
            if (macroLeakText is null && HarnessAssertions.HasMacroLeak(text))
                macroLeakText = text;

            if (NativePageFallbackText.ContainsHan(text))
            {
                translatedNodes++;
                recordTranslatedNodes?.Add(address);

                var missing = GlyphProbe.CountMissing(text, node->FontType);
                if (missing < 0)
                    sawFontError = true;
                else
                    missingGlyphs += missing;

                if ((samples?.Count ?? 0) < MaxSampleTexts)
                {
                    samples ??= [];
                    samples.Add(text);
                }
            }
        }

        if (totalNodes == 0)
            return null;

        var representative = macroLeakText
                             ?? (samples is { Count: > 0 }
                                 ? string.Join(" | ", samples)
                                 : $"{translatedNodes}/{totalNodes} nodes");

        return new ProbeSnapshot(
            representative,
            translatedNodes,
            totalNodes,
            sawFontError && missingGlyphs == 0 ? -1 : missingGlyphs);
    }

    private sealed record ProbeSnapshot(
        string RepresentativeText,
        int TranslatedNodes,
        int TotalNodes,
        int MissingGlyphs);
}
#endif
