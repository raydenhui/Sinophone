using System.Diagnostics.CodeAnalysis;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Sinophone.Display;

namespace Sinophone.UI;

/// <summary>
/// Manages a fixed pool of lightweight Dalamud windows that draw quick-toggle pill buttons
/// anchored to supported compatible-native game windows.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed unsafe class QuickToggleOverlay
{
    private const int PoolSize = 16;
    private const int MaxTrackedCandidates = 64;
    private const int MaxParentHops = 16;

    private static readonly byte[] AddonCursorNameUtf8 = "AddonCursor"u8.ToArray();
    private static readonly byte[] GuildLeveNameUtf8 = "GuildLeve"u8.ToArray();
    private static readonly byte[] ChatLogPanelPrefixUtf8 = "ChatLogPanel_"u8.ToArray();

    private readonly Configuration _configuration;
    private readonly InterfaceText _interfaceText;
    private readonly FontManager _fontManager;
    private readonly IGameGui _gameGui;
    private readonly IUiBuilder _uiBuilder;
    private readonly PluginLog? _log;
    private readonly QuickToggleButtonWindow[] _slots;

    private readonly List<OccluderInfo> _occluders = new(64);
    private readonly List<ActiveCandidate> _candidates = new(PoolSize);
    private readonly List<ActiveCandidate> _visibleCandidates = new(PoolSize);
    private readonly bool[] _slotUsed = new bool[PoolSize];
    private readonly bool[] _candidateMatched = new bool[MaxTrackedCandidates];

    private static readonly Comparison<ActiveCandidate> CandidateZOrderDesc = static (a, b) =>
        QuickToggleAnchorLayout.CompareZOrderDescending(a.DepthLayer, a.DrawOrderIndex, b.DepthLayer, b.DrawOrderIndex);

    private float _cachedScale = -1f;
    private bool _cachedCjkFontAvailable;
    private IFontHandle? _cachedCjkFontHandle;
    private Vector2 _cachedButtonSize;
    private bool _loggedPrepareError;

    public QuickToggleOverlay(
        Configuration configuration,
        InterfaceText interfaceText,
        FontManager fontManager,
        IGameGui gameGui,
        IUiBuilder uiBuilder,
        System.Action<ulong> onToggle,
        IPluginLog? log = null)
    {
        _configuration = configuration;
        _interfaceText = interfaceText;
        _fontManager = fontManager;
        _gameGui = gameGui;
        _uiBuilder = uiBuilder;
        _log = log is not null ? new PluginLog(log, configuration, LogCategory.Plugin) : null;

        _slots = new QuickToggleButtonWindow[PoolSize];
        for (var i = 0; i < PoolSize; i++)
            _slots[i] = new QuickToggleButtonWindow(i, _interfaceText, _fontManager, onToggle);
    }

    /// <summary>Registers all pooled button windows in <paramref name="windowSystem"/> once at startup.</summary>
    public void RegisterWindows(WindowSystem windowSystem)
    {
        for (var i = 0; i < _slots.Length; i++)
            windowSystem.AddWindow(_slots[i]);
    }

    /// <summary>
    /// Scans visible game addons once per frame before <see cref="WindowSystem.Draw"/> and updates
    /// the pooled button windows with viewport-local positions and stable addon-id slot pins.
    /// </summary>
    public void PrepareFrame()
    {
        if (!_configuration.Enabled
            || !_configuration.ShowQuickToggleButton
            || _configuration.PageAllSheets
            || _gameGui.GameUiHidden
            || _uiBuilder.CutsceneActive)
        {
            DeactivateAllSlots();
            return;
        }

        try
        {
            var atkModule = RaptureAtkModule.Instance();
            if (atkModule is null || !atkModule->IsUiVisible)
            {
                DeactivateAllSlots();
                return;
            }

            var unitManager = RaptureAtkUnitManager.Instance();
            if (unitManager is null || unitManager->IsEditingHudLayout || unitManager->IsUiFading)
            {
                DeactivateAllSlots();
                return;
            }

            var viewport = ImGuiHelpers.MainViewport;
            var viewportW = viewport.Size.X;
            var viewportH = viewport.Size.Y;
            if (viewportW <= 0f || viewportH <= 0f)
            {
                DeactivateAllSlots();
                return;
            }

            var stage = AtkStage.Instance();
            var screenW = stage is not null && stage->ScreenSize.Width > 0 ? (float)stage->ScreenSize.Width : viewportW;
            var screenH = stage is not null && stage->ScreenSize.Height > 0 ? (float)stage->ScreenSize.Height : viewportH;

            _fontManager.EnsureCjkUiFont();
            var buttonSize = GetCachedButtonSize();

            _occluders.Clear();
            _candidates.Clear();
            _visibleCandidates.Clear();

            var cursorAddon = (AtkUnitBase*)unitManager->AddonCursor;
            var operationGuideAddon = (AtkUnitBase*)unitManager->AddonOperationGuide;
            var filterAddon = (AtkUnitBase*)unitManager->AddonFilter;
            var filterSystemAddon = (AtkUnitBase*)unitManager->AddonFilterSystem;
            var dragDropAddon = (AtkUnitBase*)unitManager->AddonDragDrop;
            var corner = _configuration.QuickTogglePosition;
            var runtimeState = QuickToggleRuntime.State;

            ref var loaded = ref unitManager->AtkUnitManager.AllLoadedUnitsList;
            var entries = loaded.Entries;
            var count = Math.Min((int)loaded.Count, entries.Length);

            for (var i = 0; i < count; i++)
            {
                var addon = entries[i].Value;
                if (addon is null
                    || !addon->IsReady
                    || (addon->VisibilityState & AtkUnitBaseVisibilityState.Show) == 0
                    || addon->RootNode is null
                    || !addon->RootNode->IsVisible()
                    || addon->Scale <= 0f)
                {
                    continue;
                }

                if (!TryGetAddonBounds(addon, out var minX, out var minY, out var maxX, out var maxY))
                    continue;

                var rect = QuickToggleAnchorLayout.ConvertGameBoundsToViewportLocal(
                    minX,
                    minY,
                    maxX,
                    maxY,
                    screenW,
                    screenH,
                    viewportW,
                    viewportH);

                if (!rect.IsValid)
                    continue;

                var nameBytes = TrimNullTerminated(addon->Name);
                var depthLayer = (byte)addon->DepthLayer;

                if (addon->WindowNode is not null
                    && addon->WindowNode->AtkResNode.IsVisible()
                    && addon != cursorAddon
                    && addon != operationGuideAddon
                    && addon != filterAddon
                    && addon != filterSystemAddon
                    && addon != dragDropAddon
                    && !nameBytes.SequenceEqual(AddonCursorNameUtf8)
                    && !QuickToggleAnchorLayout.IsFullscreenOverlay(in rect, viewportW, viewportH))
                {
                    _occluders.Add(new OccluderInfo(
                        rect,
                        addon->Id,
                        addon->HostId,
                        addon->ParentId,
                        depthLayer,
                        addon->DrawOrderIndex));
                }

                if (!QuickTogglePolicy.TryFindAddon(nameBytes, out var entry))
                    continue;

                if (entry.RequiresStandaloneOrGuildLeveJournalDetail && !AllowJournalDetail(addon, unitManager))
                    continue;

                if (entry.SuppressWhenBuddyInspect)
                {
                    var inspect = AgentInspect.Instance();
                    if (inspect is not null && inspect->IsBuddyInspect)
                        continue;
                }

                if (nameBytes.StartsWith(ChatLogPanelPrefixUtf8) && ((AddonChatLogPanel*)addon)->IsResizing)
                    continue;

                var windowState = QuickTogglePolicy.EvaluateWindow(_configuration, runtimeState, entry.Surfaces);
                if (!windowState.Visible)
                    continue;

                var placement = QuickToggleAnchorLayout.ComputePosition(
                    in rect,
                    buttonSize.X,
                    buttonSize.Y,
                    corner,
                    addon->Scale,
                    viewportW,
                    viewportH);

                _candidates.Add(new ActiveCandidate(
                    addon->Id,
                    depthLayer,
                    addon->DrawOrderIndex,
                    placement,
                    entry,
                    windowState));
            }

            for (var i = 0; i < _candidates.Count; i++)
            {
                var candidate = _candidates[i];
                var buttonRect = candidate.Placement.ToRect(buttonSize.X, buttonSize.Y);
                if (IsOccludedByHigherAddon(in buttonRect, candidate.AddonId, candidate.DepthLayer, candidate.DrawOrderIndex))
                    continue;

                if (_visibleCandidates.Count < MaxTrackedCandidates)
                    _visibleCandidates.Add(candidate);
            }

            AssignSlots(buttonSize);
            _loggedPrepareError = false;
        }
        catch (Exception ex)
        {
            if (!_loggedPrepareError)
            {
                _loggedPrepareError = true;
                _log?.Warning(ex, "Quick-toggle overlay frame scan failed; hiding buttons until the next clean frame.");
            }

            DeactivateAllSlots();
        }
    }

    private static bool TryGetAddonBounds(
        AtkUnitBase* addon,
        out float minX,
        out float minY,
        out float maxX,
        out float maxY)
    {
        var windowNode = addon->WindowNode;
        var targetNode = windowNode is not null
                         && windowNode->AtkResNode.IsVisible()
                         && windowNode->AtkResNode.Width > 0
                         && windowNode->AtkResNode.Height > 0
            ? &windowNode->AtkResNode
            : addon->RootNode;

        GetNodePositionAndScale(targetNode, addon->RootNode, out var pos, out var scale, out var reachedRoot);

        if (!reachedRoot)
        {
            pos *= addon->Scale;
            pos += new Vector2(addon->X, addon->Y);
        }
        else if (targetNode == addon->RootNode && pos.X == 0f && pos.Y == 0f && (addon->X != 0 || addon->Y != 0))
        {
            pos = new Vector2(addon->X, addon->Y);
        }

        var sx = scale.X > 0f ? scale.X : addon->Scale;
        var sy = scale.Y > 0f ? scale.Y : addon->Scale;
        var width = targetNode->Width * sx;
        var height = targetNode->Height * sy;

        if (width <= 0f || height <= 0f)
        {
            pos = new Vector2(addon->X, addon->Y);
            width = addon->GetScaledWidth(true);
            height = addon->GetScaledHeight(true);
        }

        minX = pos.X;
        minY = pos.Y;
        maxX = pos.X + width;
        maxY = pos.Y + height;
        return width > 0f && height > 0f;
    }

    private static void GetNodePositionAndScale(
        AtkResNode* node,
        AtkResNode* rootNode,
        out Vector2 position,
        out Vector2 scale,
        out bool reachedRoot)
    {
        position = new Vector2(node->X, node->Y);
        scale = new Vector2(node->ScaleX, node->ScaleY);
        var cur = node;
        reachedRoot = cur == rootNode;
        var hops = 0;

        while (cur->ParentNode is not null && hops < MaxParentHops)
        {
            var parent = cur->ParentNode;
            var parentScale = new Vector2(parent->ScaleX, parent->ScaleY);
            position *= parentScale;
            position += new Vector2(parent->X, parent->Y);
            scale *= parentScale;
            cur = parent;
            if (cur == rootNode)
                reachedRoot = true;
            hops++;
        }
    }

    private bool AllowJournalDetail(AtkUnitBase* addon, RaptureAtkUnitManager* unitManager)
    {
        var hostId = addon->HostId;
        var parentId = addon->ParentId;
        if (hostId == 0 && parentId == 0)
            return !JournalDetailHost.IsDutyOwned(JournalDetailHost.ResolveOwner(addon, _gameGui));

        if (hostId != 0 && IsAddonNamed(unitManager->GetAddonById(hostId), GuildLeveNameUtf8))
            return true;

        if (parentId != 0 && IsAddonNamed(unitManager->GetAddonById(parentId), GuildLeveNameUtf8))
            return true;

        return false;
    }

    private static bool IsAddonNamed(AtkUnitBase* addon, ReadOnlySpan<byte> expectedUtf8)
        => addon is not null && TrimNullTerminated(addon->Name).SequenceEqual(expectedUtf8);

    private static ReadOnlySpan<byte> TrimNullTerminated(ReadOnlySpan<byte> raw)
    {
        var nul = raw.IndexOf((byte)0);
        return nul >= 0 ? raw[..nul] : raw;
    }

    private bool IsOccludedByHigherAddon(
        in QuickToggleRect buttonRect,
        ushort targetAddonId,
        byte targetDepthLayer,
        ushort targetDrawOrderIndex)
    {
        if (!buttonRect.IsValid)
            return false;

        for (var i = 0; i < _occluders.Count; i++)
        {
            var other = _occluders[i];
            if (other.Id == targetAddonId
                || other.HostId == targetAddonId
                || other.ParentId == targetAddonId)
            {
                continue;
            }

            var isAbove = other.DepthLayer > targetDepthLayer
                || (other.DepthLayer == targetDepthLayer && other.DrawOrderIndex > targetDrawOrderIndex);
            if (!isAbove)
                continue;

            if (buttonRect.Intersects(other.Rect))
                return true;
        }

        return false;
    }

    private void AssignSlots(Vector2 buttonSize)
    {
        var visibleCount = _visibleCandidates.Count;
        if (visibleCount == 0)
        {
            DeactivateAllSlots();
            return;
        }

        Array.Clear(_slotUsed);
        Array.Clear(_candidateMatched, 0, visibleCount);
        _visibleCandidates.Sort(CandidateZOrderDesc);

        // Pass 1: keep still-visible addons pinned to their existing pool slot so a 1-frame swap
        // under the cursor cannot click the wrong window.
        for (var s = 0; s < _slots.Length; s++)
        {
            var slot = _slots[s];
            if (!slot.Active || slot.PinnedAddonId == 0)
                continue;

            for (var c = 0; c < visibleCount; c++)
            {
                if (_candidateMatched[c])
                    continue;

                var candidate = _visibleCandidates[c];
                if (candidate.AddonId != slot.PinnedAddonId)
                    continue;

                slot.Update(in candidate, buttonSize);
                _slotUsed[s] = true;
                _candidateMatched[c] = true;
                break;
            }
        }

        // Pass 2: assign newly visible addons to free slots.
        var nextFreeSlot = 0;
        for (var c = 0; c < visibleCount; c++)
        {
            if (_candidateMatched[c])
                continue;

            while (nextFreeSlot < _slots.Length && _slotUsed[nextFreeSlot])
                nextFreeSlot++;

            if (nextFreeSlot >= _slots.Length)
                break;

            var candidate = _visibleCandidates[c];
            _slots[nextFreeSlot].Activate(in candidate, buttonSize);
            _slotUsed[nextFreeSlot] = true;
            nextFreeSlot++;
        }

        // Pass 3: deactivate unused slots.
        for (var s = 0; s < _slots.Length; s++)
        {
            if (!_slotUsed[s] && _slots[s].Active)
                _slots[s].Deactivate();
        }
    }

    private void DeactivateAllSlots()
    {
        for (var i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Active)
                _slots[i].Deactivate();
        }
    }

    private Vector2 GetCachedButtonSize()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var cjkFont = _fontManager.CjkUiHandle;
        var cjkAvailable = cjkFont is { Available: true };

        if (MathF.Abs(_cachedScale - scale) < 0.001f
            && _cachedCjkFontAvailable == cjkAvailable
            && ReferenceEquals(_cachedCjkFontHandle, cjkFont))
        {
            return _cachedButtonSize;
        }

        var englishSize = ImGui.CalcTextSize("EN");
        Vector2 chineseSize;
        if (cjkAvailable)
        {
            using (cjkFont!.Push())
            {
                chineseSize = ImGui.CalcTextSize("中");
            }
        }
        else
        {
            chineseSize = ImGui.CalcTextSize("ZH");
        }

        var padX = 6f * scale;
        var padY = 2f * scale;
        var width = MathF.Ceiling(MathF.Max(MathF.Max(englishSize.X, chineseSize.X) + padX * 2f, 24f * scale));
        var height = MathF.Ceiling(MathF.Max(MathF.Max(englishSize.Y, chineseSize.Y) + padY * 2f, 18f * scale));

        _cachedScale = scale;
        _cachedCjkFontAvailable = cjkAvailable;
        _cachedCjkFontHandle = cjkFont;
        _cachedButtonSize = new Vector2(width, height);
        return _cachedButtonSize;
    }

    private readonly record struct OccluderInfo(
        QuickToggleRect Rect,
        ushort Id,
        ushort HostId,
        ushort ParentId,
        byte DepthLayer,
        ushort DrawOrderIndex);

    private readonly record struct ActiveCandidate(
        ushort AddonId,
        byte DepthLayer,
        ushort DrawOrderIndex,
        QuickTogglePlacement Placement,
        QuickToggleAddonEntry Entry,
        QuickToggleWindowState State);

    [ExcludeFromCodeCoverage]
    private sealed class QuickToggleButtonWindow : Window
    {
        private const float RestingAlpha = 0.72f;
        private const float HoveredAlpha = 1.00f;
        private const string LabelChinese = "中###qtBtn";
        private const string LabelChineseFallback = "ZH###qtBtn";
        private const string LabelEnglish = "EN###qtBtn";

        private static readonly Vector4 ActiveTextColor = new(1f, 1f, 1f, 1f);
        private static readonly Vector4 ActiveButtonActiveBg = new(0.20f, 0.42f, 0.66f, 1f);
        private static readonly Vector4 PausedButtonHoverBg = new(0.24f, 0.27f, 0.34f, 0.95f);
        private static readonly Vector4 PausedButtonActiveBg = new(0.20f, 0.22f, 0.28f, 1f);

        private const ImGuiWindowFlags ButtonWindowFlags =
            ImGuiWindowFlags.NoDecoration
            | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoFocusOnAppearing
            | ImGuiWindowFlags.NoBringToFrontOnFocus
            | ImGuiWindowFlags.NoNav
            | ImGuiWindowFlags.NoMove
            | ImGuiWindowFlags.AlwaysAutoResize
            | ImGuiWindowFlags.NoBackground
            | ImGuiWindowFlags.NoDocking;

        private readonly InterfaceText _interfaceText;
        private readonly FontManager _fontManager;
        private readonly System.Action<ulong> _onToggle;

        private QuickToggleAddonEntry? _entry;
        private QuickToggleWindowState _windowState;
        private Vector2 _buttonSize;
        private bool _wasHovered;
        private bool _pushedWindowStyleVars;

        private QuickToggleAddonEntry? _cachedTooltipEntry;
        private ulong _cachedTooltipMask;
        private bool _cachedTooltipPaused;
        private InterfaceLanguage _cachedTooltipLanguage;
        private string _cachedTooltip = string.Empty;

        public QuickToggleButtonWindow(
            int index,
            InterfaceText interfaceText,
            FontManager fontManager,
            System.Action<ulong> onToggle)
            : base($"###SinophoneQuickToggle_{index}", ButtonWindowFlags, forceMainWindow: true)
        {
            _interfaceText = interfaceText;
            _fontManager = fontManager;
            _onToggle = onToggle;

            ForceMainWindow = true;
            InhibitAtkCollision = true;
            RespectCloseHotkey = false;
            ShowCloseButton = false;
            AllowPinning = false;
            AllowClickthrough = false;
            DisableWindowSounds = true;
            DisableFadeInFadeOut = true;
            AllowBackgroundBlur = false;
            PositionCondition = ImGuiCond.Always;
            Size = null;
            IsOpen = false;
        }

        public bool Active { get; private set; }

        public ushort PinnedAddonId { get; private set; }

        public void Activate(in ActiveCandidate candidate, Vector2 buttonSize)
        {
            _wasHovered = false;
            Update(in candidate, buttonSize);
        }

        public void Update(in ActiveCandidate candidate, Vector2 buttonSize)
        {
            Active = true;
            PinnedAddonId = candidate.AddonId;
            _entry = candidate.Entry;
            _windowState = candidate.State;
            _buttonSize = buttonSize;
            // Viewport-local coordinates only: ForceMainWindow = true makes Dalamud add MainViewport.Pos.
            Position = new Vector2(candidate.Placement.X, candidate.Placement.Y);
            IsOpen = true;
        }

        public void Deactivate()
        {
            Active = false;
            PinnedAddonId = 0;
            _entry = null;
            _windowState = default;
            _wasHovered = false;
            IsOpen = false;
        }

        public override bool DrawConditions() => Active;

        public override void PreDraw()
        {
            base.PreDraw();
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.Zero);
            _pushedWindowStyleVars = true;
        }

        public override void PostDraw()
        {
            if (_pushedWindowStyleVars)
            {
                ImGui.PopStyleVar(2);
                _pushedWindowStyleVars = false;
            }

            base.PostDraw();
        }

        public override void Draw()
        {
            var scale = ImGuiHelpers.GlobalScale;
            var isPaused = _windowState.IsPaused;
            var cjkFont = _fontManager.CjkUiHandle;
            var useCjkLabel = !isPaused && cjkFont is { Available: true };
            var label = isPaused
                ? LabelEnglish
                : (useCjkLabel ? LabelChinese : LabelChineseFallback);

            ImGui.PushStyleVar(ImGuiStyleVar.Alpha, _wasHovered ? HoveredAlpha : RestingAlpha);
            ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4f * scale);
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, Vector2.Zero);

            if (isPaused)
            {
                ImGui.PushStyleColor(ImGuiCol.Button, UiTheme.CardHeaderBg);
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, PausedButtonHoverBg);
                ImGui.PushStyleColor(ImGuiCol.ButtonActive, PausedButtonActiveBg);
                ImGui.PushStyleColor(ImGuiCol.Text, UiTheme.MutedTextColor);
            }
            else
            {
                ImGui.PushStyleColor(ImGuiCol.Button, UiTheme.AccentButtonBg);
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, UiTheme.AccentButtonHoverBg);
                ImGui.PushStyleColor(ImGuiCol.ButtonActive, ActiveButtonActiveBg);
                ImGui.PushStyleColor(ImGuiCol.Text, ActiveTextColor);
            }

            bool clicked;
            bool hovered;
            try
            {
                using var font = useCjkLabel ? cjkFont!.Push() : null;
                clicked = ImGui.Button(label, _buttonSize);
                hovered = ImGui.IsItemHovered();
            }
            finally
            {
                ImGui.PopStyleColor(4);
                ImGui.PopStyleVar(3);
            }

            _wasHovered = hovered;

            if (clicked)
            {
                var mask = _windowState.EligibleMask;
                QuickToggleRuntime.State.ToggleMask(mask);
                _onToggle(mask);
            }

            if (hovered)
            {
                _fontManager.EnsureUiFont();
                var uiFont = _fontManager.UiHandle;
                using var tooltipFont = uiFont is { Available: true } ? uiFont.Push() : null;
                UiTheme.DrawWrappedTooltip(GetCachedTooltip(), 320f);
            }
        }

        private string GetCachedTooltip()
        {
            var entry = _entry;
            var mask = _windowState.EligibleMask;
            var isPaused = _windowState.IsPaused;
            var language = _interfaceText.Language;

            if (ReferenceEquals(_cachedTooltipEntry, entry)
                && _cachedTooltipMask == mask
                && _cachedTooltipPaused == isPaused
                && _cachedTooltipLanguage == language)
            {
                return _cachedTooltip;
            }

            var text = _interfaceText.Strings;
            var surfaceNames = BuildSurfaceNames(text, entry, mask);
            var format = isPaused ? text.QuickToggleTooltipToChinese : text.QuickToggleTooltipToEnglish;

            _cachedTooltipEntry = entry;
            _cachedTooltipMask = mask;
            _cachedTooltipPaused = isPaused;
            _cachedTooltipLanguage = language;
            _cachedTooltip = string.Format(format, surfaceNames);
            return _cachedTooltip;
        }

        private static string BuildSurfaceNames(InterfaceStrings text, QuickToggleAddonEntry? entry, ulong eligibleMask)
        {
            if (entry is null)
                return string.Empty;

            var surfaces = entry.Surfaces;
            string? first = null;
            StringBuilder? builder = null;

            for (var i = 0; i < surfaces.Length; i++)
            {
                var surface = surfaces[i];
                if (!QuickToggleState.ContainsSurface(eligibleMask, surface))
                    continue;

                var label = SurfaceLabel(text, surface);
                if (first is null)
                {
                    first = label;
                }
                else
                {
                    builder ??= new StringBuilder(first);
                    builder.Append(" / ");
                    builder.Append(label);
                }
            }

            return builder?.ToString() ?? first ?? string.Empty;
        }

        private static string SurfaceLabel(InterfaceStrings text, TranslationSurface surface)
            => surface switch
            {
                TranslationSurface.Talk => text.TabTalk,
                TranslationSurface.Subtitle => text.TabSubtitles,
                TranslationSurface.ChatBubbles => text.TabChatBubbles,
                TranslationSurface.BattleTalk => text.TabBattleTalk,
                TranslationSurface.Selection => text.TabSelection,
                TranslationSurface.Quests => text.SurfaceQuestNames,
                TranslationSurface.QuestDetails => text.SurfaceQuestDetails,
                TranslationSurface.CodexAndNotes => text.SurfaceCodexAndNotes,
                TranslationSurface.OverworldActivities => text.SurfaceOverworldActivities,
                TranslationSurface.Nameplates => text.SurfaceNameplates,
                TranslationSurface.Interactables => text.SurfaceInteractables,
                TranslationSurface.MinionsAndPets => text.SurfaceMinionsAndPets,
                TranslationSurface.CollectibleNames => text.SurfaceCollectibleNames,
                TranslationSurface.Items => text.SurfaceItemNames,
                TranslationSurface.OtherItemNames => text.SurfaceOtherItemNames,
                TranslationSurface.ItemDescriptions => text.SurfaceItemDescriptions,
                TranslationSurface.ItemCategories => text.SurfaceItemCategories,
                TranslationSurface.Shops => text.SurfaceShops,
                TranslationSurface.CraftingLogs => text.SurfaceCraftingLogs,
                TranslationSurface.Actions => text.SurfaceActionNames,
                TranslationSurface.ActionDescriptions => text.SurfaceActionDescriptions,
                TranslationSurface.ActionExtraSystems => text.SurfaceActionExtraSystems,
                TranslationSurface.StatusNames => text.SurfaceStatusNames,
                TranslationSurface.StatusDescriptions => text.SurfaceStatusDescriptions,
                TranslationSurface.Map => text.NativeMap,
                TranslationSurface.MapExtras => text.SurfaceMapExtras,
                TranslationSurface.Voyages => text.SurfaceVoyages,
                TranslationSurface.Menus => text.NativeMenus,
                TranslationSurface.OtherMenus => text.SurfaceOtherMenus,
                TranslationSurface.Guides => text.SurfaceGuides,
                TranslationSurface.Duties => text.SurfaceDutyNames,
                TranslationSurface.DutyDescriptions => text.SurfaceDutyDescriptions,
                TranslationSurface.DutyExtraDetails => text.SurfaceDutyExtraDetails,
                TranslationSurface.Achievements => text.SurfaceAchievements,
                TranslationSurface.ChatLog => text.SurfaceChatLog,
                TranslationSurface.CombatAndLinkedChatLog => text.SurfaceCombatAndLinkedChatLog,
                TranslationSurface.Social => text.SurfaceSocial,
                TranslationSurface.Housing => text.SurfaceHousing,
                TranslationSurface.Portraits => text.SurfacePortraits,
                TranslationSurface.GoldSaucer => text.SurfaceGoldSaucer,
                TranslationSurface.Others => text.SurfaceOthers,
                _ => surface.ToString(),
            };
    }
}
