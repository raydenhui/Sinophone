#if SINOPHONE_TESTING
using FFXIVClientStructs.FFXIV.Client.UI;
using Sinophone.Handlers;

namespace Sinophone.Diagnostics;

/// <summary>
/// Drives the BattleTalk surface through typed <c>UIModule.ShowBattleTalk*</c> calls and reads
/// back the <c>_BattleTalk</c> addon text nodes.
/// </summary>
/// <remarks>
/// Everything here is behind <c>SINOPHONE_TESTING</c> and needs the live game.
/// </remarks>
public sealed unsafe class BattleTalkHarnessDriver : IHarnessDriver
{
    private const string BattleTalkAddonName = "_BattleTalk";

    private readonly IGameGui _gameGui;
    private readonly HarnessBattleTalkStyle _style;
    private readonly PluginLog _log;
    private readonly DrawNodeSwapper _walker = new();
    private readonly HarnessLineTracker _tracker = new();

    public BattleTalkHarnessDriver(IGameGui gameGui, HarnessBattleTalkStyle style, PluginLog log)
    {
        _gameGui = gameGui;
        _style = style;
        _log = log;
    }

    /// <summary>When set, a screenshot is requested for each settled case.</summary>
    public HarnessCapture? Capture { get; set; }

    public bool Begin(HarnessCase harnessCase, out string reason)
    {
        var uiModule = UIModule.Instance();
        if (uiModule is null)
        {
            reason = "UIModule is not ready yet.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(harnessCase.English))
        {
            reason = "The case has no text.";
            return false;
        }

        var speaker = string.IsNullOrWhiteSpace(harnessCase.Name) ? "Alphinaud" : harnessCase.Name;
        var duration = harnessCase.HasTag("queued") ? 3.5f : 5.0f;
        _tracker.Reset(harnessCase.English);

        try
        {
            switch (_style)
            {
                case HarnessBattleTalkStyle.Image:
                    uiModule->ShowBattleTalkImage(speaker, harnessCase.English, duration, 0u, 0, 0, 0u);
                    break;
                case HarnessBattleTalkStyle.Sound:
                    uiModule->ShowBattleTalkSound(speaker, harnessCase.English, duration, 0, 0);
                    break;
                default:
                    uiModule->ShowBattleTalk(speaker, harnessCase.English, duration, 0);
                    break;
            }

            reason = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Testing tab: could not call ShowBattleTalk ({Style}).", _style);
            reason = $"Could not show BattleTalk: {ex.Message}";
            return false;
        }
    }

    public HarnessMeasurement Measure(HarnessCase harnessCase)
    {
        var addon = (AtkUnitBase*)_gameGui.GetAddonByName<AtkUnitBase>(BattleTalkAddonName, 1);
        if (addon is null || !addon->IsVisible)
        {
            return new HarnessMeasurement
            {
                Drawn = null,
                English = harnessCase.English,
                Expected = harnessCase.ExpectedChinese,
            };
        }

        var speaker = string.IsNullOrWhiteSpace(harnessCase.Name) ? "Alphinaud" : harnessCase.Name;
        var nodes = _walker.CollectTextNodes(addon);
        AtkTextNode* bestNode = null;
        var bestText = string.Empty;
        AtkTextNode* fallbackNode = null;
        var fallbackText = string.Empty;

        for (var i = 0; i < nodes.Count; i++)
        {
            var node = (AtkTextNode*)nodes[i];
            if (!AtkNodeHelpers.IsNodeVisible(node))
                continue;

            var text = SeStringNodeText.ReadNodePlainText(node);
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (fallbackNode is null || text.Length > fallbackText.Length)
            {
                fallbackNode = node;
                fallbackText = text;
            }

            if (string.Equals(text.Trim(), speaker, StringComparison.OrdinalIgnoreCase))
                continue;

            if (bestNode is null || text.Length > bestText.Length)
            {
                bestNode = node;
                bestText = text;
            }
        }

        var targetNode = bestNode is not null ? bestNode : fallbackNode;
        var drawn = bestNode is not null ? bestText : fallbackText;
        if (targetNode is null || string.IsNullOrWhiteSpace(drawn))
        {
            return new HarnessMeasurement
            {
                Drawn = null,
                English = harnessCase.English,
                Expected = harnessCase.ExpectedChinese,
            };
        }

        _tracker.Observe(drawn);
        ushort textWidth = 0;
        ushort textHeight = 0;
        targetNode->GetTextDrawSize(&textWidth, &textHeight);

        return new HarnessMeasurement
        {
            Drawn = drawn,
            English = harnessCase.English,
            Expected = harnessCase.ExpectedChinese,
            RenderedLines = HarnessAssertions.ExplicitLines(drawn),
            TextWidth = textWidth,
            TextHeight = textHeight,
            BoxWidth = targetNode->Width,
            BoxHeight = targetNode->Height,
            Reverts = _tracker.Reverts,
            MissingGlyphs = GlyphProbe.CountMissing(drawn, targetNode->FontType),
        };
    }

    public void End(HarnessCase harnessCase)
    {
        if (Capture is not null)
            Capture.Request($"battletalk-{harnessCase.Id}");
    }

    public void Finish()
    {
        // _BattleTalk closes on its own after the duration expires.
    }
}
#endif
