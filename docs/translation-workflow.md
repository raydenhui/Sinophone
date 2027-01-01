# Translation workflow

This document explains how Sinophone builds translation data, loads and caches it, searches for matches, applies fallbacks, and hooks each in-game dialogue and UI surface.

Configuration version 9 uses one `SurfacePreference` mode per surface (`Off`, `NativePage` / Full native, `InGameText` / Compatible native, or `Overlay`; `Auto` is kept in config for migration compatibility) across 41 components (38 `NativeComponent` page owners + 3 window-scoped `SupersededByPageSurface` components: `Items` -> `OtherItemNames`, `Menus` -> `OtherMenus`, `ChatLog` -> `CombatAndLinkedChatLog`) in 3 categories (`StoryDialogue`, `NamesWorld`, `UiSystems`) and 10 expandable groups (`Quests`, `Names`, `Items`, `Actions`, `Statuses`, `Map`, `Menus`, `Duties`, `ChatLog`, `Social`), with 4 presets in `ComponentPresets` (`Plugin-safe`, `Story-focused`, `Full Chinese`, and `Overlay only`) plus 4 user-saved custom slots (`Custom 1`–`Custom 4`, with optional custom names) and portable JSON export/import in `ComponentProfiles`. See [component-coverage.md](component-coverage.md) for the authoritative user-facing per-component coverage matrix and **Show English** reference. Unlisted non-script sheets from future patches are dynamically classified via `NativeUiPolicy.ClassifyDynamicSheet` so they follow their owning component instead of leaking into `Others`, while plugin-matched sheets (`GcArmyExpedition`, `GoldSaucerTextData`, `TripleTriadRule`) intentionally fall to `Others`. The old per-surface booleans in this document are migration inputs only. `PageAllSheets` (developer Testing section override) overrides all per-surface modes to serve every compatible sheet as a game page. `NativeUiPolicy.ModeFor` is the runtime decision; `Claims` is true only while a page is serving.

## End-to-end architecture

Sinophone translates the client's text (English, Japanese, German, or French) using pre-built CN/TC lookup tables. No external translation API is called at runtime. Sheet rows and script lines are matched by the game's ids where it exposes one, so the same data serves every client language.

```mermaid
flowchart LR
    subgraph Source["Upstream Source & Manifest"]
        IXION["ixion Releases (sdo / userjoy SqPacks)"]
        MANIFEST["data/manifest.json"]
        IXION --> MANIFEST
    end

    subgraph Startup["Startup & Background Updates"]
        RAW["NativeRawDataStore"]
        LOADER["RawExdTranslationLoader"]
        CACHE["TranslationStoreCache (Sinophone.index.bin)"]
        EXT["SheetExtraction (4 ms/frame slices)"]
        STORE["TranslationStore"]
        FONT["FontManager (Async ImGui Atlas)"]
        MANIFEST --> RAW --> LOADER --> EXT --> STORE
        RAW --> CACHE
        CACHE --> STORE
    end

    subgraph Surfaces["In-Game Surface Handlers"]
        TALK["TalkHandler (Talk, TalkSubtitle)"]
        SEL["SelectionDialogHandler (6 Selection Addons)"]
        BUB["ChatBubbleHandler (_MiniTalk)"]
        NP["NamePlateNameWriter (Nameplates)"]
        ITEM["ItemNameHandler (ItemDetail)"]
        CHAT["ChatLogRestorer (IChatGui)"]
    end

    STORE --> TALK
    STORE --> SEL
    STORE --> BUB
    STORE --> NP
    STORE --> ITEM
    FONT --> TALK
    FONT --> ITEM
    TALK --> CHAT
    BUB --> CHAT
```

### Surface summary

| Component | In-game target | Hook mechanism | Search method | Display output | Fallback behavior |
| --- | --- | --- | --- | --- | --- |
| `TalkHandler` | `Talk`, `TalkSubtitle` | `IAddonLifecycle` + each addon's own `VirtualTable` (`OnSetup`, `OnRefresh`) | ID-first (`LuaTexts` key + row id / `EventFramework` row / cutscene sheet row), ambiguous script disambiguation, exact text, player placeholder, script template, branch-neutral | `OverlayWindow`, native text (`AtkValue` / nodes), or native pages, from the Talk mode: `InGameText` writes nodes, `TalkSubtitle` is laid out from its values | Text-node segment retry with the same context; `NativeTextWriter.WriteFitted` node fallback; `OverlayWindow`; optional English when `HideWhenNoTranslation` is off |
| `SelectionDialogHandler` | `SelectYesno`, `DifficultySelectYesNo`, `SelectString`, `SelectIconString`, `SelectOk`, `CutSceneSelectString` | `IAddonLifecycle` (`PostSetup`, `PostRefresh`, `PreDraw`, `PostDraw`, `PostHide`, `PostClose`, `PreFinalize`) | ID-first (`NameById`, `DialogueById` via `EventHandlerSelector` / cutscene row) -> `Addon` label -> dialogue lookup with scene and event script hints -> multi-template `AddonIndex.TryResolveText` -> punctuation trim (dialogue + Addon template) -> short label `+ "."` -> entity `NameIndex` fallback | `AtkTextNode` swapped to Chinese on `PreDraw` and restored to English on `PostDraw` | Unresolved templates or misses leave original English; `FitPromptLines` and `SelectionLayoutPolicy` preserve node alignment; runs as a `NativePage` fallback when `PageAllSheets` is off |
| `ChatBubbleHandler` | `_MiniTalk` (yells & default balloons) | `NpcYellBalloon.OpenBalloon` detour + `IAddonLifecycle` on `_MiniTalk` | Yells: `NpcYell.YellInfo` row ID -> dialogue lookup; Default balloons: plain text -> dialogue lookup | Yells: pre-layout text replacement; Balloons: in-place `BubbleTextNode` + `BubbleLayout.FitTo` | Misses keep English and are hashed so they are not re-queried every frame; no overlay |
| `BattleTalkHandler` | `UIModule` battle talk (`ShowBattleTalk`, `ShowBattleTalkImage`, `ShowBattleTalkSound`) | Virtual table hook at indices 198, 199, 201 | `NpcYell` row id -> dialogue lookup (id first), otherwise the normalized text; name via the line's dump alias, then `TryGetName` | UTF-8 name and text swapped before the game measures the box | A miss, a disabled setting, or a failed lookup passes the game's own pointers through; formats speaker names and translates missed lines in `NativePage` mode when `PageAllSheets` is off; no overlay |
| `NamePlateNameWriter` | Visible NPC / object / gathering point / summoned minion & pet nameplates | `INamePlateGui.OnNamePlateUpdate` | Row id first (`BNpcName`, `ENpcResident` name & `Title`, `EObjName`, `Treasure`, `GatheringPointName`, `Companion` via `CollectibleLookup`) -> case-insensitive `TryGetName` (with punctuation trim) | `NamePlateUpdateHandler.NameParts.Text` before game bakes plate | Skips players, retainers, Chocobo Companions (`BattleNpcSubKind.Buddy`), and non-NPC kinds; gates NPCs on `Names`, interactables/gathering points on `Interactables`, and minions + `BattleNpcSubKind.Pet` on `MinionsAndPets`; misses keep English; no overlay |
| `ItemNameHandler` | Hovered item (`ItemDetail`, `MiragePrismPrismItemDetail`) | `IGameGui.HoveredItemChanged`, `AgentMiragePrismPrismItemDetail.ItemId`, and `IAddonLifecycle` + `DrawNodeSwapper` + `TooltipVerticalReflow` | Names: row id (`Item` / `EventItem`) -> `TryGetNameById` / `TryGetName`. Descriptions: dynamic `NativeSurfaceLookup.TryResolveItemDescription` (`Item` col 2 / `EventItemHelp` col 0) by raw id (strips HQ/Collectible offsets, routes `>= 2,000,000` to `EventItemHelp`) | Names: `ItemNameWindow`, `ItemDetail.ItemNameText`, or matched title node in `MiragePrismPrismItemDetail` (`Items` mode). Descriptions: `AddonItemDetail.DescriptionText` or matched description node in `MiragePrismPrismItemDetail` with vertical reflow (`ItemDescriptions` mode) | `Items` (superseded by `OtherItemNames`) and `ItemDescriptions` gate independently (`NativeUiPolicy.Claims`); missing `ItemNameText` falls back to `ItemNameWindow`; unresolved descriptions or empty nodes stay English |
| `ShopHandler` | `Shop`, `InclusionShop`, `ShopExchangeCurrency`, `ShopExchangeItem`, `CollectablesShop`, `GrandCompanyExchange`, `FreeCompanyCreditShop`, `DisposalShop`, `LotteryExchangeShop`, `FittingShop`, `MiragePrismPrismBoxCrystallize`, `NeedGreed` | `IAddonLifecycle` (`PreDraw` + mandatory `PostDraw`) + `DrawNodeSwapper` + `AgentShop` / `AgentInclusionShop` / `AgentMiragePrismPrismBox` / `AgentLoot` | `ShopLookup` dynamic 17-sheet shop/category/welcome index plus `Item` / `EventItem` id & English lookup (`TranslationStore` id fallback); `ShopTextPolicy.TryTranslateSeString` preserves macros, HQ `\uE03C`, Collectible `\uE03D`, and stack/count suffixes | `AtkTextNode` swapped to Chinese on `PreDraw` and restored to exact original English bytes on `PostDraw` | Independent `Items` (superseded by `OtherItemNames`, with `ShowEnglish`) and `Shops` gating (`NativeUiPolicy.Claims`); `MiragePrismPrismBoxCrystallize` and `NeedGreed` gate on `Items` only; `Refresh()` only clears swaps so English stays intact between frames |
| `ActionStatusHandler` | `ActionMenu`, `ActionDetail`, `_CastBar`, `AOZNotebook`, `PvPCharacter` (`PvpProfile`), `Tooltip` (statuses) | `IAddonLifecycle` + `DrawNodeSwapper` | Raw `Action` / `ActionTransient` / `Trait` / `Status` / companion/mount/ornament sheets paired by row id (`NativeSurfaceLookup`), plus `ActionDescriptionEvaluator`; status tooltips are gated by `StatusNames` / `StatusDescriptions` and also match Chinese or bilingual status titles in mixed mode; hotbar `DetailKind.Companion`/`Mount`/`Ornament` gate on `MinionsAndPets`/`CollectibleNames` | `AtkTextNode` swapped to Chinese on `PreDraw` (persistent on `_CastBar`/`AOZNotebook`/`PvPCharacter`/`ActionMenu`, `ActionDetail`/`Tooltip` restored on hide/swap) | Unknown `DetailKind` values, window titles, and unresolved descriptions stay English |
| `PlaceNameHandler` | `AreaMap`, `_NaviMap`, `_LocationTitle`, `_LocationTitleShort`, `_DTR`, `Teleport`, `TelepotTown`, `Tooltip` (map markers & `_NaviMap` weather) | `IAddonLifecycle` + `DrawNodeSwapper` | `MapLookup` dynamic `PlaceName` / `Aetheryte` / `HousingAethernet` / `Weather` / `ExVersion` / `FishingSpot` / `GatheringPointName` / `Town` tables paired with `AgentTelepotTown.Data->Entries` row ids and `MapTextPolicy.TryTranslateSeString` | Persistent `PreDraw` swaps on `AreaMap` / `_NaviMap` / `_LocationTitle*` / `_DTR` / `Tooltip`; `PreDraw` swap + mandatory `PostDraw` English restore on `TelepotTown` / `Teleport` | Gates on `NativeUiPolicy.Claims(NativeComponent.Map)`; preserves coordinates, level/rank badges, PUA icons, and SeString macros; `Tooltip` runs in weather-only mode when only `_NaviMap` is visible and yields on status tooltips |
| `QuestHandler` | `_ToDoList`, `Journal`, `JournalDetail` (Quest/Leve-hosted), `JournalAccept`, `JournalResult`, `ScenarioTree`, `RecommendList` | `IAddonLifecycle` + `DrawNodeSwapper` + `JournalDetailHost` | `QuestLookup` dynamic `Quest` / `Leve` / `Journal*` tables + duty/Cosmic `_ToDoList` objectives (`*ContentTextData`, `WKSMissionText`) + async on-demand LRU-cached `quest/{dir}/{id}` `_TODO_`/`_SEQ_` scripts, plus `TranslationStore` fallback | Persistent `PreDraw` swaps on `_ToDoList` / `Journal` / Quest-hosted `JournalDetail` / `ScenarioTree` / `RecommendList`; `PreDraw` swap + mandatory `PostDraw` English restore on `JournalAccept` / `JournalResult` | Independent `Quests` and `QuestDetails` gating (`NativeUiPolicy.Claims`); yields on Duty/Raid-hosted `JournalDetail` instances; reward rows and unmatched text stay English |
| `DutyHandler` | `ContentsFinder`, `RaidFinder`, `JournalDetail` (Duty/Raid-hosted), `ContentsFinderConfirm`, `ContentsFinderStatus`, `ContentsInfo`, `ContentsNote`, `LookingForGroup`, `LookingForGroupDetail` | `IAddonLifecycle` + `DrawNodeSwapper` + `JournalDetailHost` | `DutyLookup` dynamic `ContentFinderCondition` (slots 1/2), `ContentFinderConditionTransient` (with `<If>` gender branches expanded), `ContentRoulette` (with reset-time normalization and CN `<SetResetTime><If>` reset-hour substitution), `ContentType`, `ContentUICategory`, `ContentsNote`, and `DeepDungeon` tables paired with `AgentContentsFinder`, `AgentRaidFinder`, `ContentsFinder.QueueInfo`, and `AgentLookingForGroup` row ids | Persistent `PreDraw` swaps on `ContentsFinder` / `RaidFinder` / Duty-hosted `JournalDetail` / `ContentsFinderConfirm` / `ContentsFinderStatus` / `ContentsInfo` / `ContentsNote`; `PreDraw` swap + mandatory `PostDraw` English restore on `LookingForGroup` / `LookingForGroupDetail` | Independent `Duties` and `DutyDescriptions` gating (`NativeUiPolicy.Claims`); player PF comments (`DescriptionTextNode`) and leader names (`PartyLeaderTextNode`) are never touched |
| `CollectibleHandler` | `MinionNoteBook`, `MountNoteBook`, `OrnamentNoteBook`, `TitleList`, `CharacterTitle` | `IAddonLifecycle` + `DrawNodeSwapper` + `AgentMinionNoteBook` / `AgentMountNoteBook` | `CollectibleLookup` dynamic `Companion`/`Mount`/`Ornament` (+ `Transient`), `Pet`, `MinionRace`, `MinionSkillType`, `Title` (masc/fem) paired with selected minion/mount `CurrentSelection->Id` | Persistent `PreDraw` swaps via `DrawNodeSwapper` (`WrapMultiLine` for descriptions, `PreserveLayout` / `GrowSingleLine` for list labels) | Independent `MinionsAndPets` and `CollectibleNames` gating (`NativeUiPolicy.Claims`); keeps `Companion`/`Pet` EXD pages original for PetRenamer; misses stay English |
| `CodexHandler` | `AkatsukiNote`, `WeeklyBingo`, `MYCWarResultNotebook`, `VVDNotebook`, `MKDLoreBook`, `QuestRedo`, `RelicNoteBook` | `IAddonLifecycle` + `DrawNodeSwapper` | `CodexLookup` dynamic 11-sheet index (`AkatsukiNoteString`, `MYCWarResultNotebook` cols 9/10, `VVDNotebookContents`, `VVDNotebookSeries`, `VVDVoteRouteLabel`, `MKDLore`, `WeeklyBingoText`, `QuestRedoChapterUI*`, `RelicNoteCategory`) with unique ellipsis-prefix matching -> `DutyLookup` (on `WeeklyBingo`) -> `MenuLookup` (static `Addon` chrome) | Persistent `PreDraw` swaps via `DrawNodeSwapper` (`maxWrapExtraHeight: 0` for scrollable panes) | Gates on `CodexAndNotes` (`NativeUiPolicy.Claims`); restores original English on hide, close, disable, or dispose; misses stay English |
| `MenuChromeHandler` | Curated 14-addon allowlist: `Character`, `CharacterStatus`, `CharacterInspect`, `CharacterClass`, `CharacterRepute`, `ConfigSystem`, `ConfigCharacter`, `ConfigKeybind`, `SystemMenu`, `_MainCommand`, `MainMenuSmall`, `_HudLayoutScreen`, `_HudLayoutWindow`, `Currency` | `IAddonLifecycle` + `DrawNodeSwapper` | `MenuLookup` static-only `Addon` (skips macro rows), `MainCommand`, `MainCommandCategory`, `ConfigKey`, `LogFilter`, `LogKind`, `ClassJob`, `BaseParam`, `BeastTribe`, plus `CollectibleLookup` (`Title`/`Race`/`Tribe`/`GuardianDeity`/`OnlineStatus`) on `Character`/`CharacterStatus`/`CharacterInspect` | Persistent `PreDraw` swaps via `DrawNodeSwapper` | Yields when `OtherMenus` serves `NativePage`; strict 14-addon allowlist; skips local & inspected player/FC/search comments, buddy examine, world names, numeric stats, editable inputs, active keybind recording, and 1-char strings |
| `ChatLogPanelHandler` | `ChatLogPanel_0..3` | `IAddonLifecycle` + `IChatGui.ChatMessage` | `ChatLogLookup` strict non-branching `LogMessage` templates on non-player channels; skips `MacroCode.Link` lines | Display-side panel swap keeping `RaptureLogModule` / `IChatGui` bytes English | Yields and restores original English when `CombatAndLinkedChatLog` serves `NativePage` |
| `ChatLogRestorer` | Story tab & yell log lines | `IChatGui.ChatMessage` | Exact match against 64-entry MRU `(Chinese, English)` history | Rewrites `IMutableChatMessage.Message` and `Sender` to English | Unmatched story messages stay as-is and log at debug level |

