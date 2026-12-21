using Dalamud.Game.Chat;
using Dalamud.Game.Text.SeStringHandling;
using FFXIVClientStructs.FFXIV.Client.UI;
using Sinophone.NativeUi;

namespace Sinophone.Handlers;

/// <summary>
/// Per-panel hash-gated buffer state for <see cref="ChatLogPanelHandler"/>, bound to the live
/// <c>AddonChatLogPanel</c> and <c>ChatText</c> node addresses so recreated panels never restore
/// stale pointers.
/// </summary>
internal sealed class ChatLogPanelBufferState
{
    public nint AddonAddress { get; set; }
    public nint ChatTextAddress { get; set; }
    public ulong LastObservedHash { get; set; }
    public int LastObservedLength { get; set; }
    public byte[]? OriginalEnglishUtf8 { get; set; }
    public ulong LastWrittenChineseHash { get; set; }
    public int LastWrittenChineseLength { get; set; }
    public bool HasAppliedSwap { get; set; }

    public void ResetObservation()
    {
        LastObservedHash = 0;
        LastObservedLength = 0;
    }

    public void Clear()
    {
        AddonAddress = 0;
        ChatTextAddress = 0;
        LastObservedHash = 0;
        LastObservedLength = 0;
        OriginalEnglishUtf8 = null;
        LastWrittenChineseHash = 0;
        LastWrittenChineseLength = 0;
        HasAppliedSwap = false;
    }
}

