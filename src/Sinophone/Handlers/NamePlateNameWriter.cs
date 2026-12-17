using Sinophone.Display;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Gui.NamePlate;
using Dalamud.Game.Text.SeStringHandling;
using Sinophone.Diagnostics;

namespace Sinophone.Handlers;

/// <summary>
/// Translates the game's own nameplates, so the game draws the Chinese name above every
/// visible NPC or object with the font, size, and position it uses for the English name.
/// </summary>
/// <remarks>
/// The name is replaced through Dalamud's nameplate API, before the game lays the plate
/// out. The game then measures the text and bakes the plate at its own size, so a wider
/// Chinese name is not clipped and the shared bake texture stays intact.
/// <para>
/// Writing the text node after the addon update and marking the plate for baking does not
/// do that. The bake keeps the size the game gave the English name, so the sides of a
/// wider name are cut off, and fitting the text by changing the plate's size fields fights
/// the game's own measuring and damages names on other plates.
/// </para>
/// <para>
/// A plate slot carries no object id, so the translation follows the name text. Two visible
/// objects with the same name both get the same Chinese name. Player names are left alone.
/// </para>
/// </remarks>
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public sealed class NamePlateNameWriter
{
    private const int MaxSeStringCacheSize = 2048;

    private readonly INamePlateGui _namePlateGui;
    private readonly Configuration _configuration;
    private readonly Func<TranslationStore?> _getStore;
    private readonly PluginLog _log;
    private readonly FailureRecorder? _failures;
    private readonly INamePlateGui.OnPlateUpdateDelegate _onPlateUpdate;
    private readonly Dictionary<(string Text, bool ShowEnglish), SeString> _seStringCache = new();

    private bool _enabled;

    public NamePlateNameWriter(
        INamePlateGui namePlateGui,
        Configuration configuration,
        Func<TranslationStore?> getStore,
        IPluginLog log,
        FailureRecorder? failures = null)
    {
        _namePlateGui = namePlateGui;
        _configuration = configuration;
        _getStore = getStore;
        _failures = failures;
        _log = new PluginLog(log, configuration, LogCategory.NamePlates);
        _onPlateUpdate = OnPlateUpdate;
    }

    /// <summary>
    /// Starts translating plates. <see cref="Reset"/> asks the game to lay out every
    /// visible plate again, so plates already on screen change without waiting for an update.
    /// </summary>
    public void Enable()
    {
        if (_enabled)
            return;

        _enabled = true;
        _namePlateGui.OnNamePlateUpdate += _onPlateUpdate;
        _namePlateGui.RequestRedraw();
        _log.Debug("Native names: translating every visible nameplate.");
    }

    /// <summary>Stops translating and asks the game to draw its own names again.</summary>
    public void Disable()
    {
        if (!_enabled)
            return;

        _enabled = false;
        _namePlateGui.OnNamePlateUpdate -= _onPlateUpdate;
        _seStringCache.Clear();

        // The game rewrites every name from its own data on a full update, which puts the
        // English names back on screen.
        _namePlateGui.RequestRedraw();
        _log.Debug("Native names: stopped translating nameplates.");
    }

    /// <summary>
    /// Lays out every visible plate again. Call after the translation data changes, because
    /// the Chinese text may belong to another variant.
    /// </summary>
    public void Reset()
    {
        _seStringCache.Clear();
        if (_enabled)
            _namePlateGui.RequestRedraw();
    }

    /// <summary>
    /// Builds the text written into the nameplate. A plate holds one line, so the English
    /// name follows the Chinese name in brackets when it is shown.
    /// </summary>
    internal static string FormatNamePlateText(string chineseName, string englishName, bool showEnglish)
    {
        if (!showEnglish || string.IsNullOrWhiteSpace(englishName))
            return chineseName;

        return $"{chineseName} ({englishName})";
    }

    /// <summary>
    /// Runs inside the nameplate addon update, before the game sets the plate's text. Only
    /// plates with a new or changed name are passed in, so this is not a per-frame path.
    /// </summary>
    private void OnPlateUpdate(
        INamePlateUpdateContext context,
        IReadOnlyList<INamePlateUpdateHandler> handlers)
    {
        if (!_enabled)
            return;

        var nameplatesEnabled = NativeUiPolicy.IsInGameText(_configuration, TranslationSurface.Nameplates);
        var interactablesEnabled = NativeUiPolicy.IsInGameText(_configuration, TranslationSurface.Interactables);
        if (!nameplatesEnabled && !interactablesEnabled)
            return;

        HookGuard.Run(_log, "Nameplate", () => UpdatePlates(handlers, nameplatesEnabled, interactablesEnabled));
    }

    private void UpdatePlates(
        IReadOnlyList<INamePlateUpdateHandler> handlers,
        bool nameplatesEnabled,
        bool interactablesEnabled)
    {
        var store = _getStore();
        if (store is null)
            return;

        var nameplateShowEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Nameplates).ShowEnglish;
        var interactableShowEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Interactables).ShowEnglish;

        foreach (var handler in handlers)
        {
            // Player names are chosen by the player and are never translated.
            if (handler.PlayerCharacter is not null)
                continue;

            var surface = SurfaceFor(handler.GameObject);
            var isInteractable = surface == TranslationSurface.Interactables;
            var surfaceEnabled = isInteractable ? interactablesEnabled : nameplatesEnabled;
            if (!surfaceEnabled)
                continue;

            var showEnglish = isInteractable ? interactableShowEnglish : nameplateShowEnglish;

            var englishName = handler.Name.TextValue;
            if (englishName.Length > 0)
            {
                var (sheet, rowId) = IdentifyNameSource(handler.GameObject);
                var chineseName = Translate(store, sheet, rowId, englishName);
                if (chineseName is not null)
                {
                    var text = FormatNamePlateText(chineseName, englishName, showEnglish);
                    handler.NameParts.Text = GetOrBuildSeString(text, showEnglish);
                    _log.Debug("Native name: {English} -> {Chinese}.", englishName, text);
                }
            }

            if (isInteractable)
                continue;

            var englishTitle = handler.Title.TextValue;
            if (englishTitle.Length > 0 && store.TryGetName(englishTitle, out var chineseTitle))
            {
                var titleText = FormatNamePlateText(chineseTitle, englishTitle, showEnglish);
                handler.TitleParts.Text = GetOrBuildSeString(titleText, showEnglish);
                _log.Debug("Native nameplate title: {English} -> {Chinese}.", englishTitle, titleText);
            }
        }
    }

    private SeString GetOrBuildSeString(string text, bool showEnglish)
    {
        var key = (text, showEnglish);
        if (_seStringCache.TryGetValue(key, out var cached))
            return cached;

        var built = new SeStringBuilder().AddText(text).Build();
        if (_seStringCache.Count < MaxSeStringCacheSize)
            _seStringCache[key] = built;
        return built;
    }

    internal static TranslationSurface SurfaceFor(IGameObject? gameObject)
        => gameObject?.ObjectKind is ObjectKind.EventObj or ObjectKind.Treasure or ObjectKind.Aetheryte
            ? TranslationSurface.Interactables
            : TranslationSurface.Nameplates;

    internal static (string? Sheet, uint RowId) IdentifyNameSource(IGameObject? gameObject)
    {
        if (gameObject is null)
            return (null, 0);

        return gameObject.ObjectKind switch
        {
            ObjectKind.BattleNpc when gameObject is IBattleNpc bnpc && bnpc.NameId != 0
                => ("BNpcName", bnpc.NameId),
            ObjectKind.EventNpc when gameObject.BaseId != 0
                => ("ENpcResident", gameObject.BaseId),
            ObjectKind.EventObj or ObjectKind.Treasure or ObjectKind.Aetheryte when gameObject.BaseId != 0
                => ("EObjName", gameObject.BaseId),
            _ => (null, 0),
        };
    }

    internal static string? ResolveName(
        TranslationStore store,
        string? sheet,
        uint rowId,
        string englishName,
        FailureTrace? trace = null)
    {
        if (sheet is not null && rowId != 0 && store.TryGetNameById(sheet, rowId, out var idName, trace))
            return idName;

        return store.TryGetName(englishName, out var textName, trace) ? textName : null;
    }

    private string? Translate(TranslationStore store, string? sheet, uint rowId, string englishName)
    {
        var trace = _failures?.Begin("nameplate", nameof(NamePlateNameWriter), englishName);
        if (sheet is not null && rowId != 0)
        {
            trace?.Input("sheet", sheet);
            trace?.Input("row", rowId.ToString());
        }

        var chineseName = ResolveName(store, sheet, rowId, englishName, trace);
        if (chineseName is null)
        {
            trace?.Finish(FailureOutcome.Miss, "no-translation");
            return null;
        }

        trace?.Finish(FailureOutcome.Hit);
        return chineseName;
    }
}