#### What other readers see

- **Overlay mode** (`Talk`, `Subtitle`, `Items`): Game EXD sheets and addon text nodes are untouched; other plugins see the client's original text.
- **Compatible native (`InGameText`)**: All Excel sheets stay original for every Lumina and game-table reader.
  - `SelectionDialogHandler` (`SelectYesno`, `SelectString`, `SelectIconString`, `SelectOk`, `CutSceneSelectString`, `DifficultySelectYesNo`), `QuestHandler` (`JournalAccept`, `JournalResult`), `DutyHandler` (`LookingForGroup`, `LookingForGroupDetail`), `PlaceNameHandler` (`TelepotTown`, `Teleport`), and `ShopHandler` (`Shop`, `InclusionShop`, `ShopExchangeCurrency`, `ShopExchangeItem`, `CollectablesShop`, `GrandCompanyExchange`, `FreeCompanyCreditShop`, `DisposalShop`, `LotteryExchangeShop`, `FittingShop`, `MiragePrismPrismBoxCrystallize`, `NeedGreed`) swap `AtkTextNode` text only for rendering on `PreDraw` and restore the original English on `PostDraw`, so other plugins reading addon nodes between frames (such as TextAdvance, Questionable, SimpleTweaks `EchoPartyFinder`, Lifestream, GatherBuddyReborn, ItemVendorLocation, PandorasBox, AutoRetainer, LazyLoot, and PennyPincher) continue to read English.
  - `ActionStatusHandler`, `PlaceNameHandler` (`AreaMap`, `_NaviMap`, `_LocationTitle*`, `_DTR`, map-marker `Tooltip`), `QuestHandler` (`_ToDoList`, `Journal`, Quest-hosted `JournalDetail`, `ScenarioTree`, `RecommendList`), `DutyHandler` (`ContentsFinder`, `RaidFinder`, Duty/Raid-hosted `JournalDetail`, `ContentsFinderConfirm`, `ContentsFinderStatus`, `ContentsInfo`, `ContentsNote`), `CollectibleHandler`, `CodexHandler`, `MenuChromeHandler`, `ChatLogPanelHandler` (`ChatLogPanel_0..3`), `TalkHandler`, `ItemNameHandler`, `NamePlateNameWriter`, and `TargetHudHandler` update display widgets or nameplate parts while keeping Excel sheets original (`ChatLogRestorer` restores English in the Story chat log when enabled).
  - `ChatBubbleHandler` and `BattleTalkHandler` replace the display string passed into the bubble/battle-talk calls while leaving `NpcYell`, `Balloon`, `InstanceContentTextData`, and `ContentTalk` sheets original (`ChatLogRestorer` restores yell lines in the chat log).
- **Full native (`NativePage`)**: Serves patched `.exd` pages through `GameFileRedirectHook`, so other plugins reading those game sheets see Chinese (readers opening raw SqPack files directly via their own Lumina instance still read original data; see [sheet-compatibility.md](sheet-compatibility.md)). Active `NativePage` membership is locked at startup (`NativeUiRuntime.SessionLocked`): switching between `NativePage` and non-`NativePage` modes takes effect only after restarting the game, while **Apply game pages** prepares the updated page cache on disk for the next launch without swapping live routes mid-session.
- **Quick-toggle button (Components tab)**: Turning on **Show quick-toggle button on game windows** in the Components tab attaches a small corner pill to supported compatible-native (`InGameText`) windows and reveals a per-component **Quick toggle** checkbox column (default on per component) so users can choose which components show the button. Clicking it pauses or resumes that window's eligible surfaces in `QuickToggleRuntime.State` for the current session only. Saved settings do not change, and all pauses clear on plugin disable, quick-toggle disable, or unload. Surfaces that are actively running in `NativePage` mode (including surfaces switched from `NativePage` to `InGameText` or `Off` before restarting) keep the quick-toggle button hidden until restart. While a surface is paused, `NativeUiPolicy.ModeFor` returns `Off`, while `NativeUiPolicy.ModeForIgnoringQuickToggle` keeps `NativeSurfaceLookup` and `ChatLogPanelHandler` observation warm so switching back to Chinese is immediate.

---

## Data preparation, loading, and caching

### 1. Single source: ixion raw EXDs (`RawExdTranslationLoader`, `SeStringTextConverter`)

`RawExdTranslationLoader` reads localized text directly from installed ixion `0a0000` SqPack files (`NativeRawPageSource`) without an offline CSV or JSON step:

- **Configured sheets (`SheetSpecs`)**: Reads the 57 sheets matching `SheetCatalog` by binary `ExhSchema` string column slot (`Warp` slot 1 `Question`, `Item` slot 3 `Name`, `Addon` macro templates via `SeStringTextConverter.ToAddonMacroTemplate`, etc.).
- **Scripts (`LoadScriptSheets`)**: Scans all sheets matching `NativeSheetCatalog.IsScriptSheet` (`content`, `custom`, `cut_scene`, `dungeon`, `guild_order`, `leve`, `opening`, `quest`, `raid`, `shop`, `story`, `system`, `transport`, `warp`) and pairs each localized row with the live client's `GameData.GetFile` script EXD by `TEXT_...` key (storing the live client `RowId`, with guarded row-id fallback only when the live row's key does not belong to another localized row). In `quest/`, it skips `_SEQ_`, `_TODO_`, `_DUMMYTODO_`, `_SAYTODO_`, and `_QIB_TODO` rows while keeping `_SYSTEM_` lines and non-TODO `_QIB_` battle-talk rows. Multi-branch client `SeString` payloads emit all variants (including `IfPcGender` and `Ruby`) and wildcard templates (`ScriptTextTemplate`).

### 2. Runtime updates (`NativeRawDataStore`)

At startup (when `CheckForDataUpdates` is enabled or required files are missing), `NativeRawDataStore`:

1. Checks `manifest.json` on Sinophone's `data` release (falling back to the `thewakingsands/ixion` GitHub Releases API if unavailable) for `cnVersion`/`cnUrl` (`sdo-*.zip`) and `tcVersion`/`tcUrl` (`userjoy-*.zip`).
2. Compares remote version strings against the installed `version.txt`.
3. Downloads needed archives to a temporary zip and `.tmp` directory, validates `ffxivgame.ver`, atomically swaps them into `<config>/native/raw/{cn,tc}/`, and sets `_reloadRequested`.
4. `Plugin.OnTick` consumes `_reloadRequested` on the game thread and triggers a background reload of `TranslationStore`, `NativeSurfaceLookup`, and `NativePageService` while existing translations keep serving.

### 3. Startup load & index caching (`Plugin`, `TranslationStore`, `TranslationStoreCache`)

Because Dalamud forbids reading Lumina sheets off the game thread and synchronous CJK font rasterization stalls rendering, startup work is split across worker tasks and frame-budgeted game-thread slices.

```mermaid
sequenceDiagram
    participant P as Plugin (Game Thread)
    participant W as Worker Task
    participant SE as SheetExtraction
    participant FM as FontManager (Async Atlas)

    P->>FM: Rebuild() starts BuildFontsAsync()
    P->>P: BuildStoreCacheKey() and SheetCatalog.Create(DataManager)
    P->>W: Task.Run(TryLoadCache or Parse)

    alt Cache hit (Sinophone.index.bin key matches)
        W-->>P: Returns cached TranslationStore
    else Cache miss or stale key
        W-->>P: Returns ParsedArtifacts
        loop Each frame in Plugin.OnTick (4 ms budget)
            P->>SE: Extract(SheetReadBudget = 4 ms)
        end
        P->>W: Task.Run(TranslationStore.Build + SaveCache)
        W-->>P: Returns built TranslationStore
    end

    P->>FM: Check FontManager.IsReady
    Note over P,FM: Store waits in _storeAwaitingFont until atlas is ready
    P->>P: SwapStore() -> refresh Overlay, NamePlates, ItemNameHandler
```

