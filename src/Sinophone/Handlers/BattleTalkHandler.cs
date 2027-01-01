using Sinophone.Display;
using System.Diagnostics;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.InstanceContent;
using FFXIVClientStructs.FFXIV.Client.UI;
using InteropGenerator.Runtime;
using Sinophone.Data;
using Sinophone.Diagnostics;

// Lumina also has a sheet called NpcYell; this is the game's rolling yell state.
using GameNpcYell = FFXIVClientStructs.FFXIV.Client.Game.UI.NpcYell;

namespace Sinophone.Handlers;

/// <summary>
/// Translates battle talk: the large line a boss, dungeon narration, or a duty NPC shows near the
/// top of the screen.
/// </summary>
/// <remarks>
/// The text arrives through three virtual functions on <see cref="UIModule"/>:
/// <c>ShowBattleTalk</c>, <c>ShowBattleTalkImage</c>, and <c>ShowBattleTalkSound</c>. Each takes the
/// name and the line as UTF-8 pointers, so the hook replaces them before the game measures the box,
/// and the box is then sized for the Chinese. Nothing is written into a text node and nothing has to
/// be restored: a line with no translation is simply passed through.
///
/// Rows come from <c>NpcYell</c> (a yell whose output type includes the battle talk flag),
/// <c>InstanceContentTextData</c> (dungeon narration), and <c>ContentTalk</c> (duty NPC lines).
/// </remarks>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed class BattleTalkHandler : IDisposable
{
    /// <summary>How many replaced strings are kept alive. Only one line shows at a time.</summary>
    private const int BuffersKept = 8;

    /// <summary>Upper bound on <c>ContentDirector.InstanceContentTexts</c> entries scanned per line.</summary>
    internal const int MaxDirectorRows = 256;

    // Typed UIModule.VirtualTable fields replace hardcoded indices so ClientStructs updates
    // catch moved slots at build time.

    private readonly IAddonLifecycle _addonLifecycle;
    private readonly IGameInteropProvider _interop;
    private readonly PluginLog _log;
    private readonly Configuration _configuration;
    private readonly Func<TranslationStore?> _getStore;
    private readonly ChatLogRestorer? _chatLogRestorer;
    private readonly FailureRecorder? _failures;
    private readonly InstanceContentTextClipTracker? _clipTracker;

    private readonly NativeCStringRing _buffers = new(BuffersKept);

    /// <summary>Set by any show hook, so the box can report whether the call was seen.</summary>
    private long _lastShowTimestamp;

    private Hook<ShowBattleTalkDelegate>? _plainHook;
    private Hook<ShowBattleTalkImageDelegate>? _imageHook;
    private Hook<ShowBattleTalkSoundDelegate>? _soundHook;
    private bool _disposed;

    private unsafe delegate void ShowBattleTalkDelegate(
        UIModule* module,
        CStringPointer name,
        CStringPointer text,
        float duration,
        byte style);

    private unsafe delegate void ShowBattleTalkImageDelegate(
        UIModule* module,
        CStringPointer name,
        CStringPointer text,
        float duration,
        uint image,
        byte style,
        int sound,
        uint entityId);

    private unsafe delegate void ShowBattleTalkSoundDelegate(
        UIModule* module,
        CStringPointer name,
        CStringPointer text,
        float duration,
        int sound,
        byte style);

    public BattleTalkHandler(
        IAddonLifecycle addonLifecycle,
        IGameInteropProvider interop,
        IPluginLog log,
        Configuration configuration,
        Func<TranslationStore?> getStore,
        ChatLogRestorer? chatLogRestorer = null,
        FailureRecorder? failures = null,
        InstanceContentTextClipTracker? clipTracker = null)
    {
        _addonLifecycle = addonLifecycle;
        _interop = interop;
        _log = new PluginLog(log, configuration, LogCategory.Dialogue);
        _configuration = configuration;
        _getStore = getStore;
        _chatLogRestorer = chatLogRestorer;
        _failures = failures;
        _clipTracker = clipTracker;

        InstallHooks();

        // The box opens after the show call. This line says which half failed: no hook, a hook
        // that never fires, a setting that is off, or a lookup that misses.
        _addonLifecycle.RegisterListener(AddonEvent.PostSetup, BattleTalkAddonName, OnBattleTalkSetup);
        _addonLifecycle.RegisterListener(AddonEvent.PreFinalize, BattleTalkAddonName, OnBattleTalkFinalize);
    }

    private const string BattleTalkAddonName = "_BattleTalk";

    private void OnBattleTalkSetup(AddonEvent type, AddonArgs args)
    {
        try
        {
            if (!IsConfigured())
                return;

            var sinceShow = _lastShowTimestamp == 0
                ? -1
                : (int)Stopwatch.GetElapsedTime(_lastShowTimestamp).TotalMilliseconds;

            _log.Debug(
                "Battle talk: the box is up; hooks installed: {Hooked}, show call seen: {Seen} " +
                "({Since} ms ago), translated so far: {Count}.",
                IsHooked, _lastShowTimestamp != 0, sinceShow, TranslatedLineCount);
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Battle talk: the setup handler failed.");
        }
    }

    private void OnBattleTalkFinalize(AddonEvent type, AddonArgs args)
    {
        try
        {
            ForgetBuffers();
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Battle talk: the finalize handler failed.");
        }
    }

    internal static bool IsNativePageMode(Configuration configuration)
        => configuration.Enabled
           && !configuration.PageAllSheets
           && NativeUiPolicy.ModeFor(configuration, TranslationSurface.BattleTalk) == DisplayMode.NativePage;

    private bool IsConfigured()
    {
        if (!_configuration.Enabled)
            return false;

        var mode = NativeUiPolicy.ModeFor(_configuration, TranslationSurface.BattleTalk);
        return mode == DisplayMode.InGameText
               || (mode == DisplayMode.NativePage && !_configuration.PageAllSheets);
    }

    /// <summary>Number of battle talk lines this handler replaced.</summary>
    public int TranslatedLineCount { get; private set; }

    /// <summary>
    /// Places the hooks again when the first attempt found no UI module. The plugin can load before
    /// the module is up, so the setting change retries instead of staying English until a reload.
    /// </summary>
    public void EnsureHooks()
    {
        // Any hook means the install got that far; hooking again would double-hook one form.
        if (_disposed || _plainHook is not null || _imageHook is not null || _soundHook is not null)
            return;

        InstallHooks();
    }

    /// <summary>True once at least one show function is hooked, for the startup log.</summary>
    public bool IsHooked => _plainHook is not null || _imageHook is not null || _soundHook is not null;

    /// <summary>
    /// Places the three hooks. The virtual table is read from the live module, so a table that
    /// moved leaves every hook unplaced and every line English.
    /// </summary>
    private unsafe void InstallHooks()
    {
        try
        {
            var module = UIModule.Instance();
            if (module is null)
            {
                _log.Warning("Battle talk: the UI module is not reachable; every line stays English.");
                return;
            }

            var table = module->VirtualTable;
            if (table is null)
            {
                _log.Warning("Battle talk: the UI module exposed no virtual table; every line stays English.");
                return;
            }

            var plainAddress = (nint)table->ShowBattleTalk;
            var imageAddress = (nint)table->ShowBattleTalkImage;
            var soundAddress = (nint)table->ShowBattleTalkSound;

            _plainHook = Hook<ShowBattleTalkDelegate>(plainAddress, OnShowBattleTalk);
            _imageHook = Hook<ShowBattleTalkImageDelegate>(imageAddress, OnShowBattleTalkImage);
            _soundHook = Hook<ShowBattleTalkSoundDelegate>(soundAddress, OnShowBattleTalkSound);

            _log.Info(
                "Battle talk: hooked ShowBattleTalk at {Plain:X}, the image form at {Image:X}, and the " +
                "sound form at {Sound:X}.",
                plainAddress, imageAddress, soundAddress);
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Battle talk: could not hook the UI module; every line stays English.");
            DisposeHooks();
        }
    }

    private Hook<T>? Hook<T>(nint address, T detour)
        where T : Delegate
    {
        if (address == 0)
        {
            _log.Warning("Battle talk: the UI module exposed no address for one form; it stays English.");
            return null;
        }

        var hook = _interop.HookFromAddress(address, detour);
        hook.Enable();
        return hook;
    }

    private unsafe void OnShowBattleTalk(
        UIModule* module,
        CStringPointer name,
        CStringPointer text,
        float duration,
        byte style)
    {
        var hook = _plainHook;
        if (hook is null)
            return;

        _lastShowTimestamp = Stopwatch.GetTimestamp();

        try
        {
            if (TryTranslate(name, text, out var chineseName, out var chineseText))
            {
                hook.Original(module, chineseName, chineseText, duration, style);
                return;
            }
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Battle talk: could not translate a line; leaving the game text.");
        }

        hook.Original(module, name, text, duration, style);
    }

    private unsafe void OnShowBattleTalkImage(
        UIModule* module,
        CStringPointer name,
        CStringPointer text,
        float duration,
        uint image,
        byte style,
        int sound,
        uint entityId)
    {
        var hook = _imageHook;
        if (hook is null)
            return;

        _lastShowTimestamp = Stopwatch.GetTimestamp();

        try
        {
            if (TryTranslate(name, text, out var chineseName, out var chineseText))
            {
                hook.Original(module, chineseName, chineseText, duration, image, style, sound, entityId);
                return;
            }
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Battle talk: could not translate a line with an image; leaving the game text.");
        }

        hook.Original(module, name, text, duration, image, style, sound, entityId);
    }

    private unsafe void OnShowBattleTalkSound(
        UIModule* module,
        CStringPointer name,
        CStringPointer text,
        float duration,
        int sound,
        byte style)
    {
        var hook = _soundHook;
        if (hook is null)
            return;

        _lastShowTimestamp = Stopwatch.GetTimestamp();

        try
        {
            if (TryTranslate(name, text, out var chineseName, out var chineseText))
            {
                hook.Original(module, chineseName, chineseText, duration, sound, style);
                return;
            }
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Battle talk: could not translate a line with a sound; leaving the game text.");
        }

        hook.Original(module, name, text, duration, sound, style);
    }

    /// <summary>
    /// Looks the line up and returns UTF-8 pointers to the Chinese. Both pointers fall back to the
    /// game's own when that half has no translation, so a name without a translation still shows
    /// the translated line.
    /// </summary>
    private unsafe bool TryTranslate(
        CStringPointer name,
        CStringPointer text,
        out CStringPointer chineseName,
        out CStringPointer chineseText)
    {
        chineseName = name;
        chineseText = text;

        if (!IsEnabled() || !text.HasValue)
            return false;

        var mode = NativeUiPolicy.ModeFor(_configuration, TranslationSurface.BattleTalk);
        var isNativePage = mode == DisplayMode.NativePage && !_configuration.PageAllSheets;
        var store = _getStore();

        if (!isNativePage && store is null)
        {
            // The index is still loading. A line that plays now stays English; the log says why, so
            // a report of a missed line can be told apart from a hook that never fired.
            _log.Debug("Battle talk: the translation store is not ready yet; leaving the line English.");
            return false;
        }

        var rawText = ReadCStringPlainText(text);
        if (rawText.Length == 0)
            return false;

        var originalName = ReadCStringPlainText(name);
        var effectiveName = originalName;

        var yell = ReadYell(rawText, out var context, out var parameters);
        if (yell.HideSpeakerName)
            effectiveName = string.Empty;
        else if (effectiveName.Length == 0 && yell.Name.Length > 0)
            effectiveName = yell.Name;

        if (isNativePage)
        {
            return TryTranslateNativePage(
                store,
                rawText,
                effectiveName,
                originalName,
                yell.HideSpeakerName,
                context,
                parameters,
                ref chineseName,
                ref chineseText);
        }

        var trace = _failures?.Begin("battle", nameof(BattleTalkHandler), rawText);
        context = ApplyInstanceContentIdentity(
            store,
            rawText,
            context,
            _clipTracker?.Current,
            TryReadDirectorRow,
            out var bNpcNameRowId,
            trace);
        if (trace is not null)
        {
            trace.Input("name", effectiveName);
            if (context.Row is { } row)
            {
                trace.Input("sheet", row.Sheet);
                trace.Input("row", row.RowId.ToString());
            }
        }

        var content = Resolve(store!, _configuration, rawText, effectiveName, context, parameters, trace, bNpcNameRowId);
        if (content is null)
        {
            trace?.Finish(FailureOutcome.Miss, "no-translation");
            _log.Debug("Battle talk: no translation for a line: {FirstLine}", TalkHandler.FirstLineOf(rawText));
            return false;
        }

        var styled = content.Value;
        if (styled.ChineseText.Length == 0)
        {
            trace?.Finish(FailureOutcome.Miss, "empty-translation");
            return false;
        }

        trace?.Finish(FailureOutcome.Hit);

        _chatLogRestorer?.Remember(styled.ChineseText, rawText);
        if (!string.IsNullOrWhiteSpace(effectiveName) && styled.ChineseName.Length > 0)
            _chatLogRestorer?.Remember(styled.ChineseName, effectiveName);

        chineseText = Allocate(styled.ChineseText);

        // An empty name here means "no Chinese name", which must keep the game's name.
        // Hiding the speaker is a separate choice: the game must get an empty name.
        if (!_configuration.ShowSpeakerName || yell.HideSpeakerName)
            chineseName = Allocate(string.Empty);
        else if (styled.ChineseName.Length > 0)
            chineseName = Allocate(styled.ChineseName);

        TranslatedLineCount++;
        _log.Debug(
            "Battle talk: replaced a line before the game measured it ({Length} chars, name: {HasName}).",
            styled.ChineseText.Length, styled.ChineseName.Length > 0);

        return true;
    }

    private unsafe bool TryTranslateNativePage(
        TranslationStore? store,
        string rawText,
        string effectiveName,
        string originalName,
        bool hideSpeakerName,
        DialogueContext context,
        IReadOnlyList<int>? parameters,
        ref CStringPointer chineseName,
        ref CStringPointer chineseText)
    {
        var needsFallback = NativePageFallbackText.NeedsFallback(rawText);
        FailureTrace? trace = null;
        uint bNpcNameRowId = 0;
        if (needsFallback)
        {
            _log.Debug("Battle talk (page mode): line is untranslated; falling back to store lookup.");
            if (store is null)
            {
                _log.Debug(
                    "Battle talk (page mode): the translation store is not ready yet; leaving the line English.");
            }
            else
            {
                trace = _failures?.Begin("battle", nameof(BattleTalkHandler), rawText);
                context = ApplyInstanceContentIdentity(
                    store,
                    rawText,
                    context,
                    _clipTracker?.Current,
                    TryReadDirectorRow,
                    out bNpcNameRowId,
                    trace);
                if (trace is not null)
                {
                    trace.Input("path", "native-page-fallback");
                    trace.Input("name", effectiveName);
                    if (context.Row is { } row)
                    {
                        trace.Input("sheet", row.Sheet);
                        trace.Input("row", row.RowId.ToString());
                    }
                }
            }
        }

        var resolution = ResolveNativePage(
            store,
            _configuration,
            rawText,
            effectiveName,
            originalName,
            hideSpeakerName,
            context,
            parameters,
            trace,
            bNpcNameRowId);

        if (needsFallback)
        {
            if (resolution.Text is not null)
            {
                trace?.Finish(FailureOutcome.Hit);
            }
            else if (store is not null)
            {
                trace?.Finish(FailureOutcome.Miss, "no-translation");
                _log.Debug(
                    "Battle talk (page fallback): no translation for a line: {FirstLine}",
                    TalkHandler.FirstLineOf(rawText));
            }
        }

        if (!resolution.HasChanges)
            return false;

        // Native-page fallback skips ChatLogRestorer so unpaged lines match paged BattleTalk lines
        // in the chat log.
        if (resolution.Text is not null)
        {
            chineseText = Allocate(resolution.Text);
            TranslatedLineCount++;
        }

        if (resolution.SpeakerName is not null)
            chineseName = Allocate(resolution.SpeakerName);

        if (resolution.Text is not null)
        {
            _log.Debug(
                "Battle talk (page fallback): replaced a line before the game measured it ({Length} chars, name: {HasName}).",
                resolution.Text.Length, resolution.SpeakerName is not null);
        }
        else if (resolution.SpeakerName is not null)
        {
            _log.Debug(
                "Battle talk (page mode): updated speaker name ({RawLength} -> {DesiredLength} chars).",
                originalName.Length, resolution.SpeakerName.Length);
        }

        return true;
    }

    /// <summary>
    /// Decodes a null-terminated native SeString pointer into plain lookup text so binary
    /// <c>NewLine</c>, <c>Hyphen</c>, <c>NonBreakingSpace</c>, and formatting macros never
    /// corrupt dialogue matching or <see cref="NativePageFallbackText.NeedsFallback"/>.
    /// </summary>
    internal static unsafe string ReadCStringPlainText(CStringPointer pointer)
    {
        if (!pointer.HasValue)
            return string.Empty;

        var start = pointer.Value;
        var length = 0;
        while (length < 8192 && start[length] != 0)
            length++;

        return length == 0
            ? string.Empty
            : SeStringNodeText.DecodeSeStringPlainText(new ReadOnlySpan<byte>(start, length)).Trim();
    }

    /// <summary>
    /// The <c>NpcYell</c> row on screen, when the game's rolling yell list still has it. A row is
    /// used only for a yell that shows battle talk.
    /// </summary>
    private static YellMatch ReadYell(
        string englishText,
        out DialogueContext context,
        out List<int>? parameters)
        => AtkNodeHelpers.TryReadNpcYell(
            englishText,
            GameNpcYell.NpcYellOutputFlags.ShowBattleTalk,
            out context,
            out parameters,
            out var name,
            out var hideSpeakerName)
            ? new YellMatch(name, hideSpeakerName)
            : default;

    /// <summary>True when the yell's output type draws battle talk.</summary>
    internal static bool ShowsAsBattleTalk(GameNpcYell.NpcYellOutputFlags outputType)
        => (outputType & GameNpcYell.NpcYellOutputFlags.ShowBattleTalk) != 0;

    /// <summary>
    /// Finds the unique <c>InstanceContentTextData</c> row matching <paramref name="displayedText"/>
    /// inside a director's rolling text buffer. Fails open when zero or multiple rows match.
    /// </summary>
    internal static bool TryResolveDirectorTextRow(
        uint startRowId,
        IReadOnlyList<string> texts,
        string? displayedText,
        out DialogueRowId row)
    {
        row = default;
        var normalized = MacroNormalizer.NormalizeKey(displayedText);
        if (normalized.Length == 0)
            return false;

        var matchedIndex = -1;
        var count = Math.Min(texts.Count, MaxDirectorRows);
        for (var i = 0; i < count; i++)
        {
            if (!string.Equals(MacroNormalizer.NormalizeKey(texts[i]), normalized, StringComparison.Ordinal))
                continue;

            if (matchedIndex >= 0)
                return false;

            matchedIndex = i;
        }

        if (matchedIndex < 0)
            return false;

        row = new DialogueRowId("InstanceContentTextData", startRowId + (uint)matchedIndex, "Text");
        return true;
    }

    /// <summary>
    /// Reads the active content director's <c>InstanceContentTexts</c> buffer and returns the
    /// unique matching <c>InstanceContentTextData</c> row id, or null when unavailable or ambiguous.
    /// </summary>
    internal static unsafe DialogueRowId? TryReadDirectorRow(string? displayedText)
    {
        try
        {
            var normalized = MacroNormalizer.NormalizeKey(displayedText);
            if (normalized.Length == 0)
                return null;

            var framework = EventFramework.Instance();
            if (framework is null)
                return null;

            var director = framework->GetContentDirector();
            if (director is null)
                director = (ContentDirector*)framework->GetInstanceContentDirector();
            if (director is null)
                return null;

            var startRowId = director->InstanceContentTextStartRowId;
            var rowCount = director->InstanceContentTextRowCount;
            var texts = director->InstanceContentTexts;
            if (texts is null || rowCount == 0)
                return null;

            var count = (int)Math.Min(rowCount, (uint)MaxDirectorRows);
            var matchedIndex = -1;
            for (var i = 0; i < count; i++)
            {
                var span = (texts + i)->AsSpan();
                if (span.IsEmpty)
                    continue;

                var decoded = SeStringNodeText.DecodeSeStringPlainText(span);
                if (!string.Equals(MacroNormalizer.NormalizeKey(decoded), normalized, StringComparison.Ordinal))
                    continue;

                if (matchedIndex >= 0)
                    return null;

                matchedIndex = i;
            }

            return matchedIndex >= 0
                ? new DialogueRowId("InstanceContentTextData", startRowId + (uint)matchedIndex, "Text")
                : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Attaches a verified <c>InstanceContentTextData</c> row id (and optional <c>BNpcName</c>
    /// speaker row id) when no <c>NpcYell</c> row already matched. Checks the active clip first
    /// (Tier B), then the content director buffer (Tier A), failing open on mismatches.
    /// </summary>
    internal static DialogueContext ApplyInstanceContentIdentity(
        TranslationStore? store,
        string? rawText,
        DialogueContext context,
        InstanceContentTextClipSnapshot? clip,
        Func<string?, DialogueRowId?>? readDirectorRow,
        out uint bNpcNameRowId,
        FailureTrace? trace = null)
    {
        bNpcNameRowId = 0;
        if (context.Row is not null || store is null || string.IsNullOrWhiteSpace(rawText))
            return context;

        if (clip is { HasRow: true, IsSubtitle: false })
        {
            var clipRow = new DialogueRowId("InstanceContentTextData", clip.Value.RowId, "Text");
            if (store.VerifyRowText(clipRow, rawText) != RowTextMatch.Mismatch)
            {
                bNpcNameRowId = clip.Value.BNpcNameRowId;
                trace?.Step("battle.clip", "hit", $"InstanceContentTextData row {clip.Value.RowId}");
                return context with { Row = clipRow };
            }

            trace?.Step("battle.clip", "mismatch", $"InstanceContentTextData row {clip.Value.RowId}");
        }

        if (readDirectorRow?.Invoke(rawText) is { } directorRow)
        {
            if (store.VerifyRowText(directorRow, rawText) != RowTextMatch.Mismatch)
            {
                trace?.Step("battle.director", "hit", $"InstanceContentTextData row {directorRow.RowId}");
                return context with { Row = directorRow };
            }

            trace?.Step("battle.director", "mismatch", $"InstanceContentTextData row {directorRow.RowId}");
        }

        return context;
    }

    /// <summary>
    /// Result of inspecting one battle talk line in <see cref="DisplayMode.NativePage"/> mode.
    /// Either half is null when the game's own pointer should stay untouched.
    /// </summary>
    internal readonly record struct NativePageResolution(
        string? Text,
        string? SpeakerName,
        bool IsFallback)
    {
        public bool HasChanges => Text is not null || SpeakerName is not null;
    }

    /// <summary>
    /// Resolves a battle talk line in <see cref="DisplayMode.NativePage"/> mode: falls back to
    /// <see cref="TranslationStore"/> when the line still holds untranslated text, and formats or
    /// translates the speaker name even when the body text is already translated by native pages.
    /// </summary>
    internal static NativePageResolution ResolveNativePage(
        TranslationStore? store,
        Configuration configuration,
        string? rawText,
        string? effectiveName,
        string? originalName = null,
        bool hideSpeakerName = false,
        DialogueContext context = default,
        IReadOnlyList<int>? integerParameters = null,
        FailureTrace? trace = null,
        uint bNpcNameRowId = 0)
    {
        if (!IsNativePageMode(configuration) || string.IsNullOrWhiteSpace(rawText))
            return default;

        var gameName = originalName ?? effectiveName;
        if (!NativePageFallbackText.NeedsFallback(rawText))
        {
            var speakerName = ResolveNativePageSpeakerName(
                store, configuration, gameName, hideSpeakerName, trace, bNpcNameRowId);
            return new NativePageResolution(Text: null, SpeakerName: speakerName, IsFallback: false);
        }

        if (store is not null)
        {
            var content = ResolveDialogue(
                store, configuration, rawText, effectiveName, context, integerParameters, trace, bNpcNameRowId);
            if (content is { ChineseText.Length: > 0 } styled)
            {
                string? speakerName = null;
                if (!configuration.ShowSpeakerName || hideSpeakerName)
                    speakerName = string.Empty;
                else if (styled.ChineseName.Length > 0)
                    speakerName = styled.ChineseName;

                return new NativePageResolution(styled.ChineseText, speakerName, IsFallback: true);
            }
        }

        var fallbackSpeaker = ResolveNativePageSpeakerName(
            store, configuration, gameName, hideSpeakerName, trace, bNpcNameRowId);
        return new NativePageResolution(Text: null, SpeakerName: fallbackSpeaker, IsFallback: true);
    }

    /// <summary>
    /// Resolves the speaker name for a battle talk line whose body text stays as-is in
    /// <see cref="DisplayMode.NativePage"/> mode. Returns null when the name needs no change.
    /// </summary>
    internal static string? ResolveNativePageSpeakerName(
        TranslationStore? store,
        Configuration configuration,
        string? rawName,
        bool hideSpeakerName = false,
        FailureTrace? trace = null,
        uint bNpcNameRowId = 0)
    {
        if (string.IsNullOrWhiteSpace(rawName))
            return null;

        var trimmed = rawName.Trim();
        if (!configuration.ShowSpeakerName || hideSpeakerName)
            return string.Empty;

        if (store is null)
            return null;

        var desiredName = ResolveBattleSpeakerName(store, configuration, trimmed, bNpcNameRowId, trace);
        return string.Equals(desiredName, trimmed, StringComparison.Ordinal)
            ? null
            : desiredName;
    }

    /// <summary>
    /// The Chinese for one battle talk line, or null when it should stay English. Pure apart from
    /// the store lookup, so tests can call it without a live game.
    /// </summary>
    internal static TalkHandler.OverlayContent? Resolve(
        TranslationStore store,
        Configuration configuration,
        string? englishText,
        string? englishName,
        DialogueContext context = default,
        IReadOnlyList<int>? integerParameters = null,
        FailureTrace? trace = null,
        uint bNpcNameRowId = 0)
    {
        if (!configuration.Enabled
            || NativeUiPolicy.ModeFor(configuration, TranslationSurface.BattleTalk) != DisplayMode.InGameText)
        {
            return null;
        }

        return ResolveDialogue(store, configuration, englishText, englishName, context, integerParameters, trace, bNpcNameRowId);
    }

    private static TalkHandler.OverlayContent? ResolveDialogue(
        TranslationStore store,
        Configuration configuration,
        string? englishText,
        string? englishName,
        DialogueContext context,
        IReadOnlyList<int>? integerParameters,
        FailureTrace? trace,
        uint bNpcNameRowId)
    {
        if (string.IsNullOrWhiteSpace(englishText))
            return null;

        var hasLineAlias = store.TryGetLineSpeakerAlias(englishText, out var aliasEnglish, out var aliasChinese);
        string? rawSpeakerName;
        string? dialogueSpeakerName;
        if (hasLineAlias)
        {
            rawSpeakerName = aliasEnglish;
            dialogueSpeakerName = aliasEnglish;
        }
        else
        {
            var alias = MacroNormalizer.ExtractSpeakerPrefix(englishText);
            if (alias.Length > 0)
            {
                rawSpeakerName = alias;
                dialogueSpeakerName = alias;
            }
            else
            {
                rawSpeakerName = englishName;
                dialogueSpeakerName = TalkHandler.RecoverEnglishSpeakerName(store, englishName);
            }
        }

        // Battle talk has no overlay, so a miss is not a decision to hide: the game's own line
        // simply stays. Only a translated line is replaced.
        if (!store.TryGetDialogue(englishText, in context, dialogueSpeakerName, out var chineseText, trace))
        {
            trace?.Step("battle.text", "miss");
            return null;
        }

        trace?.Step("battle.text", "hit");

        var speakerName = !configuration.ShowSpeakerName
            ? string.Empty
            : hasLineAlias
                ? TalkHandler.FormatSpeakerName(aliasChinese, aliasEnglish, configuration.TalkSettings.ShowEnglish)
                : ResolveBattleSpeakerName(store, configuration, rawSpeakerName, bNpcNameRowId, trace);

        var styledText = MacroNormalizer.ResolveIntegerParameters(chineseText, integerParameters);
        return string.IsNullOrWhiteSpace(styledText)
            ? null
            : new TalkHandler.OverlayContent(styledText, speakerName);
    }

    private static string ResolveBattleSpeakerName(
        TranslationStore store,
        Configuration configuration,
        string? rawSpeakerName,
        uint bNpcNameRowId,
        FailureTrace? trace)
    {
        if (!configuration.ShowSpeakerName || string.IsNullOrWhiteSpace(rawSpeakerName))
            return string.Empty;

        var trimmed = rawSpeakerName.Trim();
        if (bNpcNameRowId > 0
            && !trimmed.All(static ch => ch is '?' or '？')
            && !TalkHandler.TrySplitBilingualName(trimmed, out _, out _)
            && store.TryGetNameById("BNpcName", bNpcNameRowId, out var chineseById, trace))
        {
            return TalkHandler.FormatSpeakerName(chineseById, trimmed, configuration.TalkSettings.ShowEnglish);
        }

        return TalkHandler.ResolveSpeakerName(store, configuration, trimmed, trace);
    }

    private bool IsEnabled()
        => !_disposed && IsConfigured();

    private CStringPointer Allocate(string text)
        => _buffers.Allocate(text);

    private void DisposeHooks()
    {
        _plainHook?.Dispose();
        _imageHook?.Dispose();
        _soundHook?.Dispose();
        _plainHook = null;
        _imageHook = null;
        _soundHook = null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _addonLifecycle.UnregisterListener(AddonEvent.PostSetup, BattleTalkAddonName, OnBattleTalkSetup);
        _addonLifecycle.UnregisterListener(AddonEvent.PreFinalize, BattleTalkAddonName, OnBattleTalkFinalize);
        DisposeHooks();
        ForgetBuffers();
    }

    private void ForgetBuffers() => _buffers.Clear();

    /// <summary>What the game's yell list said about the line on screen.</summary>
    private readonly record struct YellMatch(string Name, bool HideSpeakerName);
}
