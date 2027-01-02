using Sinophone.Display;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Gui.NamePlate;
using Dalamud.Game.Text.SeStringHandling;
using Sinophone.Diagnostics;
using Sinophone.NativeUi;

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
public sealed class NamePlateNameWriter : IDisposable
{
    private const int MaxSeStringCacheSize = 2048;

    private readonly INamePlateGui _namePlateGui;
    private readonly Configuration _configuration;
    private readonly Func<TranslationStore?> _getStore;
    private readonly Func<NativeSurfaceLookup?>? _getLookup;
    private readonly PluginLog _log;
    private readonly FailureRecorder? _failures;
    private readonly INamePlateGui.OnPlateUpdateDelegate _onPlateUpdate;
    private readonly Dictionary<string, SeString> _seStringCache = new(StringComparer.Ordinal);

    private bool _enabled;

    public NamePlateNameWriter(
        INamePlateGui namePlateGui,
        Configuration configuration,
        Func<TranslationStore?> getStore,
        IPluginLog log,
        FailureRecorder? failures = null,
        Func<NativeSurfaceLookup?>? getLookup = null)
    {
        _namePlateGui = namePlateGui;
        _configuration = configuration;
        _getStore = getStore;
        _getLookup = getLookup;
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
    /// Decodes a Dalamud <see cref="SeString"/> via <see cref="SeStringNodeText"/> so binary
    /// <c>Hyphen</c> (<c>02 1F 01 03</c>) maps to ASCII <c>'-'</c> and <c>NonBreakingSpace</c>
    /// (<c>02 1D 01 03</c>) maps to <c>' '</c> instead of <see cref="SeString.TextValue"/>'s
    /// en-dash and dropped space.
    /// </summary>
    internal static string ReadCleanSeString(SeString? value)
        => SeStringNodeText.ReadCleanSeString(value);

    /// <summary>
    /// Builds the text written into the nameplate. A plate holds one line, so the English
    /// name follows the Chinese name in brackets when it is shown.
    /// </summary>
    internal static string FormatNamePlateText(string chineseName, string englishName, bool showEnglish)
        => NativeSurfaceLookup.FormatBilingual(chineseName, englishName?.Trim(), showEnglish);

    /// <summary>
    /// Runs inside the nameplate addon update, before the game sets the plate's text. Only
    /// plates with a new or changed name are passed in, so this is not a per-frame path.
    /// </summary>
    private void OnPlateUpdate(
        INamePlateUpdateContext context,
        IReadOnlyList<INamePlateUpdateHandler> handlers)
    {
        if (!_enabled || !_configuration.Enabled)
            return;

        var nameplatesEnabled = NativeUiPolicy.IsInGameText(_configuration, TranslationSurface.Nameplates);
        var interactablesEnabled = NativeUiPolicy.IsInGameText(_configuration, TranslationSurface.Interactables);
        var minionsEnabled = NativeUiPolicy.IsInGameText(_configuration, TranslationSurface.MinionsAndPets);
        if (!nameplatesEnabled && !interactablesEnabled && !minionsEnabled)
            return;

        HookGuard.Run(
            _log,
            "Nameplate",
            (Self: this, Handlers: handlers, Nameplates: nameplatesEnabled, Interactables: interactablesEnabled, Minions: minionsEnabled),
            static state => state.Self.UpdatePlates(state.Handlers, state.Nameplates, state.Interactables, state.Minions));
    }

    private void UpdatePlates(
        IReadOnlyList<INamePlateUpdateHandler> handlers,
        bool nameplatesEnabled,
        bool interactablesEnabled,
        bool minionsEnabled)
    {
        var store = _getStore();
        var lookup = _getLookup?.Invoke();
        if (store is null && lookup is null)
            return;

        var nameplateShowEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Nameplates).ShowEnglish;
        var interactableShowEnglish = _configuration.SurfaceSettingsFor(TranslationSurface.Interactables).ShowEnglish;

        foreach (var handler in handlers)
        {
            // Player characters, player-named retainers/chocobos, and non-NPC/interactable objects
            // are never translated.
            if (handler.PlayerCharacter is not null
                || !IsSupportedNamePlate(handler.NamePlateKind, handler.GameObject))
            {
                continue;
            }

            var surface = SurfaceFor(handler.GameObject);
            var surfaceEnabled = surface switch
            {
                TranslationSurface.Interactables => interactablesEnabled,
                TranslationSurface.MinionsAndPets => minionsEnabled,
                _ => nameplatesEnabled,
            };
            if (!surfaceEnabled)
                continue;

            var showEnglish = surface switch
            {
                TranslationSurface.Interactables => interactableShowEnglish,
                TranslationSurface.MinionsAndPets => false,
                _ => nameplateShowEnglish,
            };

            var englishName = ReadCleanSeString(handler.Name);
            if (englishName.Length > 0)
            {
                var (sheet, rowId) = IdentifyNameSource(handler.GameObject);
                var isPet = surface == TranslationSurface.MinionsAndPets
                            && !string.Equals(sheet, "Companion", StringComparison.Ordinal);
                var chineseName = Translate(store, lookup, sheet, rowId, englishName, isPet);
                if (chineseName is not null)
                {
                    var text = FormatNamePlateText(chineseName, englishName, showEnglish);
                    handler.NameParts.Text = GetOrBuildSeString(text);
                    _log.Debug("Native name: {English} -> {Chinese}.", englishName, text);
                }
            }

            if (surface is TranslationSurface.Interactables or TranslationSurface.MinionsAndPets || store is null)
                continue;

            var englishTitle = ReadCleanSeString(handler.Title);
            if (englishTitle.Length > 0)
            {
                var chineseTitle = ResolveTitle(store, handler.GameObject, englishTitle);
                if (chineseTitle is not null)
                {
                    var titleText = FormatNamePlateText(chineseTitle, englishTitle, showEnglish);
                    handler.TitleParts.Text = GetOrBuildSeString(titleText);
                    _log.Debug("Native nameplate title: {English} -> {Chinese}.", englishTitle, titleText);
                }
            }
        }
    }