- **Cache key (`StoreCacheKey.Build`)**: Combines `Variant`, `UseFallbackVariant`, `Conversion`, `TranslationStore.IndexFormatVersion`, `GetGameDataVersion()`, the client language (`DataManager.Language`), and `SourceIdentity` (the installed raw archive's version, size, and last-write ticks) for both CN and TC. The language is part of the key because the index is keyed on the live client's text.
- **Variant fallback**: If `UseFallbackVariant` is enabled, `TranslationStore.Build` indexes the primary artifact first and the other variant second (`TryAdd` ensures the primary variant always wins). There is no embedded artifact fallback: if the raw source is missing or fails to parse, the load returns null and the plugin reports missing data.
- **Client language**: `SheetCatalog` reads `dataManager.GetExcelSheet<T>()` with no language argument, so every descriptor reads the language the client is running. The store pairs that text with the artifact's Chinese by row id. A launcher language change makes the cache key stale and rebuilds the index.
- **Compatible-native surface lookup (`NativeSurfaceLookup`)**: Enabled `InGameText` surfaces compute a `SurfaceLookupSections` bitmask (preserving cross-surface fallbacks such as `Quests`/`Codex` -> `Maps`/`MenuAddon`, `Duties` -> `Maps`, `Map` -> `Statuses`, and `Actions` -> `Collectibles`). Builds run in three stages so `Dalamud.Data.RsvResolver.Lookup` is never read off the game thread: (1) `SurfaceLookupExtraction.PreWarmSheets` opens only the enabled `ExcelSheet<T>` handles on a worker task (zero row reads), (2) `SurfaceLookupExtraction.Extract` slices live row reads on `Plugin.OnTick` using whatever remains of the single shared 4 ms `SheetReadBudget` (pausing while `_loadExtraction` is incomplete, and resuming once extraction finishes even while `TranslationStore.Build` runs off-thread), and (3) `NativeSurfaceLookup.BuildFromSnapshot` runs purely off-thread against the managed snapshot and raw SqPack archives, loading raw sheets per section and releasing each section buffer as soon as its domain builder completes.
- **Eager vs. late display resolution**: Indexing runs in two passes: all name sheets (`IsNameSheet`, primary then fallback) are indexed first so `<Sheet(...)/>` embeds (including `Town` and `WeatherPlaceName` aliases to `PlaceName`) resolve during `PrepareDisplay` in pass 2. Lines without conditionals or `ObjectParameter` macros are resolved once (`ResolveSheetMacros`, `CleanForDisplay`, `ChineseConverter.Convert`) and stored ready to display. Lines containing `<If(`, `<Switch(`, or `ObjectParameter(` remain raw and are resolved per lookup (including script template hits) because their output depends on the active player's gender, Grand Company rank, or character name.

---

## Lookup indices, normalization, and fallbacks (`TranslationStore`)

### Key normalization (`MacroNormalizer.NormalizeKey`)

Before any text lookup or indexing, English strings pass through `NormalizeKey`:

1. **Strip invisible/control characters**: Removes soft hyphens, zero-width spaces/joiners, BOM, replacement chars (`\uFFFD`), and raw SeString control bytes (`U+0002`, etc.); turns non-breaking spaces into spaces.
2. **Replace line breaks**: `<br>` and `<br/>` become `" "` so adjacent words do not glue together.
3. **Strip tags and emphasis**: Removes remaining `<...>` SeString macro tags and `*` / `**` markdown emphasis markers from script dumps. A tag whose contents are all lowercase, such as `<squeal>`, is kept: the dumps write a sound that way and the game draws it as text. Real macros carry a capital, a digit or a slash, so they still go.
4. **Collapse whitespace**: Collapses any run of whitespace (tabs, newlines, multiple spaces) into a single space and trims both ends.

### Dialogue search order (`TranslationStore.TryGetDialogue`)

```mermaid
flowchart TD
    Start["TryGetDialogue(englishText, context, speakerName)"] --> IdCheck{"context has ScriptKeys or Row?"}

    IdCheck -- Yes --> ScriptKey["1a. _scriptKeyLookup[scriptKey]"]
    ScriptKey -- Hit --> Ret["ResolveDisplay() & return true"]
    ScriptKey -- Miss --> RowLookup["1b. _rowLookup[(Sheet, RowId, Field)]"]
    RowLookup -- "Explicit slot or matching English slot or single slot" --> Ret
    RowLookup -- "Miss or compared slots mismatch (fail open)" --> Norm["NormalizeKey(englishText)"]
    IdCheck -- No --> Norm

    Norm -- Empty --> Fail["Return false"]
    Norm --> AmbigCheck{"2. In ScriptIndex candidates?"}
    AmbigCheck -- Yes --> NarrowSpeaker["Narrow by speaker tokens (SpeakerWords)"]
    NarrowSpeaker -- "1 left" --> Ret
    NarrowSpeaker -- ">1 left" --> NarrowCutscene["Narrow by context.CutsceneId (VOICEMAN)"]
    NarrowCutscene -- "1 match" --> Ret
    NarrowCutscene -- "No unique match" --> NarrowSound["Sound-only key (IsOnlySoundMarkers)"]
    NarrowSound -- "Yes" --> Ret
    NarrowSound -- "No" --> NarrowService["Narrow by the chocobo service in the speaker title"]
    NarrowService -- "1 match" --> Ret
    NarrowService -- "Still ambiguous" --> NarrowTaxi["Narrow by ChocoboTaxiStandUnlocked (_UNLOCK)"]
    NarrowTaxi -- "1 match" --> Ret
    NarrowTaxi -- "Still ambiguous" --> Fail

    AmbigCheck -- No --> ExactText["3. DialogueTextIndex exact text"]
    ExactText -- Hit --> Ret
    ExactText -- Miss --> PlayerSub["4. TryLookupPlayerNamePlaceholder (full name -> first name, 'Player Player' -> 'Player')"]
    PlayerSub -- "Hit in the text or branch-collapsed index" --> Ret
    PlayerSub -- Miss --> ScriptTpl["5. TryLookupScriptTemplate (ScriptIndex blank-gap match)"]
    ScriptTpl -- Hit --> Ret
    ScriptTpl -- Miss --> Branch["6. TryLookupBranchNeutral (collapse pronouns, nouns of address, time-of-day)"]
    Branch -- "Hit (not in _ambiguousBranchKeys)" --> Ret
    Branch -- Miss --> Fail
```

#### Details of each fallback layer

1. **ID-first lookup (`TryGetDialogueById`)**:
   - **Script keys**: Exact case-insensitive match in `_scriptKeyLookup` using `TEXT_...` keys read from `LuaEventHandler.LuaTexts`. When the live map also gives a row id and the artifact has the same id for that key, the pair proves the line and no text comparison runs, so a Japanese line resolves. Without a live row id, the key is used only when the dump paired it with the same English line; the live Lua map can reuse a key for another menu line. A long shared prefix or suffix is accepted (at least 6 characters when both strings contain CJK text, and 12 characters otherwise), because the dump can resolve a race or other player word to one value while the live line uses another. The comparison also accepts the dump's line when the live Lua value's template could have drawn it: `TalkEventReader` passes each key's template in `DialogueContext.ScriptTemplates`, and the game's own `If` spans cover any branch, so a gender or other conditional word the branch lists do not know still matches. The template must keep enough alphanumeric text (`ScriptTextTemplate.CanIdentify`, requiring at least 4 letters/digits generally and at least 8 when both ends are unanchored wildcards): a value that is one whole-line conditional or a weak connective such as `"\uE000 and \uE000."` would otherwise match unrelated multi-clause text, so it neither becomes a live key candidate nor enters `ScriptIndex._templates`.
   - **Script sheet rows**: A cutscene subtitle is matched against the live `VoiceMan` sheet, whose path is `PlayCutSceneTask.CutscenePath`. The sheet name and row id are language-independent, so `_scriptRowTextLookup` returns the Chinese line for the same row on any client. A text two rows share is not used.
   - **Sheet rows**: Looks up `(Sheet, RowId, Field)` in `_rowLookup`. If `Slot >= 0`, returns that slot. Otherwise `TrySelectRowSlot` extracts the row's live variants via `SheetCatalog` and picks the slot whose normalized text matches the live text. If the row's English was readable and no slot matched, it **fails open** to text lookup instead of guessing. Only when the live row could not be compared and exactly one translated slot exists does it return that single slot.
2. **Ambiguous script disambiguation (`TryLookupAmbiguousScript`)**:
   - Script lines that share identical English text with different Chinese translations (e.g. `"You bastard!"`) are removed from `DialogueTextIndex` and stored as `ScriptIndex` candidates.
   - A sheet row can also share an English line with script lines, such as `NpcYell` and a cutscene line. The sheet text stays in `DialogueTextIndex` as the fallback, and the script candidates are added to `ScriptIndex`, so the speaker, scene, or script hint picks the script line when it can.
   - Narrowing runs in six steps:
     1. **Speaker tokens**: Matches normalized speaker words (and full punctuation-free name, e.g. `G'raha Tia` -> `GRAHATIA`) against key tokens (`KeySpeakerTokens`).
     2. **Cutscene ID**: Matches `context.CutsceneId` against `TEXT_VOICEMAN_<id>_...`.
     3. **Event script hints**: Matches `context.ScriptKeyHints` against the script family of each dump key. The family is the key without its line suffix, such as `REGUNI5BASEOMICRON_00760`, so a Lua handler key, a tracked quest id, and a sibling option's `TEXT_...` key all work.
     4. **Sound-only key**: When the key holds nothing but sound markers (`IsOnlySoundMarkers`), answers the first candidate. Every candidate says the same thing, and a balloon that squeals carries no speaker name or id to narrow with.
     5. **Chocobo service title**: The four `ChocoboTaxiStand` scripts share generic help lines: chocobo (`00000`), falcon (`00100`), amaro (`00200`), and alpaca (`00300`). When every candidate is a stand key, the speaker title (English, Japanese, German, or French, such as `Chocobokeep`, `Falcon Porter`, `Amarokeep`, `alpaca handler`) picks the service number, so a chocobo stand does not show the falcon's wording.
     6. **Chocobo taxi stand unlock state**: Matches `_UNLOCK` in keys against `context.ChocoboTaxiStandUnlocked` so newly-unlocked vs already-unlocked greetings resolve cleanly.
   - If more than one candidate remains, lookup returns `false` rather than showing another scene's translation. One exception: when every remaining candidate is in the one cutscene that is playing, the store uses the first (default) branch. The game can hold two versions of one line for different player progress, and the addon exposes no flag for that choice.
3. **Player name placeholder fallback (`TryLookupPlayerNamePlaceholder`)**:
   - Script dumps store `"Player Player"` or `"Player"`, whereas the live game inserts the character's name.
   - A sheet or script row's `PcName`, `<string(gstr1)>`, or `<split(<string(gstr1)>, ...)>` macro is indexed as the single `"Player"` placeholder (`SeStringVariants.Extract`), so a line without a row id (for example `InstanceContentTextData` battle talk or `custom/` Talk fallback lines) still matches. Non-player `<string(lstr1)>` strings are not turned into `"Player"`.
   - Replaces the live `CharacterName` (and, if multi-word, the first name and last name alone) back with `"Player Player"` and then `"Player"`, checking both the exact and branch-collapsed maps in `DialogueTextIndex`.
4. **Script dynamic templates (`TryLookupScriptTemplate`)**:
   - Matches the `ScriptIndex` templates built from dynamic SeString macros (`ScriptTextTemplate.Build`, covering `If`, `Switch`, `SwitchPlatform`, `PcName`, `IfPcName`, `IfPcGender`, `IfSelf`, `Sheet`, `SheetSub`, `Split`, `String`, case wrappers like `Head`/`Lower`/`Caps`, numeric macros like `Num`/`Kilo`/`Digit`/`Sec`, and `*Noun` macros) or script lines containing runs of 2+ spaces (`ScriptTextTemplate.BuildBlankGapTemplate`). Templates are deduplicated (primary variant wins), pre-split into literal segments, and bucketed by leading literal character (plus a wildcard-leading bucket) so `TryGetTemplate` scans only matching buckets without allocations (`ScriptTextTemplate.MatchesParts`).
5. **Branch-neutral fallback (`TryLookupBranchNeutral`)**:
   - English script dumps resolve conditionals to a single branch. If a player triggers the opposite branch, exact match misses.
   - `CollapseBranchWords` replaces `GenderedPronouns` (`he/him/his/himself/she/her/hers/herself`), `GenderedNouns` (`lad/lass/sir/madam/master/mistress/milord/milady/prince/princess/man/woman/men/women`), and `TimeOfDayWords` (`morning/mornin/afternoon/evening/evenin/noon/day/night`) with `\u001F` and searches the branch-collapsed map in `DialogueTextIndex`. Any collapsed key shared by multiple lines with different Chinese is blacklisted there. A `ChocoboTaxiStand` line also keeps one display per service number, because the four scripts share some help lines word for word; the speaker title (English, Japanese, German, or French, such as `Chocobokeep`, `Falcon Porter`, `Amarokeep`, `alpaca handler`) then picks the service even though the generic collapsed key is blacklisted.

### Name lookup (`TranslationStore.TryGetName`)

- Uses `StringComparer.OrdinalIgnoreCase` on `_nameLookup` because sheets such as `ENpcResident` store lowercase names (`skywatcher`) while the game displays capitalized names (`Skywatcher`).
- Includes `ENpcResident`, `BNpcName`, `EObjName`, `SnipeTalkName`, `Item`, `EventItem`, `MKDLore.Name`, and script speaker aliases parsed from `(-Alias-)` prefixes.
- A few CN/TC rows were never localised and hold Japanese. When several rows share one English name, a row without kana replaces a kana row, so the localised duplicate wins even when the kana row has the lower id. The middle dot and long-vowel mark are not treated as kana, because Chinese names use them too.
- **Fallback**: If the full key misses, trims trailing punctuation (`?`, `!`, `.`, `？`, `！`, `。`, `…`) and retries `_nameLookup`.
- **Reverse speaker lookup**: `NameIndex` prebuilds the reverse Chinese-to-English speaker map (`PrepareEnglishSpeakerLookup`) during background build and cache load so the first native-page speaker lookup does not stall the game thread.

### Display cleanup (`ResolveDisplay` -> `MacroNormalizer.CleanForDisplay` -> `ChineseConverter`)

When returning a translation for display:
1. `ResolveSheetMacros` replaces `<Sheet(Sheet,RowId,Col)/>` tags using the row table in `NameIndex`.
2. `ConditionalText.Resolve` evaluates `<If(...)>` and `<Switch(...)>` tags:
   - `PlayerParameter(4)` -> `PlayerState.Sex == Sex.Female`
   - `PlayerParameter(52/53/54)` -> Grand Company row ID (1/2/3) and rank (`GreaterThan(...,0)` / `LessThan(...,127)`)
   - Unknown conditions default to true / first `<Case>`.
3. `MacroNormalizer.CleanForDisplay` substitutes `ObjectParameter(1)` with `PlayerState.CharacterName` (and `ObjectParameter(1,1)` / `ObjectParameter(1,2)` emitted from space-delimited `<split(<string(gstr1)>, ,1/2)>` with the given or family name), drops `<UIForeground>`, `<UIGlow>`, and `<UnknownXX>` tag+payload pairs (saving `UIForeground`/`UIGlow` keys separately in `_styleLookup` for native nodes), strips remaining `<...>` tags, and normalizes line endings.
4. `ChineseConverter.Convert` applies OpenCC longest-match conversion (`s2t` or `t2s`) only when `IsMostlySourceScript` confirms the text is not already in the target script. Addon prompt templates are converted too, after their runtime values are filled; labels and dialogue are converted by the store's display resolver.

---

## Per-component workflows

Every handler callback below runs inside the game's frame, so a throw there can reach the game.
Each handler catches it and leaves the English text. The item name, selection dialog, and nameplate
callbacks share `HookGuard.Run`, which logs a warning with the surface name; the others wrap their
callbacks directly. A hook that fails costs one untranslated line, never a throw into the game.

### 1. Talk & TalkSubtitle (`TalkHandler` + `TalkEventReader`)

`TalkHandler` handles both `Talk` (standard dialogue box) and `TalkSubtitle` (cutscene subtitles).

#### Hooking & lifecycle
- Subscribes to `IAddonLifecycle` events for `Talk` and `TalkSubtitle`: `PreSetup`, `PostSetup`, `PostRefresh`, `PostClose`, `PostHide`, `PreFinalize`, `PostUpdate`, `PreDraw`.
- `PreSetup` installs the vtable hooks before the first `OnSetup` runs, so the first subtitle or Talk line is laid out natively without falling back to the overlay.
- `PostUpdate` and `PreDraw` reapply the `Talk` native text nodes; on `TalkSubtitle` they only carry the once-per-line layout log.
- Installs Detour hooks (`IGameInteropProvider.HookFromAddress`) on each addon's own `VirtualTable->OnSetup` and `OnRefresh` (`EnsureValueHook`). The two addons are separate vtable entries, so each needs its own hook pair. The hook puts the Chinese into `AtkValue[0]` (and, for `Talk`, `AtkValue[1]`) before the game lays the window out, then puts the caller's values back. On `PreFinalize`, the handler disposes the finalized addon's hooks and clears `NativeTextWriter` template defaults so a recreated addon re-hooks its new vtable instead of keeping stale pointers, and `RepairNarrowTalkTextNode` widens any corrupted `< 120px` dialogue text node back to its container width before wrapping or fitting.
- A `Talk` line can appear while `PlayCutSceneTask` is unreadable. The handler remembers the scene of a line that names exactly one (`TryGetCutsceneId`) and passes it to later lines that several scenes share. The remembered scene is cleared on `PostSetup`, `PostClose`, and `PreFinalize`.
- When the `AtkValue` text misses, the handler retries with the addon's text nodes. The retry reuses the context read for the first text and only looks up the cutscene subtitle row for the new text, so one refresh walks the event handler map once.
- A cutscene can reuse one English line and one speaker for two player-progress branches, such as `The significance of these details...` in scene 6006. The addon exposes no branch id, and both lines belong to that scene, so the store uses the first (default) branch instead of leaving the line English.

```mermaid
sequenceDiagram
    participant Game as Game / AddonTalk
    participant Hook as TalkHandler (OnSetup / OnRefresh Hook)
    participant Reader as TalkEventReader
    participant Store as TranslationStore
    participant Wrap as CjkLineWrapper
    participant Log as ChatLogRestorer
    participant Event as TalkHandler (OnAddonEvent)

    Game->>Hook: Call OnSetup / OnRefresh (AtkValue* values)
    alt Talk/Subtitle mode InGameText & Store ready
        Hook->>Reader: ReadContext(englishText, Target.Address)
        Reader-->>Hook: DialogueContext (Row, ScriptKeys, CutsceneId, TaxiUnlocked)
        Hook->>Store: TryGetDialogue + TryGetName
        alt Translation found
            Hook->>Wrap: WrapForTalkBox(addon, chineseText) (Talk only)
            Hook->>Hook: Swap AtkValue[0] (and [1] on Talk) to unmanaged UTF-8 buffer
            Hook->>Log: Remember(wrapped, english) and Remember(unwrapped, english) and Remember(chineseName, englishName) (Talk only)
            Hook->>Game: Call Original(addon, count, values) with Chinese
            Note over Game: Game measures & sizes the dialogue box or subtitle band for Chinese
            Hook->>Game: RestoreValues() puts caller's original AtkValues back
        else Miss
            Hook->>Game: Call Original() with English
        end
    end

    Game->>Event: PostSetup / PostRefresh
    alt IsLaidOutByHook(text, laid-out Chinese)
        Event->>Event: ForgetNativeText & Overlay.Hide (already laid out)
    else Overlay mode or hook unavailable/missed
        Event->>Reader: ReadContext(englishText, Target.Address)
        Event->>Store: Resolve(englishText, englishName, context, intParams)
        opt Miss on Talk AtkValue[0]
            Event->>Event: GetTextNodeCandidates() reads AtkTextNode220..248 and retries Resolve
        end
        alt Talk mode InGameText (hook fallback)
            Event->>Event: NativeTextWriter.WriteFitted (shrinks FontSize down to 10)
            alt Cannot fit
                Event->>Event: Restore node & show OverlayWindow
            end
        else Subtitle mode InGameText, line laid out by the hook
            Event->>Event: Overlay.Hide (the band already draws the Chinese)
        else Overlay mode, or a TalkSubtitle the hook did not lay out
            Event->>Event: OverlayWindow.SetContent()
        end
    end

    Note over Game,Event: Each PostUpdate / PreDraw on Talk calls NativeTextWriter.Reapply() (byte-span compare)
    Game->>Event: PostClose / PostHide / PreFinalize
    Event->>Event: OverlayWindow.Hide()
```

#### Event context collection (`TalkEventReader`)
1. Finds active `EventHandler` pointers from `EventFramework.Instance()->EventHandlerModule.EventHandlerMap`:
   - First checks handlers whose `EventGameObject` or `SceneGameObject` matches the current target address.
   - Falls back to `EventState1.EventId` / `EventState2.EventId`.
   - Falls back to matching `handler->Scene == framework->Scene`.
2. Maps `ContentId` to sheet rows via `TalkEventSurfaces` (`DefaultTalk` using packed `EventId.Id`; `GuildLeveAssignment`, `CraftLeveClient`, `GimmickAccessor`/`GimmickRect`, `GimmickBill`, and `GoldSaucerTalk` using `EntryId`). A row is only kept if exactly one handler maps to a row.
3. For `Quest`, `CustomTalk`, and `GuildLeveAssignment` handlers, reads `LuaEventHandler->LuaTexts` and keeps keys whose `ScriptTextTemplate` matches the normalized live English line.
4. When `EventYieldReader` captured a fresh yield from `PacketDispatcher.HandleEventYieldPacket` for an active handler's event id (and matching scene when both are non-negative), checks `LuaTexts[yieldId]` first via `YieldIdentity.TryResolveFromHistory`. If its template can identify and matches the live line, prepends that key and row id at index 0 of `ScriptKeys` / `ScriptRowIds` (`script.yield` trace step `hit`). Any missing, stale, reused, or pure-wildcard yield records `fallback` and leaves value matching intact. History clears on `Talk` close (`PostClose`/`PreFinalize`), never before `Setup`.
5. Reads the scene number from `PlayCutSceneTask.CutscenePath` in `EventSceneModule.TaskManager.Tasks`. A path with no number leaves the scene at 0, because the cutscene row id is not a `VOICEMAN` scene number. Also reads `UIState.IsChocoboTaxiStandUnlocked(standId)` for a stand handler, but only when the line has a stand greeting variant. An ordinary line never reads that game state.
6. Adds the tracked quest script ids from `UIState.QuestTodoList.Todo.TrackedQuests` as `ScriptKeyHints`. The active handler filter can miss the quest that produced a menu prompt, but the tracked quest still names the family.
7. When no active Lua handler has the line, scans every handler in `EventHandlerMap` for a `LuaTexts` value that matches and adds those keys as hints. This keeps quest variants separate even when the handler is not in the active set.
8. For `TalkSubtitle` when no event row or `VoiceMan` sheet row matched, checks `InstanceContentTextClipTracker` (when `IsSubtitle` is true) and then `EventFramework.GetContentDirector()->InstanceContentTexts` for a unique normalized match. Both verify against `TranslationStore.VerifyRowText` and fail open to text lookup.

#### Text handling & fallbacks
- **Extraction**: Reads `AtkValue[0]` (dialogue) and `AtkValue[1]` (speaker) via `MemoryHelper.ReadSeStringAsString`, plus integer parameters from `AtkValue[2..]` (`Int`/`UInt`) to fill `IntegerParameter(n)` in stored text.
- **Speaker alias**: A script dump can prefix the English line with `(-Voice from the Past-)`. `NormalizeKey` removes that prefix for every lookup, because battle talk can pass the live line with the alias still attached while the indexed key has it stripped. The alias also wins over the name field: battle talk can pass the player's name there, and the dump alias is the speaker who actually said the line.
- **Alias per line**: A generic alias such as `(-All-)` is used by several groups with different Chinese labels. `_lineSpeakerAliases` stores the English and Chinese alias with the exact English line, so `(-All-)Aye!` gets `拂曉的同伴們`, not the first `All` the name index saw.
- **Oblique / multi-node fallback**: When `AtkValue[0]` misses in `OnAddonEvent` (e.g. a line with oblique formatting split across nodes where `AtkValue[0]` only holds the first segment), `GetTextNodeCandidates` reads `AtkTextNode220`, `228`, `238`, `240`, and `248` via `ReadOnlySeStringSpan.ExtractText()` and retries `Resolve` (excluding the speaker name node first, then including all segments).
- **Pre-layout CJK wrapping (`CjkLineWrapper`)**: In the `AtkValue` hook for `Talk` only, wraps Chinese to `nodeWidth - nodeFontSize` using `AtkTextNode.GetTextDrawSize`, keeping closing punctuation (`。，、．；：？！）］｝」』】〉》”’…`) off line starts, opening punctuation (`（［｛「『【〈《“‘`) off line ends, and rebalancing last lines shorter than 1/4 width. A `TalkSubtitle` line is not wrapped: its band is one line, and `SubtitleMaxWidth`/`SubtitleScale` decide the fit.
- **Speaker formatting**: `TalkHandler.ResolveSpeakerName` and `FormatSpeakerName` follow `ShowSpeakerName` and `TalkSettings.ShowEnglish` (`{chinese} ({english})` when on, `{chinese}` when off), leave masked names (`???`) unrevealed, and omit brackets when Chinese equals English. When `Talk` is in `NativePage` mode, `TalkHandler`'s `AtkValue` hook updates `AtkValue[1]` and handles English, bilingual (`TrySplitBilingualName`), or Chinese-only (`TranslationStore.TryGetEnglishSpeakerName`) speaker strings.
- **Native-page lookup fallback (`NeedsNativePageFallback`)**: When `Talk` or `Subtitles` is in `NativePage` mode (and `PageAllSheets` is off), `TalkHandler`'s `AtkValue` hook checks `NeedsNativePageFallback` (`NativePageFallbackText.NeedsFallback`). It returns true for kana, non-Han letters, and mixed Han + non-CJK prose. That catches untranslated English lines even when a paged `<Sheet(...)/>` substitution inserts Han text. It still ignores bilingual `中文 (English)` annotations, uppercase acronyms (`HQ`, `MGP`, `FFXIV`), camelCase or short tech tokens (`PvP`, `iLv`, `Lv`, `Gil`), and capitalized proper names inside Chinese sentences. When a line needs fallback—such as a choice-bearing `GoldSaucerTalk` prompt when `Selection` is off, or a `TalkSubtitle` drawn from `InstanceContentTextData`, `dungeon/`, or `quest/` narration when co-owners are off—the hook falls back to `TranslationStore` (`Resolve`) without registering the line in `ChatLogRestorer`. On `Talk`, a lookup miss or an already-Chinese body still runs `LayOutNativePageSpeakerName` to update `AtkValue[1]`. On `TalkSubtitle`, the hook skips `CjkLineWrapper` and never touches speaker names.
- **Overlay fallback**: `OverlayWindow` displays Chinese only, or falls back to original English when `HideWhenNoTranslation` is false.

---

### 2. Chat log restoration (`ChatLogRestorer`)

When native `Talk` or `ChatBubbleHandler` feeds Chinese to the game, the game may copy that text into the Story chat tab or chat log from the addon's internal copy even after `AtkValue`s are restored. A `TalkSubtitle` line remembers its pair too, because whether the game logs a subtitle is not confirmed yet; a pair the log never shows costs only a history slot.

- **Hook**: Subscribes to `IChatGui.ChatMessage`.
- **History**: `ChatLogHistory` stores up to 64 recent `(Chinese, English)` pairs (both wrapped and unwrapped dialogue lines, plus speaker names) as an MRU linked list.
- **Handling**: In `OnChatMessage`, checks `IMutableChatMessage.Message.TextValue` and `Sender.TextValue` independently against `ChatLogHistory` and replaces matched text with English `SeString`s.
- **Plugin-safe restoration**: Compatible native mode always restores the original English text (`TalkHandler`, `ChatBubbleHandler`, and `BattleTalkHandler` feed `ChatLogRestorer`; `SelectionDialogHandler` and `ItemNameHandler` restore after draw). Unmatched `NPCDialogue`, `NPCDialogueAnnouncements`, and `SystemMessage` events log a debug line to aid diagnosis.

---

### 3. Selection dialogs (`SelectionDialogHandler`)

Covers `SelectYesno`, `DifficultySelectYesNo`, `SelectString`, `SelectIconString`, `SelectOk`, and `CutSceneSelectString` (native in-place only; no overlay). The handler owns the addon hooks and node writes; `SelectionPromptText` owns lookup, template resolution, date/clock parsing, and line fitting; `SelectionLayoutPolicy` owns role-based bounds fitting and FNV-1a byte fingerprinting.

#### Hooking & node discovery
- Registers `PostSetup`, `PostRefresh`, `PostHide`, `PostClose`, `PreFinalize`, `PreDraw`, and `PostDraw` on all six addon names (`DifficultySelectYesNo` follows `SelectionYesNo`).
- Walks three sources to collect `AtkTextNode*` pointers along with their `SelectionNodeRole`:
  1. `addon->RootNode` tree (recursing into child/sibling nodes and component `UldManager.NodeList` up to depth 64, classifying `ComponentType.Button`, `CheckBox`, `RadioButton`, `HoldButton`, and `ListItemRenderer` components via `SelectionLayoutPolicy.RoleForComponentType`).
  2. `addon->UldManager.NodeList`.
  3. Typed addon fields (`SelectYesno`: `PromptText`, `AtkTextNode298`, `YesButton`, `NoButton`, `AtkComponentButton238/260/268/270`, `ConfirmCheckBox`, `AtkComponentHoldButton278/280/288`; `DifficultySelectYesNo`: `PromptText`, `ProceedButton`, `LeaveButton`; `SelectOk`: `PromptText`, `OkButton`; `SelectString`/`SelectIconString`: `PopupMenu.PopupMenu.List` item renderers; `CutSceneSelectString`: `TextLabel` and `OptionList`).
- For `SelectString` and `SelectIconString`, reads `EventHandlerSelector.Instance()` when `AddonId == addon->Id` and pairs each option's `EventHandler` against `PopupMenu.EntryNames` via `SelectionLayoutPolicy.BuildSelectorRowMap` + `TranslationStore.VerifyRowText` (covering both `CustomTalk.MainOption` and `CustomTalk.SubOption`, handling shifted/filtered menus, and leaving unmatched entries such as `Cancel` unmapped) to attach a verified per-option `DialogueRowId` (`CustomTalk`, `Warp`, `TopicSelect`, `SpecialShop`, `GilShop`, `CollectablesShop`, `FccShop`, `DisposalShop`, `ChocoboTaxiStand`, `Quest`) and `LuaKey` hint.
- When `context.Row` is still empty and an `AtkTextNode` carries `TextId > 0 && SheetType == 0` (`Addon`), attaches `DialogueRowId("Addon", TextId, "Text")` only when `TranslationStore.VerifyRowText` returns `RowTextMatch.Matched` (including parameterized `AddonParameterTemplate` matching). On parameterized raw `Addon` rows, `SelectionPromptText` extracts captures via `TranslationStore.TryMatchRowTemplate`, and `AddonTemplateEvaluator` / `ResolveAddonText` accept optional `integerParameters` as a fallback only for uncaptured numeric slots.
- `TalkEventReader` reads `LuaTexts` from all seven verified `LuaEventHandler` subclasses (`Quest`, `CustomTalk`, `GuildLeveAssignment`, `Aetheryte`, `Warp`, `CraftLeveClient`, `ExitRange`), and reads the live cutscene sheet row through `DataManager` for `CutSceneSelectString`.
- A sheet row that branches on the player's gender ("Ah, Master Player" against "Ah, Mistress Player") is indexed a second time with the gendered nouns collapsed, so the wording the live sheet did not keep still finds the row. The same collapsed index covers script lines.
- A shared key whose remaining candidates say the same thing once punctuation and space are gone is answered with the first one, because the localisation of one line can differ only in a closing mark (`一定要凱旋。` / `一定要凱旋`). A shared key whose lines differ in words still stays English.
- A cutscene with no number in its path leaves the scene at 0 rather than passing the cutscene row id, because a row id is not a `VOICEMAN` scene number and can only narrow to the wrong line.
- `CutSceneSelectString` options are `VOICEMAN` script lines, and one English option can sit in several scenes. The handler reads the live cutscene scene through `TalkEventReader.ReadContext` and passes it with the lookup, so the scene number picks the right line; with no scene the store refuses the shared key and the option stays English.
- Every lookup step keeps that context, including the punctuation trim, the short-label retry with a period, and the diagnostic that says which step missed. A retry that dropped the scene would miss an option the main lookup would have answered.
- The live cutscene task can be gone when the choices appear. Every option in one dialog comes from the same cutscene, so the handler asks `TranslationStore.TryGetCutsceneId` for each option and uses the scene that one of them names. `TryGetCutsceneId` answers only when every script key holding that English text is a `VOICEMAN` key from the same scene; a line that also sits in a quest, or in two scenes, names none. If two options name different scenes, the handler does not narrow at all.
- A dialog can also use the same English option in many event scripts, such as `What do you do here?`. The handler collects the active Lua handler's `LuaKey` and every script key an option exposes, and passes them as `DialogueContext.ScriptKeyHints`. The store keeps candidates whose key names the same script family. Hints are kept for the open dialog, so a prompt processed after an option still narrows it on the next retry. A hint that matches nothing leaves the line English.
- `ReadContext` walks the event handler map, so its result is cached per dialog text for a refresh and reused by later nodes. The candidate-row list is logged only when it changes, not for every node.
- On `PostSetup` and `PostRefresh`, `Translate` prunes any tracked node pointers that are no longer in the live tree and caches the original English bytes, FNV-1a byte fingerprint, and fitted Chinese bytes per node without modifying `NodeText`, so other plugins reading the addon always see English.
- On `PreDraw`, `SyncBeforeDraw` checks the cached addon address, store instance, and each tracked/missed node's FNV-1a byte fingerprint without allocating strings; it re-runs `Translate` only when something changed (such as list scrolling or late `CutSceneSelectString` population), then `ApplyForDraw` writes the cached Chinese bytes and fitted dimensions (`SelectionLayoutPolicy.ComputeFittedBounds`), restoring already-swapped nodes before any fallback re-translate.
- On `PostDraw`, `RestoreAfterDraw` always puts the original English bytes and node dimensions back immediately after drawing.
- On `PreFinalize` (not `PostHide`/`PostClose`, to avoid dropping state for recycled nodes), clears tracked translations.
- **Native-page fallback (`IsNativePageFallback`)**: When `Selection` is in `NativePage` mode and `PageAllSheets` is off, `SelectionDialogHandler` stays active across all six selection addons (`ShouldHandleAddon`; per-dialog checkboxes still gate `InGameText` mode). `Translate` checks each node through `ShouldTranslateText` (`NativePageFallbackText.NeedsFallback`). It skips nodes that are already Chinese, drops stale translations on scroll, and defers `EventHandlerSelector` and cutscene context reads until an untranslated node appears. This covers `Addon`-backed prompts when `Menus` is off (since `Addon` belongs to `Menus` only), `EventHandlerSelector` shop/map/duty items when co-owners are off, and `quest/` `SYSTEM` YesNo prompts when `Talk` is off. Fallback nodes use the normal `PreDraw`/`PostDraw` swap-and-restore path and re-sync if the mode toggles while a dialog is open. Fallback runs log once per refresh and tag failure traces with `path=native-page-fallback`.

#### Search & parameter resolution (`TryTranslate` & `ResolveAddonText`)

```mermaid
flowchart TD
    In["Node plain text (ExtractPlainText)"] --> Clean["plainText = CleanForDisplay(text)"]
    Clean --> S0["1. Verified runtime ID: VerifyRowText + TryGetNameById / TryGetDialogueById(context)"]
    S0 -- Hit --> Fit["FitPromptLines() & WriteAt()"]
    S0 -- Miss --> S1["2. TryGetAddonLabel(plainText)"]
    S1 -- Hit --> Res["ResolveAddonText()"]
    S1 -- Miss --> S2["3. TryGetDialogue(text, textContext)"]
    S2 -- Hit --> Fit
    S2 -- Miss --> S3["4. AddonIndex.TryResolveText(plainText) (exact parameterized + bucketed templates)"]
    S3 -- Hit --> Fit
    S3 -- Miss --> S4["5. Trim trailing punctuation -> TryGetDialogue / TryResolveAddonText"]
    S4 -- Hit --> Fit
    S4 -- Miss --> S5{"6. text.Length <= 16 and no trailing '.'?"}
    S5 -- Yes --> S5Try["TryGetDialogue(text + '.', textContext)"]
    S5Try -- Hit --> Fit
    S5Try -- Miss --> S6["7. TryGetSelectionEntityName(plainText) (sheet-scoped PlaceName, Duty, Quest, ClassJob, ...)"]
    S5 -- No --> S6
    S6 -- Hit --> Fit
    S6 -- Miss --> KeepEn["Keep original English"]
    Res -- "All parameters resolved" --> Fit
    Res -- "Unresolved macro/parameter left" --> KeepEn
```

- **Parameterized `Addon`, `Error`, and `Lobby` preservation & prefix-bucketed templates**: `TranslationStore` routes raw `Addon`, `Error` (`Unknown0`), and `Lobby` (`Text`) rows with runtime parameters (`IntegerParameter`, `StringParameter`, `TopLevelParameter`, `<Sheet>`, `<Time>`, `<Format>`, `<If>`, `<Switch>`) into `AddonIndex` without pre-stripping macros. `Error` and `Lobby` are indexed after `Addon` so `Addon` keeps priority on shared labels, and `TranslationArtifact.AddonTemplates` prefixes non-`Addon` keys (`Error:<id>`, `Lobby:<id>`) so row IDs never collide. Templates are sorted by `LiteralLength` descending, then wildcard count ascending (with deterministic `Chinese` tie-breaking), and dispatched through first-character prefix buckets merged with wildcard-leading templates via a zero-allocation cursor. Both-end-anchored templates are accepted down to 6 literal characters (e.g. `Discard <wildcard>?`), while unanchored templates still require 10. `TryResolveText` tries exact parameterized entries and every matching template in order until one resolves cleanly.
- **Parameter resolution (`ResolveAddonText`)**:
  - Parses single and nested `<Sheet(...,<Sheet(...)/>,...)/>` expressions with balanced depth and resolves captures within the requested outer sheet via `TryGetNameInSheet` (stripping articles, HQ icons, and simple plurals, rejecting pure numeric captures, and falling back to general names/labels only for unindexed sheets).
  - Handles one or more `<Time(...)/>` segments sequentially and bare `TopLevelParameter(215..222)` inside `<Switch>`/`<If>`, parsing numeric dates (including trailing sentence periods), Japanese dates, clocks (including minute-less `9 p.m.` and `12:00 a.m.` with word-boundary checks so words like `5 amber` never match), and English weekday names in order; missing clocks on later segments fail open instead of duplicating the first clock.
  - Evaluates `<If(...)>` and `<Switch(...)>` using known integer parameters, choosing the parameter-free `<Else/>` branch when an unknown `<If>` references a missing runtime parameter (while keeping `PlayerParameter` defaults), and failing open on unknown or out-of-range runtime `<Switch(IntegerParameter|TopLevelParameter)>` tags instead of guessing `<Case(1)>`.
  - Substitutes `<Format|Digit(IntegerParameter(n),...)/>`, `StringParameter(n)` (only when non-empty, using literal string replacement), `IntegerParameter(n)` (including remaining-slot mapping when `<Sheet>` consumed lower indices, and spelled-out English counts `zero`..`twelve` only when no digit tokens are present), `Level: N`, and `Item level: N`.
  - Strips private-use UI icon characters (`U+E000`–`U+F8FF`).
  - **Fail-open safety**: If any `IntegerParameter(`, `StringParameter(`, `PlayerParameter(`, `TopLevelParameter(`, `<Sheet(`, or `<Switch(` remains unresolved, `ResolveAddonText` returns empty so the node stays English.
- **Line fitting (`FitPromptLines` & `SelectionLayoutPolicy`)**: If the Chinese prompt has more `\n` lines than the English source, joins lines into one string and uses it only when `GetTextDrawSize` fits within the node's English `Width` and `Height`. Buttons and list items keep at least their original English width and height so centered labels stay aligned.

---

### 4. Chat bubbles (`ChatBubbleHandler`)

Translates `_MiniTalk` bubbles via two distinct paths (native only; no overlay).

```mermaid
sequenceDiagram
    participant Game as Game Engine
    participant YellHook as OnOpenBalloon (Yell Hook)
    participant Sync as SyncBubbles (PreDraw / Setup / Refresh)
    participant Store as TranslationStore
    participant Writer as NativeTextWriter & BubbleLayout
    participant Log as ChatLogRestorer

    alt Path A: Yell Bubble (NpcYell with ShowBalloon flag)
        Game->>YellHook: NpcYellBalloon.OpenBalloon(text, ...)
        YellHook->>Game: Read NpcYell.Instance().YellInfo matching text & ShowBalloon
        YellHook->>Store: TryGetDialogue(english, DialogueRowId("NpcYell", rowId, "Text"))
        alt Translated
            YellHook->>Log: Remember(chinese, english)
            YellHook->>Game: Original(balloon, chineseUtf8, ...)
            Note over Game: Game sizes bubble around Chinese text
        else Untranslated or battle-talk-only
            YellHook->>Game: Original(balloon, english, ...)
        end
    end

    alt Path B: Default Balloon (ENpcBase.Balloon)
        Game->>Sync: _MiniTalk PreDraw / PostSetup / PostRefresh
        loop Each entry in AddonMiniTalk.TalkBubbles
            Sync->>Sync: Compute FNV-1a Hash + length of node->NodeText
            alt Node already translated & still ours
                Sync->>Writer: layout.FitTo(node)
            else Game rewrote same English line (streaming text)
                Sync->>Writer: ReapplyAt() + layout.FitTo(node)
            else Previously missed same text
                Note over Sync: Skip lookup (zero allocation)
            else Text is a yell's Chinese (RecentBubbleTexts)
                Note over Sync: Skip; the game sized the bubble
            else New or changed text (keep the layout the game gave it)
                Sync->>Store: TryGetDialogue(ExtractPlainText(text))
                alt Translated
                    Sync->>Writer: BubbleLayout.Capture(node, nineGrid, bubbleRes)
                    Sync->>Writer: WriteAt() + layout.FitTo(node)
                    Sync->>Log: Remember(chinese, english)
                else Untranslated
                    Sync->>Sync: Record TextHash/TextLength to avoid retries
                end
            end
        end
    end
```

- **Yells**: `OpenBalloon` detour reads `NpcYell.Instance()->YellInfo` (filtering for `NpcYellOutputFlags.ShowBalloon`), resolves row ID + `MessageParams`, and passes UTF-8 Chinese before the game measures the bubble. Battle-talk-only yells are ignored.
- **Default balloons**: Addon populates `BubbleTextNode` after `PostSetup`, so `SyncBubbles` runs on `PreDraw` using a zero-allocation FNV-1a byte hash + length check.
- **Sound-only lines**: A balloon can hold nothing but a sound marker, such as `<squeal> <squeal>`. `NormalizeKey` keeps a lowercase tag, so the line gets a key at all, and `IsOnlySoundMarkers` answers the first candidate when several script lines share it. Before that rule the key came out empty, the line was skipped before lookup, and the bubble stayed English.
- **Layout sizing (`BubbleLayout.FitTo`)**: Leaves `BubbleTextNode` width and flags untouched (changing them causes the game to re-break lines into fragments). The background keeps the margin the game drew around the English line, but only when that margin is a real inset: larger than zero and no wider than the nine-grid's slice offsets. Any other background is holding another line or was not laid out for this one, so the slice offsets are the padding. The target is `chinese + padding`, both ways, so a shorter line shrinks and a longer line grows; the offsets are a fallback, not a floor on every line. Width grows to both sides and shrinks from the right, so the tail stays centred and the left-aligned text keeps its left edge. Height keeps the bottom edge the text and the tail hang from. `BubbleNineGridNode` and `BubbleResNode` follow the same size. A new line keeps the layout the game gave it: the previous line's sizes are not restored before the capture, or the capture is the old line's background. The fit rule is pure (`BubbleGeometry`); the node writes are tested against allocated ATK nodes in `BubbleLayoutTests`.
- **Lifecycle**: `PostHide` intentionally keeps cached translations to prevent font-cache rebuild hitches during multi-line balloon streams. `PreFinalize` calls `ForgetAll`; disabling or unloading calls `RestoreAll` to revert text and node sizes.

---

### 5. Battle talk (`BattleTalkHandler`)

Translates the large line a boss, dungeon narration, or a duty NPC shows near the top of the screen.
Native only; off by default and needs a Chinese font.

```mermaid
flowchart TD
    Game["UIModule.ShowBattleTalk / ShowBattleTalkImage / ShowBattleTalkSound"] --> Hook["BattleTalkHandler detour"]
    Hook --> Enabled{"Enabled && BattleTalk mode?"}
    Enabled -- Off or PageAllSheets --> Orig["Call the original with the game's pointers"]
    Enabled -- InGameText --> Read["Read NpcYell.Instance().YellInfo, then InstanceContentTextClip, then ContentDirector.InstanceContentTexts"]
    Read --> Resolve["Resolve (store, config, text, name, context, MessageParams, bNpcNameRowId)"]
    Resolve --> Hit{"Translated?"}
    Hit -- No --> Orig
    Hit -- Yes --> Swap["Allocate UTF-8 Chinese name and text; keep the last 8 buffers"]
    Swap --> Orig2["Call the original with the Chinese; the game sizes its own box"]
    Enabled -- "NativePage (!PageAllSheets)" --> NP["ResolveNativePage (fallback if untranslated + format speaker name)"]
    NP -- No changes --> Orig
    NP -- Changed text or name --> Swap
```

- **Hook**: the three virtual functions come from `UIModule.Instance()`'s virtual table (indices 198,
  199, 201, from `UIModuleInterface`). Each hook body is wrapped in try/catch and calls the original on
  failure, because throwing inside the game's own call is not allowed.
