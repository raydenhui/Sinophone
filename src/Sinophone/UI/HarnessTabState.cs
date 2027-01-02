using Sinophone.Diagnostics;

namespace Sinophone.UI;

/// <summary>
/// What the Testing tab remembers between frames: which sub-tab is open, what the last
/// pick was, and the controls of a run being set up. Keeping it apart from the window means
/// the tab's decisions are plain state a test can set up without ImGui.
/// </summary>
public sealed class HarnessTabState
{
    /// <summary>
    /// Where the tab is drawn. Listed here so the order can be tested; the tab bar itself reads
    /// this array, so adding a surface means one entry, not a new switch on a string.
    /// </summary>
    public static readonly string[] SubTabs =
    [
        "Runs",
        "Talk",
        "Chat bubbles",
        "Battle talk",
        "Selection",
        "Compatible native",
        "Native text",
        "Talk probe",
        "Identity probe",
        "Native page",
        "Results",
    ];

    /// <summary>Common compatible-native addons offered in the probe picker.</summary>
    public static readonly string[] CompatibleNativeAddons =
    [
        "Journal",
        "ContentsFinder",
        "Shop",
        "TelepotTown",
        "Character",
        "ActionMenu",
        "ItemDetail",
        "JournalAccept",
        "JournalResult",
        "SelectYesno",
    ];

    /// <summary>How many cases a store-backed run builds.</summary>
    public int CaseLimit { get; set; } = HarnessCatalog.DefaultSampleSize;

    /// <summary>Build cases from the loaded store instead of the fixed ones.</summary>
    public bool UseStoreCases { get; set; } = true;

    /// <summary>Take a screenshot for each case.</summary>
    public bool CaptureFrames { get; set; }

    /// <summary>Write the case's English line into Talk instead of waiting for the developer.</summary>
    public bool InjectTalkLines { get; set; } = true;

    /// <summary>Which BattleTalk entry point a run calls.</summary>
    public HarnessBattleTalkStyle BattleTalkStyle { get; set; } = HarnessBattleTalkStyle.Plain;

    /// <summary>When true, run only the two-line queued BattleTalk sequence.</summary>
    public bool BattleTalkQueuedOnly { get; set; }

    /// <summary>Selected row in <see cref="CompatibleNativeAddons"/>.</summary>
    public int CompatibleNativeAddonIndex { get; set; }

    /// <summary>Selected addon name for the compatible-native probe, clamped safely.</summary>
    public string SelectedCompatibleNativeAddon
        => CompatibleNativeAddonIndex >= 0 && CompatibleNativeAddonIndex < CompatibleNativeAddons.Length
            ? CompatibleNativeAddons[CompatibleNativeAddonIndex]
            : CompatibleNativeAddons[0];

    /// <summary>Verify that original English text returns after PostDraw on the probed addon.</summary>
    public bool CompatibleNativeCheckPostDrawRestore { get; set; } = true;

    /// <summary>Selected row in the bubble target list.</summary>
    public int TargetIndex { get; set; }

    /// <summary>The targets listed the last time the picker was refreshed.</summary>
    public List<HarnessBubbleTarget> Targets { get; } = [];

    /// <summary>
    /// Picker labels for <see cref="Targets"/>. Kept here so the draw code does not build the
    /// array on every frame while the tab is open.
    /// </summary>
    public string[] TargetLabels { get; private set; } = [];

    /// <summary>Replaces the picker's targets and keeps the selected row in range.</summary>
    public void SetTargets(IEnumerable<HarnessBubbleTarget> targets)
    {
        Targets.Clear();
        Targets.AddRange(targets);
        TargetLabels = Targets.Select(static target => $"{target.Name} ({target.Kind})").ToArray();
        TargetIndex = Math.Clamp(TargetIndex, 0, Math.Max(0, Targets.Count - 1));
    }

    /// <summary>Report path from the last run, when it was written.</summary>
    public string? LastReportPath { get; set; }

    /// <summary>The sentence shown for the last action the tab took.</summary>
    public string LastResult { get; set; } = "No run yet.";

    /// <summary>The target picked for a bubble run, or an unusable one when none is picked.</summary>
    public HarnessBubbleTarget SelectedTarget
        => TargetIndex >= 0 && TargetIndex < Targets.Count
            ? Targets[TargetIndex]
            : default;

    /// <summary>
    /// True when a run may start. A run cannot overlap another, and there must be a case to run.
    /// </summary>
    public static bool CanStart(bool alreadyRunning, int caseCount)
        => !alreadyRunning && caseCount > 0;

    /// <summary>
    /// The sentence to show after asking for a start, given what the tab could do. Kept here so
    /// the wording is tested rather than written inline in a draw method.
    /// </summary>
    public static string StartResult(bool started, bool alreadyRunning, int caseCount)
    {
        if (started)
            return $"Started a run of {caseCount} case(s).";

        if (alreadyRunning)
            return "A run is already in flight. Cancel it first.";

        return caseCount == 0
            ? "No cases to run. Load translation data first, or turn off store cases."
            : "Could not start the run.";
    }
}
