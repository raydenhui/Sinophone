using System.Text;
using FFXIVClientStructs.FFXIV.Client.Graphics;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace Sinophone.Handlers;

/// <summary>
/// Writes translated text into a game addon's own text node, so the game draws it with
/// its own layout and font. Requires a CJK font pack or mod so the game font can render CJK glyphs.
/// </summary>
/// <remarks>
/// Remembers the game's text for each node it changes, so the plugin can put it back
/// when native mode is turned off or the plugin unloads. The saved copy only covers the
/// line on screen.
/// <para>
/// One write is not enough. The <c>Talk</c> window redraws its line while the text
/// stream runs, which replaces the node text with English after about a frame. The
/// caller keeps the Chinese on screen by calling <see cref="Reapply"/> on every draw.
/// </para>
/// </remarks>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed unsafe class NativeTextWriter
{
    /// <summary>
    /// Node holding the dialogue line in the <c>Talk</c> addon. Confirmed from the live
    /// addon log: node 2 is the speaker name, node 3 is the dialogue.
    /// </summary>
    public const uint TalkTextNodeId = 3;

    /// <summary>Node holding the speaker name in the <c>Talk</c> addon.</summary>
    public const uint TalkNameNodeId = 2;

    /// <summary>
    /// The smallest size a fitted line may use. Below this the text is too hard to read,
    /// so the caller shows the game's own line instead.
    /// </summary>
    internal const byte MinimumFitFontSize = 10;

    internal unsafe delegate void SetStringNodeTextDelegate(AtkTextNode* node, string text);
    internal unsafe delegate AtkTextNode* ResolveNodeDelegate(string addonName, uint nodeId);
    internal delegate ushort ResolvePanelHeightDelegate(string addonName);

    private readonly IGameGui? _gameGui;
    private readonly IDataManager? _dataManager;
    private readonly PluginLog _log;
    private readonly SetStringNodeTextDelegate _setText;
    private readonly SetNodeTextDelegate _setBytes;
    private readonly ResizeNodeDelegate _resizeNode;
    private readonly ResolveNodeDelegate _resolveNode;
    private readonly ResolvePanelHeightDelegate _resolvePanelHeight;
    private readonly Func<string, nint, bool> _isAddonAlive;
    private readonly Dictionary<(string Addon, uint NodeId), SavedText> _saved = [];
    private readonly Dictionary<(string Addon, nint Address), SavedText> _savedAt = [];
    private readonly List<(string Addon, uint NodeId)> _idKeyScratch = [];
    private readonly List<(string Addon, nint Address)> _addrKeyScratch = [];

    /// <summary>
    /// The layout defaults the game first gave each node. The game applies them from the
    /// addon template and may not reset them after a fitted or empty line. Keeping the first
    /// values stops a later line from inheriting a shrunk width, font size, or wrap flag.
    /// </summary>
    private readonly Dictionary<(string Addon, uint NodeId), GameNodeDefaults> _gameDefaults = [];

    public NativeTextWriter(IGameGui gameGui, IDataManager dataManager, Configuration configuration, IPluginLog log)
    {
        _gameGui = gameGui;
        _dataManager = dataManager;
        _log = new PluginLog(log, configuration, LogCategory.NativeText);
        _setText = static (node, text) => node->SetText(text);
        _setBytes = static (node, utf8) => node->SetText(utf8);
        _resizeNode = static node => node->ResizeNodeForCurrentText();
        _resolveNode = ResolveLiveNode;
        _resolvePanelHeight = ResolveLivePanelHeight;
        _isAddonAlive = IsLiveAddonAlive;
    }

    internal NativeTextWriter(
        Configuration configuration,
        IPluginLog log,
        SetStringNodeTextDelegate setText,
        ResizeNodeDelegate resizeNode,
        ResolveNodeDelegate resolveNode,
        ResolvePanelHeightDelegate? resolvePanelHeight = null,
        Func<string, nint, bool>? isAddonAlive = null,
        SetNodeTextDelegate? setBytes = null)
    {
        _log = new PluginLog(log, configuration, LogCategory.NativeText);
        _setText = setText;
        _setBytes = setBytes ?? ((node, utf8) => setText(node, Encoding.UTF8.GetString(utf8, 0, Math.Max(0, utf8.Length - 1))));
        _resizeNode = resizeNode;
        _resolveNode = resolveNode;
        _resolvePanelHeight = resolvePanelHeight ?? (static _ => (ushort)0);
        _isAddonAlive = isAddonAlive ?? (static (_, _) => true);
    }

    /// <summary>Number of nodes currently holding text this writer put there.</summary>
    public int ChangedNodeCount => _saved.Count + _savedAt.Count;

    /// <summary>
    /// Writes <paramref name="text"/> into one text node. Returns false when the node is
    /// missing or the text is empty, so the caller can fall back to the overlay. Returns
    /// true when the node already reads that text: the line is on screen either way.
    /// </summary>
    public bool Write(string addonName, uint nodeId, string? text, UiTextStyle style = default)
        => WriteCore(addonName, nodeId, text, style, allowEmpty: false);

    private bool WriteCore(string addonName, uint nodeId, string? text, UiTextStyle style, bool allowEmpty)
    {
        if (text is null || (!allowEmpty && string.IsNullOrWhiteSpace(text)))
            return false;

        var node = GetNode(addonName, nodeId);
        if (node is null)
        {
            _log.Debug("Native text: no text node {NodeId} in {Addon}.", nodeId, addonName);
            return false;
        }

        var key = (addonName, nodeId);
        var currentSpan = node->NodeText.AsSpan();
        var hasSaved = _saved.TryGetValue(key, out var saved);
        var isOurText = hasSaved && currentSpan.SequenceEqual(saved.AppliedUtf8);
        if (isOurText && string.Equals(saved.Written, text, StringComparison.Ordinal))
            return true;

        var writtenUtf8 = Encoding.UTF8.GetBytes(text);
        if (!hasSaved && !allowEmpty && currentSpan.SequenceEqual(writtenUtf8))
            return true;

        // Save the game's layout only when the node does not already hold our own text.
        // Otherwise a second write would save Chinese as the original.
        if (!_gameDefaults.TryGetValue(key, out var defaults))
        {
            defaults = new GameNodeDefaults(
                node->Width, node->Height, node->TextFlags, node->FontSize, node->LineSpacing);
            _gameDefaults[key] = defaults;
        }
        else if (nodeId == TalkTextNodeId && defaults.Width < 120 && node->Width >= 120)
        {
            defaults = defaults with { Width = node->Width };
            _gameDefaults[key] = defaults;
        }

        var originalUtf8 = isOurText ? saved.OriginalUtf8 : SeStringNodeText.CopyNullTerminated(currentSpan);
        var originalWidth = Math.Max(node->Width, defaults.Width);
        var originalHeight = Math.Max(node->Height, defaults.Height);
        var originalTextColor = node->TextColor;
        var originalEdgeColor = node->EdgeColor;

        if (isOurText)
        {
            node->TextColor = saved.OriginalTextColor;
            node->EdgeColor = saved.OriginalEdgeColor;
            node->FontSize = saved.OriginalFontSize;
            node->LineSpacing = saved.OriginalLineSpacing;
            node->TextFlags = saved.OriginalFlags;
            node->Width = saved.OriginalWidth;
            node->Height = saved.OriginalHeight;
        }
        else
        {
            node->FontSize = defaults.FontSize;
            node->LineSpacing = defaults.LineSpacing;
            node->TextFlags = defaults.Flags;
        }

        _setText(node, text);
        ApplyStyle(node, style);
        _resizeNode(node);
        if (nodeId == TalkTextNodeId && originalWidth >= 120 && node->Width < originalWidth)
            node->Width = originalWidth;

        // Capture post-SetText bytes because WordWrap and FFXIV SetText rewrite \n to \r and
        // insert \r at wrap boundaries.
        var appliedUtf8 = node->NodeText.AsSpan().ToArray();

        _saved[key] = isOurText
            ? saved with
            {
                OriginalUtf8 = originalUtf8, Written = text, WrittenUtf8 = writtenUtf8, AppliedUtf8 = appliedUtf8, Style = style,
                Reapplied = false, FitFontSize = null, FitLineSpacing = null, FitWidth = null,
            }
            : new SavedText(originalUtf8, text, writtenUtf8, appliedUtf8, style,
                originalTextColor, originalEdgeColor, defaults.Flags, originalWidth, originalHeight,
                defaults.FontSize, defaults.LineSpacing);

        _log.Debug("Native text: wrote {Length} chars into {Addon} node {NodeId}.",
            text.Length, addonName, nodeId);
        return true;
    }

    /// <summary>Drops all saved node entries for an addon without writing to freed nodes.</summary>
    public void ForgetAddon(string addonName)
    {
        _idKeyScratch.Clear();
        foreach (var key in _saved.Keys)
        {
            if (string.Equals(key.Addon, addonName, StringComparison.Ordinal))
                _idKeyScratch.Add(key);
        }

        for (var i = 0; i < _idKeyScratch.Count; i++)
            _saved.Remove(_idKeyScratch[i]);

        _addrKeyScratch.Clear();
        foreach (var key in _savedAt.Keys)
        {
            if (string.Equals(key.Addon, addonName, StringComparison.Ordinal))
                _addrKeyScratch.Add(key);
        }

        for (var i = 0; i < _addrKeyScratch.Count; i++)
            _savedAt.Remove(_addrKeyScratch[i]);
    }

    /// <summary>Drops template defaults captured for an addon when it finalizes.</summary>
    public void ForgetDefaults(string addonName)
    {
        _idKeyScratch.Clear();
        foreach (var key in _gameDefaults.Keys)
        {
            if (string.Equals(key.Addon, addonName, StringComparison.Ordinal))
                _idKeyScratch.Add(key);
        }

        for (var i = 0; i < _idKeyScratch.Count; i++)
            _gameDefaults.Remove(_idKeyScratch[i]);
    }

    /// <summary>
    /// Writes a line, then shrinks it until it fits the room the game gave the node for
    /// the original text. Returns false when the game's own line is left in place, so the
    /// caller can fall back to the overlay. A node that grows past the space it was given
    /// draws outside its window, which is what a long Chinese line does.
    /// </summary>
    public bool WriteFitted(string addonName, uint nodeId, string? text, UiTextStyle style = default)
    {
        if (!Write(addonName, nodeId, text, style))
            return false;

        var key = (addonName, nodeId);
        if (!_saved.TryGetValue(key, out var saved)
            || !string.Equals(saved.Written, text, StringComparison.Ordinal))
        {
            // The node already held this text, so there is no saved original to size
            // against. Nothing was written, so nothing needs fitting.
            return true;
        }

        return FitHeight(addonName, nodeId, saved.OriginalHeight);
    }

    /// <summary>
    /// Shrinks the text in a node this writer filled until it fits
    /// <paramref name="maxHeight"/>. Font size steps down to <see cref="MinimumFitFontSize"/>.
    /// Returns false, with the game's text put back, when it still
    /// does not fit.
    /// </summary>
    private bool FitHeight(string addonName, uint nodeId, ushort maxHeight)
    {
        var key = (addonName, nodeId);
        var node = GetNode(addonName, nodeId);
        if (node is null || !_saved.TryGetValue(key, out var saved))
            return false;

        // The room the addon gives the line, not the node's own height. A node that has not
        // been laid out yet reports one line, and fitting a long line into that draws the rest
        // of its lines on top of each other.
        var panelHeight = PanelHeight(addonName);
        if (panelHeight > maxHeight)
            maxHeight = panelHeight;

        // A node without wrapping measures a long line as one line, while the game still wraps
        // it inside the box. Keep the box width before measuring so wrapping uses the real box.
        var boxWidth = Math.Max(saved.OriginalWidth, node->Width);
        if (boxWidth > 0)
            node->Width = boxWidth;

        node->TextFlags |= TextFlags.WordWrap;

        // Measure from the size the game gave the node, not from a size a previous
        // fitted line left behind.
        node->FontSize = saved.OriginalFontSize;
        _resizeNode(node);

        var address = (nint)node;
        var fitted = ChooseFittingFontSize(node->FontSize, MinimumFitFontSize, maxHeight, size =>
        {
            var current = (AtkTextNode*)address;
            if (boxWidth > 0)
                current->Width = boxWidth;
            current->FontSize = size;
            _resizeNode(current);
            return current->Height;
        });

        if (fitted is not byte fontSize)
        {
            _log.Debug(
                "Native text: {Addon} node {NodeId} needs more room than the game gave it; keeping the game text.",
                addonName, nodeId);
            Restore(addonName, nodeId);
            return false;
        }

        if (boxWidth > 0)
            node->Width = boxWidth;
        node->FontSize = fontSize;
        _resizeNode(node);
        if (boxWidth > 0 && node->Width < boxWidth)
            node->Width = boxWidth;

        _saved[key] = saved with
        {
            AppliedUtf8 = node->NodeText.AsSpan().ToArray(),
            FitFontSize = fontSize,
            FitLineSpacing = node->LineSpacing,
            FitWidth = boxWidth > 0 ? boxWidth : null,
        };

        if (fontSize < saved.OriginalFontSize || node->LineSpacing != saved.OriginalLineSpacing)
        {
            _log.Debug(
                "Native text: fitted {Addon} node {NodeId} into {Height}px at font {FontSize} (from {Original}).",
                addonName, nodeId, node->Height, fontSize, saved.OriginalFontSize);
        }

        return true;
    }

    /// <summary>
    /// Height of the addon's own window, which is the room a line has before it has to be
    /// shrunk. Zero when the addon is not up.
    /// </summary>
    private ushort PanelHeight(string addonName)
        => _resolvePanelHeight(addonName);

    private ushort ResolveLivePanelHeight(string addonName)
    {
        if (_gameGui is null)
            return 0;

        var addon = _gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
        if (addon is null)
            return 0;

        var window = addon->WindowNode;
        var height = window is not null ? window->AtkResNode.Height : (ushort)0;
        if (height == 0 && addon->RootNode is not null)
            height = addon->RootNode->Height;

        return height;
    }

    /// <summary>
    /// Picks the largest font size at or below <paramref name="startFontSize"/> whose
    /// measured height fits <paramref name="maxHeight"/>. Returns null when even the
    /// smallest allowed size does not fit. The measuring is a callback, so the policy is
    /// tested without a live node.
    /// </summary>
    internal static byte? ChooseFittingFontSize(
        byte startFontSize,
        byte minimumFontSize,
        ushort maxHeight,
        Func<byte, ushort> measureHeight)
    {
        for (var size = startFontSize; size >= minimumFontSize; size--)
        {
            if (measureHeight(size) <= maxHeight)
                return size;

            if (size == minimumFontSize)
                break;
        }

        return null;
    }

    /// <summary>
    /// Writes into one exact text node. Selection dialogs can have several nodes with
    /// the same node id, so writing by id can change the wrong node.
    /// </summary>
    public bool WriteAt(string addonName, nint address, string? text, bool allowEmpty = false, nint addonAddress = 0)
    {
        if (text is null || (!allowEmpty && string.IsNullOrWhiteSpace(text)))
            return false;

        var node = (AtkTextNode*)address;
        if (node is null || node->AtkResNode.Type != NodeType.Text)
            return false;

        var key = (addonName, address);
        var currentSpan = node->NodeText.AsSpan();
        var hasSaved = _savedAt.TryGetValue(key, out var saved);
        var isOurText = hasSaved && currentSpan.SequenceEqual(saved.AppliedUtf8);
        if (isOurText && string.Equals(saved.Written, text, StringComparison.Ordinal))
            return true;

        var writtenUtf8 = Encoding.UTF8.GetBytes(text);

        if (!hasSaved && currentSpan.SequenceEqual(writtenUtf8))
        {
            // The text is already right, but a caller can still change the node's flags or
            // size afterwards. Keep an original so RestoreAt can put those back.
            _savedAt[key] = new SavedText(SeStringNodeText.CopyNullTerminated(currentSpan), text, writtenUtf8, currentSpan.ToArray(), default,
                node->TextColor, node->EdgeColor, node->TextFlags, node->Width, node->Height,
                node->FontSize, node->LineSpacing, AddonAddress: addonAddress);
            return true;
        }

        var originalUtf8 = isOurText ? saved.OriginalUtf8 : SeStringNodeText.CopyNullTerminated(currentSpan);
        var originalTextColor = node->TextColor;
        var originalEdgeColor = node->EdgeColor;
        var originalFlags = node->TextFlags;
        var originalWidth = node->Width;
        var originalHeight = node->Height;
        var originalFontSize = node->FontSize;
        var originalLineSpacing = node->LineSpacing;

        _setText(node, text);
        _resizeNode(node);
        var appliedUtf8 = node->NodeText.AsSpan().ToArray();

        _savedAt[key] = isOurText
            ? saved with { OriginalUtf8 = originalUtf8, Written = text, WrittenUtf8 = writtenUtf8, AppliedUtf8 = appliedUtf8, Reapplied = false, AddonAddress = addonAddress != 0 ? addonAddress : saved.AddonAddress }
            : new SavedText(originalUtf8, text, writtenUtf8, appliedUtf8, default,
                originalTextColor, originalEdgeColor, originalFlags, originalWidth, originalHeight,
                originalFontSize, originalLineSpacing, AddonAddress: addonAddress);

        _log.Debug("Native text: wrote {Length} chars into {Addon} node {NodeId} at {Address:X}.",
            text.Length, addonName, node->NodeId, address);
        return true;
    }

    /// <summary>
    /// Empties one node by id, saving the game's text so it can be put back. Used when
    /// the speaker name is hidden rather than untranslated.
    /// </summary>
    public bool Blank(string addonName, uint nodeId)
        => WriteCore(addonName, nodeId, string.Empty, default, allowEmpty: true);

    /// <summary>Drops the saved text for an exact node without writing it back.</summary>
    public void ForgetAt(string addonName, nint address)
        => _savedAt.Remove((addonName, address));

    /// <summary>True when the exact node still holds text this writer put there.</summary>
    public bool IsStillOursAt(string addonName, nint address)
    {
        if (!_savedAt.TryGetValue((addonName, address), out var saved))
            return false;

        if (!_isAddonAlive(addonName, saved.AddonAddress))
            return false;

        var node = (AtkTextNode*)address;
        return node is not null
               && node->AtkResNode.Type == NodeType.Text
               && node->NodeText.AsSpan().SequenceEqual(saved.AppliedUtf8);
    }

    /// <summary>Clears an exact node if it still holds our text.</summary>
    public bool ClearIfStillOursAt(string addonName, nint address)
    {
        var key = (addonName, address);
        if (!_savedAt.Remove(key, out var saved))
            return false;

        if (!_isAddonAlive(addonName, saved.AddonAddress))
            return false;

        var node = (AtkTextNode*)address;
        if (node is null || node->AtkResNode.Type != NodeType.Text)
            return false;

        if (!node->NodeText.AsSpan().SequenceEqual(saved.AppliedUtf8))
            return true;

        _setText(node, string.Empty);
        _resizeNode(node);
        _log.Debug("Native text: cleared stale text in {Addon} node {NodeId} at {Address:X}.",
            addonName, node->NodeId, address);
        return true;
    }

    /// <summary>Reapplies the saved text to an exact node.</summary>
    public bool ReapplyAt(string addonName, nint address)
    {
        var key = (addonName, address);
        if (!_savedAt.TryGetValue(key, out var saved))
            return false;

        if (!_isAddonAlive(addonName, saved.AddonAddress))
            return false;

        var node = (AtkTextNode*)address;
        if (node is null || node->AtkResNode.Type != NodeType.Text)
            return false;

        if (node->NodeText.AsSpan().SequenceEqual(saved.AppliedUtf8))
        {
            ApplyStyle(node, saved.Style);
            ApplyFit(node, saved);
            return false;
        }

        ApplyStyle(node, saved.Style);
        ApplyFit(node, saved);
        _setText(node, saved.Written);
        _resizeNode(node);

        var postSpan = node->NodeText.AsSpan();
        var updated = !postSpan.SequenceEqual(saved.AppliedUtf8)
            ? saved with { AppliedUtf8 = postSpan.ToArray() }
            : saved;

        if (!updated.Reapplied)
        {
            _savedAt[key] = updated with { Reapplied = true };
            _log.Debug("Native text: the game replaced {Addon} node {NodeId} at {Address:X}; keeping the Chinese for this line.",
                addonName, node->NodeId, address);
        }
        else if (!ReferenceEquals(updated.AppliedUtf8, saved.AppliedUtf8))
        {
            _savedAt[key] = updated;
        }

        return true;
    }

    /// <summary>
    /// Writes a line again when the game has replaced it. Runs on every draw of the
    /// <c>Talk</c> window, so it compares the node's bytes with the last write and
    /// allocates nothing when the text still matches.
    /// </summary>
    /// <returns>True when the game's text had to be replaced.</returns>
    public bool Reapply(string addonName, uint nodeId)
        => Reapply(addonName, nodeId, liveAddon: null);

    public bool Reapply(string addonName, uint nodeId, AtkUnitBase* liveAddon)
    {
        var key = (addonName, nodeId);
        if (!_saved.TryGetValue(key, out var saved))
            return false;

        var node = liveAddon is not null
            ? liveAddon->GetTextNodeById(nodeId)
            : GetNode(addonName, nodeId);
        if (node is null)
            return false;

        // Utf8String.AsSpan() is a view over the node's buffer, so this compare does
        // not allocate. ToString() here would allocate on every frame.
        if (node->NodeText.AsSpan().SequenceEqual(saved.AppliedUtf8))
            return false;

        ApplyStyle(node, saved.Style);
        ApplyFit(node, saved);
        if (saved.FitFontSize.HasValue && saved.FitWidth is > 0)
            node->TextFlags |= TextFlags.WordWrap;
        _setText(node, saved.Written);
        _resizeNode(node);
        if (saved.FitWidth is ushort fitWidth && fitWidth > 0 && node->Width < fitWidth)
            node->Width = fitWidth;
        else if (nodeId == TalkTextNodeId && saved.OriginalWidth >= 120 && node->Width < saved.OriginalWidth)
            node->Width = saved.OriginalWidth;

        var postSpan = node->NodeText.AsSpan();
        var updated = !postSpan.SequenceEqual(saved.AppliedUtf8)
            ? saved with { AppliedUtf8 = postSpan.ToArray() }
            : saved;

        if (!updated.Reapplied)
        {
            // Log once per line: the game replaces the node on each frame of the text
            // stream, and a log per frame would bury everything else.
            _saved[key] = updated with { Reapplied = true };
            _log.Debug("Native text: the game replaced {Addon} node {NodeId}; keeping the Chinese for this line.",
                addonName, nodeId);
        }
        else if (!ReferenceEquals(updated.AppliedUtf8, saved.AppliedUtf8))
        {
            _saved[key] = updated;
        }

        return true;
    }

    /// <summary>
    /// Drops the saved text for a node without writing it back. Used when a line has no
    /// translation: the next <see cref="Reapply"/> must not put the previous line's
    /// Chinese over it.
    /// </summary>
    public void Forget(string addonName, uint nodeId)
        => _saved.Remove((addonName, nodeId));

    /// <summary>
    /// True when the node still holds the text this writer put there. Used before a
    /// second pass so a translation is not looked up again while it is on screen.
    /// </summary>
    public bool IsStillOurs(string addonName, uint nodeId)
    {
        var key = (addonName, nodeId);
        if (!_saved.TryGetValue(key, out var saved))
            return false;

        var node = GetNode(addonName, nodeId);
        return node is not null && node->NodeText.AsSpan().SequenceEqual(saved.AppliedUtf8);
    }

    /// <summary>
    /// Clears a node that still holds text from the previous line. If the game has
    /// already replaced it with the current line's text, leave that text alone.
    /// Used for a speaker name when the current line has no speaker.
    /// </summary>
    public bool ClearIfStillOurs(string addonName, uint nodeId)
    {
        var key = (addonName, nodeId);
        if (!_saved.Remove(key, out var saved))
            return false;

        var node = GetNode(addonName, nodeId);
        if (node is null)
            return false;

        if (!node->NodeText.AsSpan().SequenceEqual(saved.AppliedUtf8))
            return true;

        node->TextColor = saved.OriginalTextColor;
        node->EdgeColor = saved.OriginalEdgeColor;
        node->TextFlags = saved.OriginalFlags;
        node->FontSize = saved.OriginalFontSize;
        node->LineSpacing = saved.OriginalLineSpacing;
        node->Width = saved.OriginalWidth;
        node->Height = saved.OriginalHeight;
        _setText(node, string.Empty);
        _log.Debug("Native text: cleared stale text in {Addon} node {NodeId}.",
            addonName, nodeId);
        return true;
    }

    /// <summary>Puts the game's own text back into one node.</summary>
    public void Restore(string addonName, uint nodeId)
    {
        var key = (addonName, nodeId);
        if (!_saved.Remove(key, out var saved))
            return;

        var node = GetNode(addonName, nodeId);
        if (node is null)
        {
            _log.Debug("Native text: node {NodeId} in {Addon} is gone; nothing to restore.",
                nodeId, addonName);
            return;
        }

        node->TextColor = saved.OriginalTextColor;
        node->EdgeColor = saved.OriginalEdgeColor;
        node->FontSize = saved.OriginalFontSize;
        node->LineSpacing = saved.OriginalLineSpacing;
        DrawNodeSwapper.RestoreOriginalTextWithoutRewrap(
            node,
            saved.OriginalUtf8,
            saved.OriginalFlags,
            saved.OriginalWidth,
            saved.OriginalHeight,
            _setBytes);

        _log.Debug("Native text: restored {Length} bytes in {Addon} node {NodeId}.",
            Math.Max(0, saved.OriginalUtf8.Length - 1), addonName, nodeId);
    }

    /// <summary>Puts the game's own text back into every node of one addon this writer changed.</summary>
    public void RestoreAddon(string addonName)
    {
        _idKeyScratch.Clear();
        foreach (var key in _saved.Keys)
        {
            if (string.Equals(key.Addon, addonName, StringComparison.Ordinal))
                _idKeyScratch.Add(key);
        }

        for (var i = 0; i < _idKeyScratch.Count; i++)
            Restore(_idKeyScratch[i].Addon, _idKeyScratch[i].NodeId);

        _addrKeyScratch.Clear();
        foreach (var key in _savedAt.Keys)
        {
            if (string.Equals(key.Addon, addonName, StringComparison.Ordinal))
                _addrKeyScratch.Add(key);
        }

        for (var i = 0; i < _addrKeyScratch.Count; i++)
            RestoreAt(_addrKeyScratch[i].Addon, _addrKeyScratch[i].Address);
    }

    /// <summary>Puts the game's own text back into every node this writer changed.</summary>
    public void RestoreAll()
    {
        _idKeyScratch.Clear();
        foreach (var key in _saved.Keys)
            _idKeyScratch.Add(key);

        for (var i = 0; i < _idKeyScratch.Count; i++)
            Restore(_idKeyScratch[i].Addon, _idKeyScratch[i].NodeId);

        _addrKeyScratch.Clear();
        foreach (var key in _savedAt.Keys)
            _addrKeyScratch.Add(key);

        for (var i = 0; i < _addrKeyScratch.Count; i++)
            RestoreAt(_addrKeyScratch[i].Addon, _addrKeyScratch[i].Address);
    }

    /// <summary>Puts the game's own text back into one exact node.</summary>
    public void RestoreAt(string addonName, nint address)
    {
        var key = (addonName, address);
        if (!_savedAt.Remove(key, out var saved))
            return;

        if (!_isAddonAlive(addonName, saved.AddonAddress))
            return;

        var node = (AtkTextNode*)address;
        if (node is null || node->AtkResNode.Type != NodeType.Text)
            return;

        node->TextColor = saved.OriginalTextColor;
        node->EdgeColor = saved.OriginalEdgeColor;
        node->FontSize = saved.OriginalFontSize;
        node->LineSpacing = saved.OriginalLineSpacing;
        DrawNodeSwapper.RestoreOriginalTextWithoutRewrap(
            node,
            saved.OriginalUtf8,
            saved.OriginalFlags,
            saved.OriginalWidth,
            saved.OriginalHeight,
            _setBytes);
        _log.Debug("Native text: restored {Length} bytes in {Addon} node {NodeId} at {Address:X}.",
            Math.Max(0, saved.OriginalUtf8.Length - 1), addonName, node->NodeId, address);
    }

    private AtkTextNode* GetNode(string addonName, uint nodeId)
        => _resolveNode(addonName, nodeId);

    private bool IsLiveAddonAlive(string addonName, nint addonAddress)
    {
        if (_gameGui is null)
            return false;

        var addon = _gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
        return addon is not null && (addonAddress == 0 || (nint)addon == addonAddress);
    }

    private AtkTextNode* ResolveLiveNode(string addonName, uint nodeId)
    {
        if (_gameGui is null)
            return null;

        var addon = _gameGui.GetAddonByName<AtkUnitBase>(addonName, 1);
        return addon is null ? null : addon->GetTextNodeById(nodeId);
    }

    /// <summary>Puts back the size and leading a fitted line needed, after the game redrew the node.</summary>
    private static void ApplyFit(AtkTextNode* node, SavedText saved)
    {
        if (saved.FitWidth is ushort fitWidth && fitWidth > 0)
            node->Width = fitWidth;

        if (saved.FitFontSize is byte fontSize)
            node->FontSize = fontSize;

        if (saved.FitLineSpacing is byte lineSpacing)
            node->LineSpacing = lineSpacing;
    }

    private void ApplyStyle(AtkTextNode* node, UiTextStyle style)
    {
        if (style.ForegroundKey is not ushort foregroundKey
            && style.GlowKey is not ushort)
        {
            return;
        }

        if (_dataManager is null)
            return;

        var sheet = _dataManager.GetExcelSheet<UIColor>();
        if (sheet is null)
            return;

        if (style.ForegroundKey is ushort fgKey
            && sheet.GetRowOrDefault(fgKey) is { } foreground)
        {
            node->TextColor = ToByteColor(foreground.Dark);
        }

        if (style.GlowKey is ushort glowKey
            && sheet.GetRowOrDefault(glowKey) is { } glow)
        {
            node->EdgeColor = ToByteColor(glow.Light);
            node->TextFlags |= TextFlags.Edge;
        }
    }

    private static ByteColor ToByteColor(uint rgba)
        => new()
        {
            R = (byte)(rgba >> 24),
            G = (byte)(rgba >> 16),
            B = (byte)(rgba >> 8),
            A = (byte)rgba,
        };

    private readonly record struct GameNodeDefaults(
        ushort Width,
        ushort Height,
        TextFlags Flags,
        byte FontSize,
        byte LineSpacing);

    private readonly record struct SavedText(
        byte[] OriginalUtf8,
        string Written,
        byte[] WrittenUtf8,
        byte[] AppliedUtf8,
        UiTextStyle Style,
        ByteColor OriginalTextColor,
        ByteColor OriginalEdgeColor,
        TextFlags OriginalFlags,
        ushort OriginalWidth,
        ushort OriginalHeight,
        byte OriginalFontSize,
        byte OriginalLineSpacing,
        bool Reapplied = false,
        byte? FitFontSize = null,
        byte? FitLineSpacing = null,
        ushort? FitWidth = null,
        nint AddonAddress = 0);
}