- **Lookup**: `Resolve` checks `Enabled` and `BattleTalk mode InGameText`, looks the line up by `NpcYell` row id
  first, then `InstanceContentTextData` row id from `InstanceContentTextClipTracker` (Tier B) or a unique
  normalized match in `EventFramework.GetContentDirector()->InstanceContentTexts` (Tier A), and by text last.
  All `InstanceContentTextData` row ids are verified with `TranslationStore.VerifyRowText` and fail open on
  mismatch. It substitutes `MessageParams` through `ResolveIntegerParameters`, and formats the name using
  `TryGetNameById("BNpcName", bNpcNameRowId)` when a clip supplied one (otherwise `ResolveSpeakerName`) through
  `TalkHandler.FormatSpeakerName` when `ShowSpeakerName` is on. `RawExdTranslationLoader` keeps non-TODO
  `_QIB_` rows in `quest/` (skipping only `_SEQ_`, `_TODO_`, `_DUMMYTODO_`, `_SAYTODO_`, and `_QIB_TODO`),
  so quest instance battle-talk lines are available to both `InGameText` and `NativePage` fallback lookups.
- **Native-page mode (`ResolveNativePage`)**: when `BattleTalk` uses `NativePage` mode and
  `PageAllSheets` is off, `BattleTalkHandler` stays active (`IsNativePageMode`). If the body text
  still triggers `NativePageFallbackText.NeedsFallback` (for example from a disabled co-owner sheet or
  a missed row), it falls back to `TranslationStore` without registering the pair in `ChatLogRestorer`.
  Even when native pages already translated the body, `ResolveNativePageSpeakerName` translates and
  formats the speaker name through `TalkHandler.ResolveSpeakerName` (following `ShowSpeakerName`,
  `ShowEnglish`, and `HideSpeakerName`) so speaker names do not stay English when `Names` is off.