/// <summary>
/// Translates system/log and restored NPC story lines directly in the display-side
/// <c>AddonChatLogPanel.ChatText</c> buffer (<c>ChatLogPanel_0..3</c>) in compatible-native
/// (<c>InGameText</c>) mode without mutating <c>RaptureLogModule.LogMessageData</c> or
/// <c>IChatGui.ChatMessage</c>.
/// </summary>
/// <remarks>
/// <para>
/// Deliberately does NOT register <c>AddonEvent.PostDraw</c>: chat-parsing plugins hook
/// <c>IChatGui.ChatMessage</c> / <c>RaptureLogModule</c> (which stay 100% English), while restoring
/// <c>ChatText</c> on <c>PostDraw</c> would break <c>LogViewer.HandleLinkClick</c> hit-testing and
/// force 60–144 FPS full-buffer glyph rebuilds.
/// </para>
/// <para>
/// Instead, <c>PreDraw</c> computes an allocation-free FNV-1a hash of <c>ChatText->NodeText</c>,
/// returning immediately in O(1) when unchanged, skipping completely while
/// <c>LogViewer.IsSelectingText</c> is active, leaving any line with <c>MacroCode.Link</c>
/// untouched, and restoring exact saved original English bytes on disable, <c>NativePage</c> claim,
/// hide, close, or dispose.
/// </para>
/// </remarks>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed unsafe class ChatLogPanelHandler : IDisposable
{
    private const ulong FnvOffsetBasis = 14695981039346656037UL;
    private const ulong FnvPrime = 1099511628211UL;

    internal delegate void SetChatTextDelegate(AtkTextNode* node, byte[] nullTerminatedUtf8);

    private static readonly SetChatTextDelegate DefaultSetText = static (node, utf8) => node->SetText(utf8);

    private readonly IGameGui _gameGui;
    private readonly IAddonLifecycle _addonLifecycle;
    private readonly IChatGui _chatGui;
    private readonly ChatLogRestorer _chatLogRestorer;
    private readonly Configuration _configuration;
    private readonly Func<NativeSurfaceLookup?> _getLookup;
    private readonly PluginLog _log;
    private readonly ChatLogTranslationCache _cache = new();
    private readonly Dictionary<string, ChatLogPanelBufferState> _panelStates = new(StringComparer.Ordinal);
    private readonly IAddonLifecycle.AddonEventDelegate _onAddonEvent;

    private bool _disposed;

    public ChatLogPanelHandler(
        IGameGui gameGui,
        IAddonLifecycle addonLifecycle,
        IChatGui chatGui,
        ChatLogRestorer chatLogRestorer,
        Configuration configuration,
        Func<NativeSurfaceLookup?> getLookup,
        IPluginLog log)
    {
        _gameGui = gameGui;
        _addonLifecycle = addonLifecycle;
        _chatGui = chatGui;
        _chatLogRestorer = chatLogRestorer;
        _configuration = configuration;
        _getLookup = getLookup;
        _log = new PluginLog(log, configuration, LogCategory.Plugin);
        _onAddonEvent = OnAddonEvent;

        _chatGui.LogMessage += OnLogMessage;
        _chatGui.ChatMessage += OnChatMessage;
        _chatLogRestorer.StoryLineRestored += OnStoryLineRestored;

        // Deliberately NO AddonEvent.PostDraw listener (keeps link hit-testing & FPS intact).
        foreach (var addonName in ChatLogTextPolicy.PanelAddonNames)
        {
            _addonLifecycle.RegisterListener(AddonEvent.PostSetup, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostShow, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostRefresh, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PreDraw, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostHide, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PostClose, addonName, _onAddonEvent);
            _addonLifecycle.RegisterListener(AddonEvent.PreFinalize, addonName, _onAddonEvent);
        }
    }

    /// <summary>
    /// Restores any currently swapped panels, clears cached translations when data/variant changed,
    /// and re-evaluates visible <c>ChatLogPanel_0..3</c> windows.
    /// </summary>
    public void Refresh(bool clearCache = true)
    {
        if (_disposed)
            return;

        HookGuard.Run(_log, "ChatLog native refresh", () =>
        {
            if (clearCache)
                _cache.Clear();

            var enabled = ChatLogTextPolicy.IsChatLogInGameText(_configuration);
            foreach (var addonName in ChatLogTextPolicy.PanelAddonNames)
            {
                if (!enabled && !_panelStates.ContainsKey(addonName))
                    continue;

                var panel = GetPanel(addonName);
                var state = GetOrAddState(addonName);
                RefreshPanelCore(panel, state, enabled, DefaultSetText);
            }
        });
    }

    /// <summary>
    /// Refreshes a single chat panel without rewriting synchronously inside <c>UiBuilder.Draw</c>
    /// / <c>OnTick</c>: restores any swapped bytes back to English and resets observation so the
    /// next <c>PreDraw</c> re-evaluates visible panels cleanly.
    /// </summary>
    internal static bool RefreshPanelCore(
        AddonChatLogPanel* panel,
        ChatLogPanelBufferState state,
        bool enabled,
        SetChatTextDelegate? setText = null)
    {
        var restored = RestorePanelCore(panel, state, setText);
        if (enabled)
            state.ResetObservation();

        return restored;
    }

    public void RestoreAll()
    {
        if (_disposed)
            return;

        HookGuard.Run(_log, "ChatLog native restore", RestoreAllLivePanels);
    }

    private void OnLogMessage(ILogMessage message)
    {
        if (_disposed || !ChatLogTextPolicy.IsChatLogInGameText(_configuration))
            return;

        // Read-only observation: never mutate message or set IsHandled.
        HookGuard.Run(
            _log,
            "ChatLog log-message",
            (Cache: _cache, LogId: message.LogMessageId),
            static state => state.Cache.EnqueuePendingLogMessageId(state.LogId, Environment.TickCount64));
    }

    private void OnChatMessage(IHandleableChatMessage message)
    {
        if (_disposed || !ChatLogTextPolicy.IsChatLogInGameText(_configuration))
            return;

        // Read-only observation: NEVER cast to IMutableChatMessage or set IsHandled.
        if (!ChatLogTextPolicy.IsTranslatableChannel(message.LogKind))
            return;

        HookGuard.Run(
            _log,
            "ChatLog chat-message",
            (Self: this, Message: message),
            static state => state.Self.ObserveChatMessage(state.Message));
    }

    private void ObserveChatMessage(IHandleableChatMessage message)
    {
        var chatLookup = _getLookup()?.ChatLog;
        if (chatLookup is null)
            return;

        var rendered = ReadCleanSeString(message.Message);
        if (string.IsNullOrWhiteSpace(rendered))
            return;

        var now = Environment.TickCount64;
        if (_cache.TryConsumePendingLogMessage(
                rendered,
                now,
                (id, en) => chatLookup.TryResolveByLogMessageId(id, en, out var cn) ? cn : null,
                out var translated))
        {
            _cache.Record(rendered, translated);
            return;
        }

        if (chatLookup.TryResolveStaticEnglish(rendered, out var staticCn))
            _cache.Record(rendered, staticCn);
    }

    private void OnStoryLineRestored(
        string? englishSender,
        string? chineseSender,
        string? englishMessage,
        string? chineseMessage)
    {
        if (_disposed || !ChatLogTextPolicy.IsChatLogInGameText(_configuration))
            return;

        RecordStoryLinePair(_cache, englishSender, chineseSender, englishMessage, chineseMessage);
    }

    internal static string ReadCleanSeString(SeString? seString)
    {
        if (seString is null)
            return string.Empty;

        var encoded = seString.Encode();
        return encoded.Length > 0
            ? SeStringNodeText.DecodeSeStringPlainText(encoded)
            : seString.TextValue;
    }

    internal static void RecordStoryLinePair(
        ChatLogTranslationCache cache,
        string? englishSender,
        string? chineseSender,
        string? englishMessage,
        string? chineseMessage)
    {
        if (!string.IsNullOrWhiteSpace(englishMessage) && !string.IsNullOrWhiteSpace(chineseMessage))
            cache.Record(englishMessage, chineseMessage);

        if (!string.IsNullOrWhiteSpace(englishSender) && !string.IsNullOrWhiteSpace(englishMessage))
        {
            var cnSender = string.IsNullOrWhiteSpace(chineseSender) ? englishSender : chineseSender;
            var cnMsg = string.IsNullOrWhiteSpace(chineseMessage) ? englishMessage : chineseMessage;

            var enColon = $"{englishSender.Trim()}: {englishMessage.Trim()}";
            var cnColon = $"{cnSender.Trim()}：{cnMsg.Trim()}";
            cache.Record(enColon, cnColon);

            var enFullColon = $"{englishSender.Trim()}：{englishMessage.Trim()}";
            cache.Record(enFullColon, cnColon);
        }
    }

    private void OnAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        if (_disposed)
            return;

        // Value-tuple + static lambda keeps PreDraw allocation-free.
        HookGuard.Run(
            _log,
            "ChatLog panel native",
            (Self: this, EventType: eventType, Args: args),
            static state => state.Self.HandleAddonEvent(state.EventType, state.Args));
    }

    private void HandleAddonEvent(AddonEvent eventType, AddonArgs args)
    {
        var addonName = args.AddonName;
        var panel = (AddonChatLogPanel*)args.Addon.Address;

        if (eventType == AddonEvent.PreDraw)
        {
            var state = GetOrAddState(addonName);
            ProcessPanelPreDrawCore(panel, state, _configuration, _cache, _getLookup()?.ChatLog, DefaultSetText);
            return;
        }

        if (eventType is AddonEvent.PostHide or AddonEvent.PostClose)
        {
            if (_panelStates.TryGetValue(addonName, out var state))
                RestorePanelCore(panel, state, DefaultSetText);
            return;
        }

        if (eventType == AddonEvent.PreFinalize)
        {
            _panelStates.Remove(addonName);
            return;
        }

        // PostSetup / PostShow / PostRefresh: force re-evaluation on next PreDraw.
        if (_panelStates.TryGetValue(addonName, out var existing))
            existing.ResetObservation();
    }

    /// <summary>
    /// Core allocation-free hash-gated <c>PreDraw</c> processor for one <see cref="AddonChatLogPanel"/>.
    /// Exposed internally so unit tests can drive real allocated unmanaged structs without the game.
    /// </summary>
    internal static bool ProcessPanelPreDrawCore(
        AddonChatLogPanel* panel,
        ChatLogPanelBufferState state,
        Configuration configuration,
        ChatLogTranslationCache cache,
        ChatLogLookup? lookup,
        SetChatTextDelegate? setText = null)
    {
        var writeText = setText ?? DefaultSetText;

        if (!ChatLogTextPolicy.IsChatLogInGameText(configuration))
        {
            if (state.HasAppliedSwap)
                RestorePanelCore(panel, state, writeText);
            else
                state.ResetObservation();
            return false;
        }

        if (panel is null || !panel->AtkUnitBase.IsVisible)
            return false;

        var chatText = panel->ChatText;
        if (chatText is null || chatText->AtkResNode.Type != NodeType.Text)
            return false;

        // Never rewrite while the user is actively selecting text in the chat log.
        if (panel->LogViewer.IsSelectingText)
            return false;

        var panelAddr = (nint)panel;
        var chatTextAddr = (nint)chatText;
        if (state.AddonAddress != panelAddr || state.ChatTextAddress != chatTextAddr)
        {
            state.Clear();
            state.AddonAddress = panelAddr;
            state.ChatTextAddress = chatTextAddr;
        }

        if (!chatText->NodeText.StringPtr.HasValue || chatText->NodeText.BufUsed <= 1)
            return false;

        var currentSpan = chatText->NodeText.AsSpan();
        if (currentSpan.IsEmpty)
            return false;

        var currentHash = ComputeFnv1a(currentSpan);
        var currentLen = currentSpan.Length;

        // O(1) steady-state fast path: zero allocations and zero SetText calls when unchanged.
        if (state.LastObservedHash == currentHash && state.LastObservedLength == currentLen)
            return false;

        // Guard against PostShow/PostRefresh calling ResetObservation() while ChatText still holds
        // our own written Chinese bytes: keep OriginalEnglishUtf8 and HasAppliedSwap intact.
        if (state.HasAppliedSwap
            && state.LastWrittenChineseHash == currentHash
            && state.LastWrittenChineseLength == currentLen)
        {
            state.LastObservedHash = currentHash;
            state.LastObservedLength = currentLen;
            return false;
        }

        // Panel text changed (new message, scroll, or tab update). Capture original bytes before rewrite.
        var originalNullTerminated = CopyNullTerminated(currentSpan);

        bool TryTranslateLine(string englishBody, out string chineseBody)
        {
            if (cache.TryGetChinese(englishBody, out chineseBody))
                return true;

            if (lookup is not null && lookup.TryResolveStaticEnglish(englishBody, out chineseBody))
                return true;

            chineseBody = string.Empty;
            return false;
        }

        if (ChatLogLineRewriter.TryRewrite(currentSpan, TryTranslateLine, out var rewrittenNullTerminated))
        {
            writeText(chatText, rewrittenNullTerminated);

            // Re-read the live post-SetText buffer because WordWrap on AddonChatLogPanel.ChatText
            // rewrites \n / MacroCode.NewLine to \r and inserts \r at wrap boundaries in place.
            var postSpan = chatText->NodeText.StringPtr.HasValue && chatText->NodeText.BufUsed > 1
                ? chatText->NodeText.AsSpan()
                : rewrittenNullTerminated.AsSpan(0, rewrittenNullTerminated.Length - 1);
            var writtenHash = ComputeFnv1a(postSpan);
            state.OriginalEnglishUtf8 = originalNullTerminated;
            state.LastWrittenChineseHash = writtenHash;
            state.LastWrittenChineseLength = postSpan.Length;
            state.LastObservedHash = writtenHash;
            state.LastObservedLength = postSpan.Length;
            state.HasAppliedSwap = true;
            return true;
        }

        // Nothing translated; remember this English buffer hash so steady frames remain O(1).
        state.OriginalEnglishUtf8 = null;
        state.LastWrittenChineseHash = 0;
        state.LastWrittenChineseLength = 0;
        state.LastObservedHash = currentHash;
        state.LastObservedLength = currentLen;
        state.HasAppliedSwap = false;
        return false;
    }

    /// <summary>
    /// Restores the saved original English raw bytes into <paramref name="panel"/> only when the
    /// live panel/node addresses match and <c>ChatText</c> still holds our last written Chinese bytes.
    /// </summary>
    internal static bool RestorePanelCore(
        AddonChatLogPanel* panel,
        ChatLogPanelBufferState state,
        SetChatTextDelegate? setText = null)
    {
        var restored = false;
        if (state.HasAppliedSwap
            && state.OriginalEnglishUtf8 is { Length: > 1 } original
            && panel is not null
            && (nint)panel == state.AddonAddress
            && panel->ChatText is not null
            && panel->ChatText->AtkResNode.Type == NodeType.Text
            && (nint)panel->ChatText == state.ChatTextAddress
            && panel->ChatText->NodeText.StringPtr.HasValue
            && panel->ChatText->NodeText.BufUsed > 1)
        {
            var currentSpan = panel->ChatText->NodeText.AsSpan();
            if (currentSpan.Length == state.LastWrittenChineseLength
                && ComputeFnv1a(currentSpan) == state.LastWrittenChineseHash)
            {
                (setText ?? DefaultSetText)(panel->ChatText, original);
                restored = true;
            }
        }

        state.Clear();
        return restored;
    }

    internal static ulong ComputeFnv1a(ReadOnlySpan<byte> bytes)
    {
        var hash = FnvOffsetBasis;
        for (var i = 0; i < bytes.Length; i++)
        {
            hash ^= bytes[i];
            hash *= FnvPrime;
        }

        return hash;
    }

    private static byte[] CopyNullTerminated(ReadOnlySpan<byte> span)
    {
        var bytes = new byte[span.Length + 1];
        span.CopyTo(bytes);
        return bytes;
    }

    private void RestoreAllLivePanels()
    {
        foreach (var addonName in ChatLogTextPolicy.PanelAddonNames)
        {
            if (!_panelStates.TryGetValue(addonName, out var state))
                continue;

            var panel = GetPanel(addonName);
            RestorePanelCore(panel, state, DefaultSetText);
        }
    }

    private AddonChatLogPanel* GetPanel(string addonName)
        => (AddonChatLogPanel*)_gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);

    private ChatLogPanelBufferState GetOrAddState(string addonName)
    {
        if (!_panelStates.TryGetValue(addonName, out var state))
        {
            state = new ChatLogPanelBufferState();
            _panelStates[addonName] = state;
        }

        return state;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        _chatGui.LogMessage -= OnLogMessage;
        _chatGui.ChatMessage -= OnChatMessage;
        _chatLogRestorer.StoryLineRestored -= OnStoryLineRestored;

        foreach (var addonName in ChatLogTextPolicy.PanelAddonNames)
        {
            _addonLifecycle.UnregisterListener(AddonEvent.PostSetup, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostShow, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostRefresh, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PreDraw, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostHide, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PostClose, addonName, _onAddonEvent);
            _addonLifecycle.UnregisterListener(AddonEvent.PreFinalize, addonName, _onAddonEvent);
        }

        RestoreAllLivePanels();
        _cache.Clear();
        _panelStates.Clear();
    }
}