    private SeString GetOrBuildSeString(string text)
    {
        if (_seStringCache.TryGetValue(text, out var cached))
            return cached;

        var built = new SeStringBuilder().AddText(text).Build();
        if (_seStringCache.Count < MaxSeStringCacheSize)
            _seStringCache[text] = built;
        return built;
    }

    internal static bool IsSkippedBattleNpcSubKind(BattleNpcSubKind subKind)
        => subKind is BattleNpcSubKind.Buddy
            or BattleNpcSubKind.Player
            or BattleNpcSubKind.RaceChocobo;

    internal static bool IsSupportedNamePlate(NamePlateKind plateKind, IGameObject? gameObject)
        => plateKind is not (NamePlateKind.PlayerCharacter or NamePlateKind.Retainer)
           && IsSupportedGameObject(gameObject);

    internal static bool IsSupportedGameObject(IGameObject? gameObject)
    {
        if (gameObject is null)
            return false;

        return gameObject.ObjectKind switch
        {
            ObjectKind.BattleNpc => gameObject is not IBattleNpc bnpc
                                    || !IsSkippedBattleNpcSubKind(bnpc.BattleNpcKind),
            ObjectKind.EventNpc
                or ObjectKind.EventObj
                or ObjectKind.Treasure
                or ObjectKind.Aetheryte
                or ObjectKind.GatheringPoint
                or ObjectKind.Companion => true,
            _ => false,
        };
    }

    internal static TranslationSurface SurfaceFor(IGameObject? gameObject)
        => gameObject?.ObjectKind switch
        {
            ObjectKind.EventObj
                or ObjectKind.Treasure
                or ObjectKind.Aetheryte
                or ObjectKind.GatheringPoint => TranslationSurface.Interactables,
            ObjectKind.Companion => TranslationSurface.MinionsAndPets,
            ObjectKind.BattleNpc when gameObject is IBattleNpc { BattleNpcKind: BattleNpcSubKind.Pet }
                => TranslationSurface.MinionsAndPets,
            _ => TranslationSurface.Nameplates,
        };