- **Name source**: `NpcYellInfo.Name`, unless the `HideSpeakerName` flag is set. A masked `???` stays
  masked.
- **Buffers**: `Marshal.AllocHGlobal`, last eight kept, freed on dispose. The game copies the line into
  its own fields, but a late copy must not read freed memory.
- **Surface split**: `ChatBubbleHandler` filters the same yells on the balloon flag, so a yell with
  both flags is written once per surface.
- **Off mid-line**: the line on screen stays Chinese until its box hides. The next line is English.

---

### 6. World nameplates & target HUD (`NamePlateNameWriter` + `TargetHudHandler`)

Translates visible NPC, object, and summoned minion nameplates in place (`NamePlateNameWriter`) and target/focus/enemy-list HUD names (`TargetHudHandler`) in compatible native mode (no overlay). Both gate NPCs (`BattleNpc`, `EventNpc`) on `Nameplates` (`Names`), interactables (`EventObj`, `Treasure`, `Aetheryte`) on `Interactables`, and summoned minions (`ObjectKind.Companion`) on `MinionsAndPets`, each with independent **Show English** formatting, and yield when `NativeUiPolicy.Claims` reports Native Page ownership.

- **Nameplates (`NamePlateNameWriter`)**: Subscribes to `INamePlateGui.OnNamePlateUpdate`. `Enable()`, `Disable()`, and `Reset()` call `INamePlateGui.RequestRedraw()` to immediately redraw all visible plates when toggled or when the store reloads. Fires only for plates with new or changed names (not per frame). Skips any plate where `handler.PlayerCharacter is not null`, resolves by sheet + row id first (`BNpcName` via `IBattleNpc.NameId`, `ENpcResident` and `EObjName` via `BaseId`, and `Companion` via `BaseId` through `CollectibleLookup`) with `store.TryGetName` fallback, and sets `handler.NameParts.Text` before the game bakes the shared atlas.
- **Target HUD (`TargetHudHandler` + `TargetHudTextPolicy`)**: Hooks `_TargetInfo`, `_TargetInfoMainTarget`, `_TargetInfoTargetOfTarget`, `_FocusTargetInfo`, and `_EnemyList` (`AddonEnemyList`) on persistent `PreDraw` via `DrawNodeSwapper` (`FitColumnEllipsis`). Never mutates `IGameObject.Name` or EXD pages, always skips players (`ObjectKind.Pc`), routes summoned minions (`ObjectKind.Companion`) through `MinionsAndPets` (`("Companion", BaseId)` via `CollectibleLookup`), resolves entities from `ITargetManager` (`Target`, `Target.TargetObject`, `FocusTarget`), `Hud2NumberArray.TargetOfTargetEntityId`, and `EnemyListNumberArray.Enemies[i].EntityId` via `IObjectTable.SearchByEntityId`, and caches per-addon entity-ID signatures so unchanged frames do zero allocations and zero rescans. Discovers name text nodes dynamically against the live `IGameObject.Name` (zero magic ULD node ids), preserving leading PUA icons or level badges (`Lv. 90 `, `Lv90 `, `[90] `) and trailing duplicate-enemy letter markers (`" A"`..`" Z"`) while leaving HP%, timers, and castbars untouched.
- **Fallback**: Misses leave original English intact, and hiding, closing, disabling, or switching to a player restores the original node text and flags cleanly.

---

### 7. Item names & descriptions (`ItemNameHandler` + `ItemNameWindow`)

Translates hovered item names (`Items`) and descriptions (`ItemDescriptions`) independently across `ItemDetail` and `MiragePrismPrismItemDetail`.

- **Name lookup (`Items`)**: `ParseHoveredItem` strips HQ (`>= 1,000,000`) and collectible (`>= 500,000`) offsets and routes event items (`>= 2,000,000`) to `EventItem`. `Resolve` tries `TranslationStore.TryGetNameById` first and falls back to `TryGetName(englishName)`. In `InGameText` mode, `ItemDetail.ItemNameText` clears `WordWrap | Ellipsis`, grows width to fit, and moves English onto a second line when wider than `AvailableWidth`; a missing node falls back to `ItemNameWindow`.
- **Description lookup (`ItemDescriptions`)**: `NativeSurfaceLookup.TryResolveItemDescription` resolves `Item` col 2 (`Description`) and `EventItemHelp` col 0 (`Description`) dynamically from the installed raw archives (with OpenCC conversion and fallback variant support). On `ItemDetail`, `ItemNameHandler` passes `AddonItemDetail.DescriptionText` through `ItemDescriptionSplicer.Splice`, which matches the authoritative English description inside the live SeString buffer (handling `WordWrap` `\r`, soft-hyphens, `SeString` `NewLine`/`Hyphen`/`NonBreakingSpace`, and leading/reset formatting macros) and replaces only that span so game-appended lines and third-party plugin suffixes stay intact (with `SeStringCompact.CollapseNewLines` applied only to the Chinese segment). If the live node already contains the Chinese description (for example after another plugin appends lines late), the node is left alone. Writes go through `DrawNodeSwapper` (`NodeFitMode.WrapMultiLine`), and `TooltipVerticalReflow` reflows `AddonItemDetail.DescriptionGroup`, lower sibling groups, inner container siblings (`CrafterNameText`), and full-height frames without touching `ShopSellingPriceText` or plugin-appended nodes.
- **Glamour Dresser tooltip (`MiragePrismPrismItemDetail`)**: Reads `AgentMiragePrismPrismItemDetail.Instance()->ItemId` and uses `SelectMirageItemDetailNodes` over `DrawNodeSwapper.CollectTextNodes` to match the live English `Item.Name` (preserving trailing `\uE03C` / `\uE03D` quality glyphs) and `Item.Description`, without casting to `AddonItemDetail*`.
- **Restore safety**: `Items` and `ItemDescriptions` each check `NativeUiPolicy.Claims` before running. `PostHide`/`PostClose` restore text and reflow geometry; `PreFinalize` drops state without dereferencing freed nodes.

### 8. Actions/Status & Place Names (Compatible native)

When **Quests** (`Quests`), **Quest details** (`QuestDetails`), **Codex & Notes** (`CodexAndNotes`), **Duties** (`Duties`), **Duty descriptions** (`DutyDescriptions`), **Item names** (`Items`), **Item descriptions** (`ItemDescriptions`), **Shops** (`Shops`), **Action names** (`Actions`), **Action descriptions** (`ActionDescriptions`), **Status names** (`StatusNames`), **Status descriptions** (`StatusDescriptions`), **Place names** (`Map`), **Minions & pets** (`MinionsAndPets`), **Collectible names** (`CollectibleNames`), **Menus** (`Menus`), or **Chat log** (`ChatLog`) uses **Compatible native (plugin-safe)** (`InGameText`), `Plugin.AdvanceSurfaceLookup` builds a `NativeSurfaceLookup` snapshot off the game thread directly from installed raw EXD tables in `NativeRawDataStore` (`Action`, `ActionTransient`, `Trait`, `MainCommand`, `MainCommandCategory`, `Status`, `PlaceName`, `Aetheryte`, `HousingAethernet`, `Weather`, `GatheringPointName`, `Town`, `GeneralAction`, `BuddyAction`, `PetAction`, `TraitTransient`, `CraftAction`, `ExtraCommand`, `CompanyAction`, `BgcArmyAction`, `BgcArmyActionTransient`, `Perform`, `PerformTransient`, `ActionComboRoute`, `ActionComboRouteTransient`, `AozActionTransient`, `PvPSelectTrait`, `PvPSelectTraitTransient`, `MKDTrait`, `Item`, `EventItem`, `EventItemHelp`, `GilShop`, `SpecialShop`, `SpecialShopItemCategory`, `TopicSelect`, `InclusionShop`, `InclusionShopCategory`, `InclusionShopWelcomText`, `CollectablesShop`, `CollectablesShopItemGroup`, `DisposalShop`, `DisposalShopFilterType`, `FccShop`, `GCShopItemCategory`, `LotteryExchangeShop`, `FittingShopCategory`, `FittingShopItemSet`, `TomestoneConvert`, `Quest`, `Leve`, `JournalCategory`, `JournalGenre`, `JournalSection`, `ContentFinderCondition`, `ContentFinderConditionTransient`, `ContentRoulette`, `ContentType`, `ContentUICategory`, `ContentsNote`, `DeepDungeon`, `Companion`, `CompanionTransient`, `CompanionMove`, `Pet`, `MinionRace`, `MinionSkillType`, `Mount`, `MountTransient`, `Ornament`, `OrnamentTransient`, `Title`, `Race`, `Tribe`, `GuardianDeity`, `OnlineStatus`, `AkatsukiNoteString`, `MYCWarResultNotebook`, `VVDNotebookContents`, `VVDNotebookSeries`, `VVDVoteRouteLabel`, `MKDLore`, `WeeklyBingoText`, `QuestRedoChapterUI`, `QuestRedoChapterUICategory`, `QuestRedoChapterUITab`, `RelicNoteCategory`, `Addon`, `ConfigKey`, `ClassJob`, `BaseParam`, `BeastTribe`, and `LogMessage`) paired with the live client's sheets. `ActionNameByText` registers player actions and UI action sheets before non-player monster actions, and keeps `MainCommand` labels out so window titles such as `Actions & Traits` are not rewritten on the Actions surface.