    internal static (string? Sheet, uint RowId) IdentifyNameSource(IGameObject? gameObject)
    {
        if (gameObject is null)
            return (null, 0);

        return gameObject.ObjectKind switch
        {
            ObjectKind.BattleNpc when gameObject is IBattleNpc bnpc
                                      && !IsSkippedBattleNpcSubKind(bnpc.BattleNpcKind)
                                      && bnpc.NameId != 0
                => ("BNpcName", bnpc.NameId),
            ObjectKind.EventNpc when gameObject.BaseId != 0
                => ("ENpcResident", gameObject.BaseId),
            ObjectKind.Treasure when gameObject.BaseId != 0
                => ("Treasure", gameObject.BaseId),
            ObjectKind.EventObj or ObjectKind.Aetheryte when gameObject.BaseId != 0
                => ("EObjName", gameObject.BaseId),
            ObjectKind.GatheringPoint
                => ("GatheringPointName", 0u),
            ObjectKind.Companion when gameObject.BaseId != 0
                => ("Companion", gameObject.BaseId),
            _ => (null, 0),
        };
    }

    internal static string? ResolveTitle(
        TranslationStore? store,
        IGameObject? gameObject,
        string englishTitle,
        FailureTrace? trace = null)
    {
        if (store is null || string.IsNullOrWhiteSpace(englishTitle))
            return null;

        if (gameObject is { ObjectKind: ObjectKind.EventNpc, BaseId: > 0 }
            && store.TryGetNameById("ENpcResident.Title", gameObject.BaseId, out var idTitle, trace))
        {
            return idTitle;
        }

        return store.TryGetName(englishTitle, out var textTitle, trace) ? textTitle : null;
    }

    internal static string? ResolveName(
        TranslationStore store,
        string? sheet,
        uint rowId,
        string englishName,
        FailureTrace? trace = null)
        => ResolveName(store, lookup: null, sheet, rowId, englishName, trace);

    internal static string? ResolveName(
        TranslationStore? store,
        NativeSurfaceLookup? lookup,
        string? sheet,
        uint rowId,
        string englishName,
        FailureTrace? trace = null,
        bool isPet = false)
    {
        if (string.Equals(sheet, "Companion", StringComparison.Ordinal))
        {
            if (rowId != 0 && lookup is not null && lookup.Collectibles.TryResolveCompanionById(rowId, out var companionCn, out _))
                return companionCn;

            if (rowId != 0 && store is not null && store.TryGetNameById("Companion", rowId, out var storeCompanionCn, trace))
                return storeCompanionCn;

            if (lookup is not null && lookup.Collectibles.TryResolveCompanionByEnglish(englishName, out var companionByEn))
                return companionByEn;

            return store is not null && store.TryGetName(englishName, out var companionFallback, trace)
                ? companionFallback
                : null;
        }

        if (string.Equals(sheet, "GatheringPointName", StringComparison.Ordinal))
        {
            if (lookup is not null && lookup.Maps.TryResolveGatheringPointByEnglish(englishName, out var gatheringCn))
                return gatheringCn;

            return store is not null && store.TryGetName(englishName, out var gatheringFallback, trace)
                ? gatheringFallback
                : null;
        }

        if (store is not null)
        {
            if (string.Equals(sheet, "Treasure", StringComparison.Ordinal))
            {
                if (rowId != 0 && store.TryGetNameById("Treasure", rowId, out var treasureCn, trace))
                    return treasureCn;

                if (rowId != 0 && store.TryGetNameById("EObjName", rowId, out var eobjFallbackCn, trace))
                    return eobjFallbackCn;

                if (store.TryGetName(englishName, out var treasureTextCn, trace))
                    return treasureTextCn;
            }
            else
            {
                if (sheet is not null && rowId != 0 && store.TryGetNameById(sheet, rowId, out var idName, trace))
                    return idName;

                if (store.TryGetName(englishName, out var textName, trace))
                    return textName;
            }
        }

        if (isPet && lookup is not null && lookup.Collectibles.TryResolveMinionTextByEnglish(englishName, out var petCn))
            return petCn;

        return null;
    }

    private string? Translate(
        TranslationStore? store,
        NativeSurfaceLookup? lookup,
        string? sheet,
        uint rowId,
        string englishName,
        bool isPet)
    {
        var trace = _failures?.Begin("nameplate", nameof(NamePlateNameWriter), englishName);
        if (sheet is not null && rowId != 0)
        {
            trace?.Input("sheet", sheet);
            trace?.Input("row", rowId.ToString());
        }

        var chineseName = ResolveName(store, lookup, sheet, rowId, englishName, trace, isPet);
        if (chineseName is null)
        {
            trace?.Finish(FailureOutcome.Miss, "no-translation");
            return null;
        }

        trace?.Finish(FailureOutcome.Hit);
        return chineseName;
    }

    public void Dispose() => Disable();
}