`ActionStatusHandler` gates action UI and status tooltips separately:

- **`ActionDetail` and `ActionMenu`**: follow `TranslationSurface.Actions` (action names and **Show English**) and `TranslationSurface.ActionDescriptions` (action descriptions). `ActionMenu` scans only `ContentsContainer` / `ActionContentsContainer` (skipping the title bar and sidebar). `ActionDetail` matches strictly by `HoveredAction.DetailKind` (`GeneralAction` checks `BaseActionId` before `ActionId`; `BuddyOrder` resolves `BuddyAction`; unknown `DetailKind` values stay English) and evaluates job/level conditionals with `ActionDescriptionEvaluator` against live state.
- **Status tooltips (`Tooltip`)**: follow `TranslationSurface.StatusNames` (status titles and **Show English**) and `TranslationSurface.StatusDescriptions` (status descriptions). In mixed mode (`StatusNames = NativePage`, `StatusDescriptions = InGameText`), the live tooltip already receives a Chinese or bilingual (`中文 (English)`) status title from the `Status` native page. `NativeSurfaceLookup` indexes Chinese status names alongside English names and resolves both Chinese-only and bilingual status titles in `TryResolveStatusTooltip`, so `ActionStatusHandler` still translates the status description while leaving the paged title intact. `TryResolveStatusTooltip` requires a multi-line `Title\nDescription` tooltip and matches the normalized description body (handling `WordWrap` intra-word dashes and soft-hyphen wraps) against `Status.Description` candidates, so duplicate-name statuses pick the right row and unrelated multi-line tooltips are not overwritten.

Multi-line descriptions wrap inside `DrawNodeSwapper` using the container's available width (`DrawNodeWrapPolicy`), try tightening line spacing slightly at the native font size before stepping font size down to `10`, and fall back to collapsed line breaks (`SeStringCompact.CollapseNewLines`) when needed so tooltips do not overflow below their panel frame. On `ActionDetail`, `ItemDetail`, and `MiragePrismPrismItemDetail`, handlers measure the live wrapped English description height via `MeasureCurrentWrappedHeight` before swapping so reused nodes with stale `Height` values still compute the true delta, descriptions allow both shrinking and growing height at native font size (`maxWrapExtraHeight = 160`, `allowShrinkHeight = true`), and `TooltipVerticalReflow` (backed by `ActionDetailLayoutPolicy`) vertically reflows the description container, inner siblings below the description, lower root-level groups, and full-height background/frame nodes (matching visible frame nodes that span the tooltip content even when their live height is shorter or taller than `RootNode->Height`, while skipping short top headers)—also enforcing a minimum clearance gap before any visible footer node, even when an initial delta is zero and overlap appears on a later frame, clamping `addon->Y` inside screen bounds when growing—and restores them only while the description node still holds our Chinese bytes. `DrawNodeSwapper` measures the live English draw height before `WrapMultiLine` fitting (preserving container-owned stub heights when `allowShrinkHeight` is false), measures `FittedWidth`/`FittedHeight` once on initial swap so `PreDraw` re-apply after `PostDraw` restoration skips `ResizeNodeForCurrentText()`, captures post-`SetText` `AppliedUtf8` bytes so FFXIV `WordWrap` `\r` mutations do not trigger per-frame re-scans or break `PostDraw` restores, tracks `AddonAddress` per addon to drop stale pointers if an addon is recreated, and prunes missing node pointers on rescan. Cached node defaults keep reused tooltip nodes (`ActionDetail`, `ItemDetail`, `Tooltip`) from inheriting a shrunk font size or line spacing after the game overwrites text. `DrawNodeSwapper.RestoreSwap` only calls `ResizeNodeForCurrentText()` when `FontSize` or `LineSpacing` was restored on a resizable node (never on `TextFlags`-only restores), and preserves node width so fixed-width title and list nodes (`ActionDetail` node 5, `ActionMenu` rows) never shrink and hard-wrap. Restoring already-wrapped original text through `DrawNodeSwapper.RestoreOriginalTextWithoutRewrap` temporarily clears `TextFlags.WordWrap | TextFlags.Ellipsis` during `SetText` and restores original flags and dimensions in `finally` across `DrawNodeSwapper`, `SelectionDialogHandler`, `ChatLogPanelHandler`, and `NativeTextWriter`. Both `ActionStatusHandler` and `PlaceNameHandler` (`AreaMap`, `_NaviMap`, `_LocationTitle`, `_LocationTitleShort`, `_DTR`, `Teleport`, `TelepotTown`, and map-marker `Tooltip`) preserve inline SeString icon macros, PUA glyphs, level/rank badges, and trailing coordinates (`MapTextPolicy.TryTranslateSeString`), verify on `PreDraw` with zero-allocation byte-span comparison, and restore original English on hide, close, disable, or dispose. `MapTextPolicy.TryTranslateSeString` counts only true inline icon macros (`MacroCode.Icon`/`MacroCode.Icon2`) and PUA glyphs toward column icon width budgets (never color/italic formatting macros), maps `MacroCode.Hyphen` and `MacroCode.NonBreakingSpace`, and tries whole-SeString and whole-multi-line matching before per-line fallback so multi-line, hyphenated, and mid-phrase italicized `PlaceName` entries (such as guild labels) translate while preserving `<NewLine/>` breaks. Floating map-canvas labels on `AreaMap` and `TelepotTown` use `NodeFitMode.PreserveLayout` (keeping original flags, alignment, and dimensions without `Ellipsis` or `OverflowHidden` truncation), while `AreaMap` headers (`AreaTextNode`, `SubAreaTextNode`, `TitleTextNode`, `RegionDropDownList->Checkbox`, `TerritoryDropDownList->Checkbox`) use `GrowSingleLine` and `AreaMap` dropdown list rows use `PreserveLayout` with `TextFitter` so `TextFlags.Ellipsis` is never forced onto reused persistent `AreaMap` nodes (preventing FFXIV's `SetText` from truncating `NodeText` in-place to `"Thanal..."` on region switches); other lists keep `FitColumnEllipsis`. `AreaMap` also pairs its expanded agent/marker/dropdown signature with a `150 ms` node-text fingerprint check to translate late-populated map markers and opened dropdowns. `Teleport` discovers its tree list and region tabs safely from `UldManager.NodeList` (`ComponentType`) instead of shifted `AddonTeleport*` offsets, and `TelepotTown` (paired with `AgentTelepotTown.Instance()->Data->Entries`) and `Teleport` enforce mandatory `PostDraw` English restoration and leave nodes English during `Refresh()`, so Lifestream and GatherBuddyReborn always read English between frames. Shared `Tooltip` runs map/weather/gathering matching only while `AreaMap`, `TelepotTown`, or `Teleport` is visible and yields to `ActionStatusHandler` on status tooltips (`MapTextPolicy.IsStatusTooltipText`).

`QuestHandler` handles **Quests** (`Quests`, titles + journal category/genre/section labels, with optional `ShowEnglish`) and **Quest details** (`QuestDetails`, objectives and journal text) independently through `NativeSurfaceLookup.Quests` (`QuestLookup`):

- **Async on-demand script cache**: `QuestLookup` indexes `Quest` (English and Chinese titles, including duplicate groups for mixed-mode `NativePage` + `InGameText` lookups), `Leve`, `JournalCategory`, `JournalGenre`, and `JournalSection` up front, and loads each quest's `quest/{dir}/{id}` script (`_TODO_` / `_SEQ_` rows classified by `ScriptRowClassifier`, expanding `<If>` / `<IfPcGender>` / `<Switch>` branches via `SeStringVariants` and restricting row-id fallback to keyless rows) off-frame through a bounded worker queue (`MaxConcurrentScriptLoads = 2`) into a 64-quest LRU cache with deduplicated in-flight tracking, coalesced `ScriptLoadVersion` bumps per batch, non-caching + retry cooldown for transient/disposed read errors, lazy fallback-archive reads, OpenCC conversion, and `TranslationStore` fallback. While a candidate quest script is loading, lookup returns immediately, aborts multi-paragraph/line fan-out, and skips leve and `TranslationStore.TryGetDialogue` fallbacks until the batch finishes. All six compatible-native lookups (`QuestLookup`, `DutyLookup`, `MapLookup`, `ShopLookup`, `CollectibleLookup`, and `MenuLookup`) share `WrappedTextNormalizer` to preserve intra-word dashes across `WordWrap` breaks and retry soft-hyphen (`-\r` / `-\n`) wraps.
- **Persistent HUD/journal surfaces (`_ToDoList`, `Journal`, `JournalDetail`)**: `_ToDoList` resolves tracked quests from `UIState.QuestTodoList.Todo.TrackedQuests` (`65536 + ushort`), preserves leading icon/bullet/level markers and trailing progress counters or timers (`QuestTextPolicy.SplitAffixes`), and uses `PreserveLayout` with `TextFitter` trimming when `_ToDoList.RightAligned` is set. `Journal` walks `AtkUnitBase` text nodes dynamically (skipping editable inputs) without hardcoded node ids, resolving quest/leve titles, `Journal*` labels, `PlaceName` region headers (`MapLookup`), and exact static `Addon` chrome (`MenuLookup.TryResolveAddonLabel` / `TranslationStore.TryGetAddonLabel`). On quest-hosted `JournalDetail`, static `Addon` section headings (`Description`, `Objectives`, `Summary`) and buttons (`Map`, `Abandon`) use the same chrome helper while keeping buttons isolated from `TryTranslateDetailBlock` and leaving `JournalAccept`/`JournalResult` buttons English. `JournalDetail` reads `AgentQuestJournal.Instance()` (`SelectedQuestId` and `SelectedCompletedQuestId`, preferring the active tab's id and falling back to the secondary id if needed), verifies it against normalized `DutyNameTextNode` text (accepting English, Chinese, and bilingual `中文 (English)` titles, and falling back across all quest ids sharing a duplicate title such as the 8 `Close to Home` quests when no selected id matches, including wrapped 2-line titles), decodes inline SeString `NewLine` macros (`02 10 01 03`) before `QuestLookup` matching and re-encodes `\n` back as `NewLine` macros on SeString nodes, splits multi-paragraph completed-quest and summary blocks on blank lines (`\r\r` / `\n\n`)—joining up to 6 adjacent paragraphs when a single `_SEQ_` row itself contains internal `\n\n` breaks such as `※...`—before single-line fallback while preserving `\n\n` spacing, and swaps `DutyNameTextNode` plus conservative `maxWrapExtraHeight = 0` detail nodes without modifying `AtkComponentJournalCanvas` geometry. `HandlePreDraw` tracks `(QuestLookup, ScriptLoadVersion, HasPendingScripts)` per script-using addon (`_ToDoList`, `JournalDetail`, `JournalAccept`, `JournalResult`) so only addons waiting on pending scripts rescan when a batch completes; `Refresh()` across all compatible-native handlers only clears/restores swaps and marks enabled addons dirty so `OnTick` and `UiBuilder.Draw` never translate synchronously.
- **PostDraw-restored dialog surfaces (`JournalAccept`, `JournalResult`)**: `JournalAccept` swaps `QuestTitleText` and `JournalCanvasText`; `JournalResult` swaps its quest title/text nodes (`AtkTextNode250` / `AtkTextNode258`) while leaving reward item rows untouched. Both register `AddonEvent.PostDraw` -> `DrawNodeSwapper.RestoreAfterDraw` so automation plugins such as TextAdvance and Questionable always read original English between frames.
- **Shared `JournalDetail` ownership**: `JournalDetailHost` routes `JournalDetail` instances hosted by `ContentsFinder` or `RaidFinder` (`AtkAddonControl.ChildAddons`, `HostId`/`ParentId`, or visible host) to `DutyHandler`, while `QuestHandler` handles `Journal`/`GuildLeve` instances and yields cleanly on Duty-owned instances (using `DrawNodeSwapper.IsBoundTo` so simultaneous `Journal` and Duty Finder windows never clear each other's swaps).

`DutyHandler` handles **Duties** (`Duties`, duty/roulette/category titles with optional `ShowEnglish`) and **Duty descriptions** (`DutyDescriptions`) independently across `ContentsFinder`, Duty/Raid-hosted `JournalDetail`, `ContentsFinderConfirm`, `ContentsInfo`, `LookingForGroup`, and `LookingForGroupDetail` through `NativeSurfaceLookup.Duties` (`DutyLookup`):

- **Hosted `JournalDetail` + macro-aware descriptions**: Duty Finder (`ContentsFinder`) and High-end Duty (`RaidFinder`) display the selected duty title and description inside an embedded `JournalDetail` child addon (`DutyNameTextNode` + `JournalCanvasNode` `NodeId = 8`). `DutyHandler` reads `AgentContentsFinder` or `AgentRaidFinder` (`InterfaceSub.SelectedDutyId` and `InterfaceSub.Description`), keeps `maxWrapExtraHeight = 0` so `AtkComponentJournalCanvas` geometry stays intact, and always encodes multi-line Chinese breaks as binary SeString `NewLine` (`02 10 01 03`). `DutyLookup` expands `<If>` gender branches on `ContentFinderConditionTransient` (rows 243 and 658) via `SeStringVariants`, normalizes runtime-evaluated `ContentRoulette` reset times (`resets at 11 p.m.`) so live descriptions match EXD rows, and preserves CN `<SetResetTime><If>` macros as a placeholder that `DutyTextPolicy.ApplyRouletteResetHour` substitutes from the live English reset time.

`ShopHandler` handles **Items** (`Items`, with optional `ShowEnglish`) and **Shops** (`Shops`, shop titles, tabs, and categories) independently across `Shop`, `InclusionShop`, `ShopExchangeCurrency`, `ShopExchangeItem`, and `MiragePrismPrismBoxCrystallize` through `NativeSurfaceLookup.Shops` (`ShopLookup`):

- **Authoritative agent ids + dynamic lookup**: `Shop` reads `AgentShop.Instance()` (`ItemReceiveSpan`/`ItemCostSpan`), `InclusionShop` reads `AgentInclusionShop.Instance()->Data` (`Categories`/`SubCategories`/`Items`), and `MiragePrismPrismBoxCrystallize` reads `AgentMiragePrismPrismBox.Instance()->Data->CrystallizeItems`; `ShopExchangeCurrency` and `ShopExchangeItem` walk `AtkUnitBase` dynamically without struct offsets.
- **Mandatory `PostDraw` restore + HQ `\uE03C` preservation**: All five addons swap on `PreDraw` (with pre-swap English signature capture for zero-rescan, zero-resize steady frames), restore exact original English + `\uE03C`/`\uE03D` bytes on `PostDraw`, and never translate during `Refresh()`, keeping ItemVendorLocation, PandorasBox (`DisableKnownGlam`), AutoRetainer, and PennyPincher seeing original English.

`CollectibleHandler` handles **Minions & pets** (`MinionsAndPets`: `MinionNoteBook`, plus summoned minion nameplates and target HUD via `NamePlateNameWriter` / `TargetHudHandler`) and **Collectible names** (`CollectibleNames`: `MountNoteBook`, `OrnamentNoteBook`, `TitleList`, `CharacterTitle`) independently through `NativeSurfaceLookup.Collectibles` (`CollectibleLookup`):

- **Selected-entry id overrides + dynamic node walk**: `MinionNoteBook` reads `AgentMinionNoteBook.Instance()->CurrentSelection->Id` for exact `Companion` + `CompanionTransient` detail lookup (using English transient fields cached off-frame during `CollectibleLookup.Build`), and `MountNoteBook` reads `AgentMountNoteBook.Instance()->CurrentSelection->Id` for exact `Mount` + `MountTransient` detail lookup. All five addons walk `DrawNodeSwapper.CollectTextNodes(..., skipEditableInputs: true)` dynamically (never rewriting search `TextInput` boxes, zero magic ULD node ids), preserve title brackets (`«...»`, `<...>`), resolve gender-neutral English titles by local player sex across `TitleList`, `CharacterTitle`, `Character`, and `CharacterStatus`, and keep `Companion`/`Pet` EXD pages original for PetRenamer.

`CodexHandler` handles **Codex & Notes** (`CodexAndNotes`) across `AkatsukiNote`, `WeeklyBingo`, `MYCWarResultNotebook`, `VVDNotebook`, `MKDLoreBook`, `QuestRedo`, and `RelicNoteBook` through `NativeSurfaceLookup.Codex` (`CodexLookup`):

- **Branch-paired codex index + scoped fallbacks**: `CodexLookup` indexes 11 codex EXD sheets (skipping `MYCWarResultNotebook` slot 0 `NameJP`), pairs conditional Chinese branches with English branches when counts match, and supports unique ellipsis-prefix lookup for truncated list titles. `CodexTextPolicy` checks `CodexLookup`, then `DutyLookup` for `WeeklyBingo`, then `DutyLookup` / `MapLookup` / `QuestLookup` (leve names) for `RelicNoteBook`, then `MenuLookup` for static `Addon` chrome. `CodexHandler` walks `DrawNodeSwapper.CollectTextNodes(..., includeListRenderers: true, includeNestedListRenderers: true, skipEditableInputs: true)` with `maxWrapExtraHeight: 0` and restores English on hide, close, disable, or dispose.

`MenuChromeHandler` handles selective safe **Menus** (`Menus`, plus `Title`/`Race`/`Tribe`/`GuardianDeity`/`OnlineStatus` on `Character`/`CharacterStatus` when `CollectibleNames` is `InGameText`) through `NativeSurfaceLookup.Menus` (`MenuLookup`):

- **Strict allowlist + domain-first static index**: `MenuLookup` checks exact domain sheets (`BaseParam`, `MainCommand`, `MainCommandCategory`, `ConfigKey` slot 1 display `Text`, `LogFilter`, `LogKind`), then case-insensitive domain sheets (`ClassJob` excluding `Abbreviation`, and `BeastTribe`), and finally static non-parameterized `Addon` labels (skipping rows containing runtime `<Format>`, `<IntegerParameter>`, `<StringParameter>`, `<If>`, or `<Switch>` macros) so generic `Addon` strings never shadow domain names. `MenuChromeHandler` hooks only six static windows (`Character`, `CharacterStatus`, `CharacterClass`, `CharacterRepute`, `ConfigSystem`, `ConfigCharacter`) and never hooks `ChatLog*`, `LookingForGroup*`, `FriendList`, `PartyMemberList`, `FreeCompany*`, `Select*`, or editable `TextInput`/`NumericInput` components.
- **Player and stat safety guards**: `MenuChromeTextPolicy.ShouldSkipNodeText` always skips the local player's name, Free Company name/tag, current/home world names, single-character strings, and numeric stat slots (such as `CharacterPanelRefined` values like `4,210`, `2.47s`, `25.4%`, `Lv. 100`, `IL 730`).

`ChatLogPanelHandler` handles display-side **Chat log** (`ChatLog`) across `ChatLogPanel_0..3` through `NativeSurfaceLookup.ChatLog` (`ChatLogLookup`), `ChatLogTranslationCache`, and `ChatLogLineRewriter`:

- **100% English chat pipeline for plugins**: `ChatLogPanelHandler` observes `IChatGui.LogMessage` (`ILogMessage.LogMessageId`) and `IChatGui.ChatMessage` read-only (never mutates `IMutableChatMessage`, never sets `IsHandled`, and never modifies `RaptureLogModule.LogMessageData`), while also recording restored Story NPC lines emitted by `ChatLogRestorer.StoryLineRestored`. All player-authored, GM, echo, and debug channels (`ChatLogTextPolicy.IsExcludedChannel`) are strictly ignored.
- **Dynamic `LogMessage` index**: `ChatLogLookup` indexes `LogMessage` column 0 dynamically from raw SqPack archives into static ID/English maps (requiring non-empty, non-reserved English text) and strict literal-segment parameterized templates (supporting multi-arg binary `Kilo`/`Digit`/`Fixed`/`Float` placeholders while rejecting branching `<If>`/`<Switch>`/`<Sheet>`/`<Time>` macros so unresolved rows fail open to English). Pending `LogMessageId` correlation uses strict ID-only `TryResolveByLogMessageId`, and `ChatLogTextPolicy.IsExcludedChannel` skips all player-authored channels including `FreeCompanyAnnouncement` and `PvpTeamAnnouncement`.
- **Hash-gated binary SeString line rewrite (no `PostDraw` restore)**: On `PreDraw`, `ChatLogPanelHandler` computes an allocation-free FNV-1a hash of `AddonChatLogPanel.ChatText->NodeText`, skipping steady frames in O(1) and skipping while `LogViewer.IsSelectingText` is true. After writing rewritten bytes, it re-reads the live post-`SetText` `ChatText->NodeText` span so FFXIV `WordWrap` `\r` mutations preserve the O(1) fast path and `RestorePanelCore`. `ChatLogLineRewriter` splits lines on `\r`, `\n`, and `MacroCode.NewLine`, joins up to 6 continuation segments for word-wrapped or multi-line entries without crossing `MacroCode.Link` or timestamp boundaries, preserves timestamps, separators, and balanced outer color/glow payloads verbatim, and leaves any line containing an interactive `MacroCode.Link` payload completely untouched. `PostDraw` restore is deliberately omitted to preserve `LogViewer.HandleLinkClick` hit-testing and avoid per-frame full-buffer glyph rebuilds; original saved English bytes are restored cleanly on hide, close, disable, `NativePage` claim, or dispose via `DrawNodeSwapper.RestoreOriginalTextWithoutRewrap` (temporarily clearing `TextFlags.WordWrap | TextFlags.Ellipsis`).

---

### 9. Game font (`FontReplacementService`)

The native surfaces write Chinese into the game's own windows, which draw with the game's font.
`FontReplacementService` can supply the font itself as an added `.ttmp2` pack, with no mod
manager. With the game's original font selected it installs no hooks, so it costs nothing until the
user adds a pack. The overlay is unaffected. The setting is in the top-level **Game font** section
of the sidebar, because the replacement changes the font of the whole game.

**Download Sinophone CJK font** fetches a pack built from Source Han Sans. The pack is generated
by `tools/fontpack` locally (not CI), includes the required and lobby files, and carries the SIL
Open Font License in the zip and in the imported pack folder.
`FontPackDownload` downloads the unified `SinophoneCJK` pack, extracts the `.ttmp2`, and imports it
through `FontPackStore`. No font data is embedded in the plugin.

1. **Add the pack once.** **Add a .ttmp2 font pack** copies the pack's files into
   `<plugin config>/fontPacks/<id>` (`FontPackStore`) and records the manifest name. After that the
   downloaded `.ttmp2` can be deleted; nothing reads it again. The pack list shows every added pack,
   and exactly one is selected at a time, or **Use the game's original font**. Importing the first
   pack selects it; a later one waits for the user to pick it.
2. **Read the pack.** `FontPackExtractor` reads the TexTools manifest (`TTMPL.mpl`, a JSON object
   with a `SimpleModsList` array of entries into `TTMPD.mpd`), or walks an already extracted folder
   (the tests and the legacy migration use that path; the settings only add `.ttmp2` files).
   `TTMPD.mpd` is an **SqPack block container**, not a flat blob: an entry's `ModOffset`
   points at an `SqPackFileInfo` header followed by compressed blocks, and `ModSize` is that
   compressed span. The extractor reads each entry with `Lumina.Data.SqPackStream` and writes the
   decompressed bytes. Copying the `ModOffset`/`ModSize` span instead stores SqPack data where the
   game expects a `.fdt` or `.tex`, and every glyph disappears in game. It writes the 25 required
   font files (plus any extra in-game `font<N>.tex` atlas textures and optional `*_lobby.fdt` /
   `font_lobby<N>.tex` files) and refuses a pack that lacks any of the 25 required files. A
   Chinese-client pack (`chnaxis_*`, `font_chn_*`) is refused with a message pointing to a
   global-client pack or the built-in Sinophone CJK font, because the global client would keep its original font. `FontPackCoverage`
   checks the extracted text tables (skipping the five digit-only tables `jupiter_45`, `jupiter_90`,
   and `meidinger_16/20/40`) and warns in **Game font** and the log when a selected pack leaves
   in-game text families Latin-only.
3. **Apply and hot-reload.** Selecting a pack in-game records `ActiveFontPack` and shows
   **Apply & reload font** in **Game font** (and inside the setup wizard) only when the selection
   differs from the active font (hiding it again if reverted back). Clicking apply installs
   persistent hooks (if not already installed at startup), registers the pack into the append-only
   session `FontRedirectRegistry`, swaps the active game-path routing table atomically, and invokes
   `AtkModule` vtable slot `43` (`ReloadFonts(false, true)`) on `IFramework.RunOnFrameworkThread`
   once `AtkModule.IsUIReady()` holds and Penumbra is absent. Reverting to the original font clears
   active routes and triggers reload without unhooking `FileThread` readers mid-session, and deleting
   a pack already served in the session is deferred until plugin unload. Startup still installs
   hooks before the client enters the world (`LoadRequiredState: 2`), while a dev reload skips auto-reloading
   until the user clicks **Apply & reload font**. The old single-path setting is migrated once at startup.
4. **Ask Penumbra first.** Over IPC, `Penumbra.ResolvePlayerPath` and then
   `Penumbra.ResolveDefaultPath`. If any font path resolves to another file, Penumbra owns the font
   and the built-in path stays off. The early load can run this check before Penumbra registers its
   IPC, so it can miss; see the note in `docs/architecture.md`.
5. **Redirect before the handle exists.** Hook `ResourceManager.GetResourceSync` / `GetResourceAsync`
   and, for a font path with no segment in the request, swap the UTF-8 path to the selected pack's file and
   the hash to the CRC32 of that path. The path uses forward slashes, which is the form the game
   hashes and checks. Then hook `ReadSqPack` to switch the local-path descriptors to
   `FileMode.LoadUnpackedResource`, write the Windows path into `FilePath` and into a caller-frame
   `FileInterface` at `+0x21`, call `ReadFile`, and put the caller's fields back. Other paths go to
   the original.
6. **Load replaced textures with the game's local loader.** Since Dawntrail a texture is checked
   against the game's resource state file first, and a file on disk has no entry, so the normal load
   fails. Hook `CheckFileState` to answer "absent" for the CRC64 of each replaced `.tex` (folder CRC
   in the high word, file CRC in the low word, ASCII lower case), remember it on the thread, and
   after the failed `TextureResourceHandle.OnLoad` call `LoadTexFileLocal` with the same descriptor
   and the game's level of detail, then `UpdateCategory`. A missing signature refuses the whole pack.
7. **Be loaded before the game reads its fonts.** The manifest sets `LoadRequiredState: 2` and
   `LoadSync: true`. At the default stage the plugin loads about ten seconds after boot, long after
   the client has read its fonts.
8. **Check the font.** `GlyphProbe` asks the game's font manager whether it has a glyph for each
   character. The Testing section names the missing characters in a dev build. A release build does not
   test the font: the first-run setup leaves the profile choice to the user, because a font mod can
   supply the glyphs after the game builds its font sets. A chat bubble case reads the `_MiniTalk`
   text node's font type.

The plugin ships no font data: the pack stays the user's file. The file redirection follows the MIT
VFXEditor code at commit `8be61a5` and Penumbra's resource loader; the texture path follows
Penumbra's `RsfService`. See `THIRD-PARTY-NOTICES.md`.
