# Native UI

Status: merged into `main` and shipped in 0.6.0. The data source is the ixion raw EXD archive
only; the native pack, DataPrep tool, and embedded JSON artifacts described later in this document
are historical. The first-run default preset is **Plugin-safe**; **Story-focused** pages 6 story-critical
surfaces and uses Compatible native for 14 core world/gameplay surfaces; **Full Chinese** pages every
page-capable surface. Users can switch any surface
individually or turn on **Replace every sheet** (`PageAllSheets`) in the **Testing** section.

This feature moves translation from the Sinophone overlay into the game's own UI. The game draws
Chinese because it reads a patched sheet page, not because a handler wrote over a node. Overlays
stay for the surfaces where the layout must stay under our control, such as Talk.

## Decisions

- The feature is part of the existing plugin, in an internal `Sinophone.Native` library. It is not
  a second plugin.
- The first release uses native pages for story. The native text and overlay paths stay available
  per surface and as fallback. The overlay stays an option for users who want the plugin window.
- A short name shows Chinese first and English in brackets on one line: `中文 (English)`. Item
  tooltips use the same string on the line the tooltip already draws. This matches what the
  current handlers show.
- Sensitive sheets stay on text or overlay, so other plugins keep reading the original values.
  Page replacement changes the sheet for every reader. A Compatibility profile for script pages is
  planned after full story coverage is verified.
- Story surfaces come first: static Talk sheets, script pages, battle talk, and chat bubbles. The
  default first-run preset is Plugin-safe; Full Chinese and Story-focused use `StoryPages = All`.
- Text-only first. Replacing ULD layouts is a later phase.
- Both CN and TC raw archives are downloaded. There is no native pack.
- First run opens a 5-step setup wizard (language, font choice, source, preset, summary) with four
  presets: Plugin-safe, Story-focused, Full Chinese, and Overlay only. `/sinophone setup` and the
  General-section button reopen it.

## Why an internal library, not a second plugin

A second plugin would install twice, update twice, and need a second copy of the data, font, and
settings code. It would also fight the existing plugin for the same file-reader hook. The native
layer is the same product with a different data path.

`src/Sinophone.Native` is a plain `net10.0` library. It holds no Dalamud types, so every parser and
builder is tested in the normal test project. The plugin references it. The feature ships in
0.6.0; a preset or a per-surface mode turns it on.

## The pack is keyed by sheet row, not English text

> Historical: the native pack was removed in 0.6.0. The current pipeline reads the ixion raw EXD
> archive by sheet, row id, and string column directly. The row-id idea below still applies.

The current store is keyed by English text. One English line shared by several rows is the source
of the recurring lookup fixes.

The native pack is keyed by `sheet + row id + string column`. That id is what the game uses, and
what the page builder and the handlers both read. One English line can belong to a hundred rows;
each row keeps its own Chinese. No text match is involved on this path.

## Architecture

```
ixion SqPack (sdo / userjoy 0a0000)
        |
        v
NativeRawDataStore + NativeRawPageSource
        |
        +--> ExdPageBuilder.ConvertRawPage / MergeFallbackRaw (Chinese-only pages)
        |
        +--> ExdPageBuilder.BuildBilingualFromRaw / PatchFromRawStrings (Bilingual or cross-patch sheets)
                    |
                    v
             NativePagePool (prepared page cache)
                    |
                    v
             GameFileRedirectHook -> game Excel sheet -> native UI

Lumina / other plugins -> original English
```

Every surface has one owner. A sheet is either patched by the page service or written by a
handler, never both.

## Page format and patch rules

An EXH file describes a sheet: fixed row size, string-column offsets, page table, and language
table. An EXD file holds the rows. A row is a fixed part plus a string pool. Each string column has
a pointer into the pool.

A page table entry holds the page's first row id and its row count. The game names the page file
after the first row id, `exd/<sheet>_<start id>_<language>.exd`, so that id is also the number the
reader asks for. The second field is only the row count and never a file number.

A sheet whose language table holds only `none` (for example `Map` and `TerritoryType`) has no
language variants. Its page file drops the language part: `exd/<sheet>_<start id>.exd`. The cache
must use the same name the game asks for, or the redirect never matches.

Rules:

- **Layout-compatible Chinese-only sheets (`ConvertRawPage` / `MergeFallbackRaw`)**: when target and
  raw EXH schemas share fixed size, string offsets, and row ranges, raw pages serve directly, with
  OpenCC script conversion and missing cells filled from fallback raw or live game rows.
- **Bilingual sheets (`BuildBilingualFromRaw`)**: short name slots (`Name`, `Singular`, `PlaceName`
  slot `0`, `Quest` slot `0`, and `ContentFinderCondition` slots `[1, 2]` — never slot `0`
  `ShortCode`) combine with live game English strings into `中文 (English)`. Descriptions stay
  Chinese only (`NativeUiPolicy.BilingualStringSlots`). `NativeSheetRule.Mode` enables bilingual
  mode only when an enabled owner component with `SupportsBilingualPage` has **Show English** on, so
  enabling only a description sub-component (`ItemDescriptions`, `StatusDescriptions`) stays Chinese.
  When slot filtering or column protection restricts a sheet, only slots allowed by both sets are
  bilingualized.
- **Row-filtered script pages (`FilterScriptRows` / `ScriptRowClassifier`)**: twelve shared script
  roots use row-level filtering: `quest/`, `story/`, `opening/`, `cut_scene/`, `warp/`, `raid/`,
  `transport/`, `custom/`, `content/`, `leve/`, `guild_order/`, and `shop/`. `ScriptRowClassifier`
  reads each row's column-0 script key and maps it to the 6-flag `ScriptRowFilter`:
  - `Dialogue` (default NPC speech and narration),
  - `Quest` (`_SEQ_`, `_TODO*`, `_DUMMYTODO_`, `_DAMMYTODO_`, `_DUNMMYTODO_`, `_SAYTODO_`),
  - `Selection` (`_Q1_`, `_A1_`, 2-digit `_Q00`/`_A01` tokens, `_CHOICE*`, `_YESNO*`, `_PROMPT_`,
    `*MENU`, `_CHECKBOX_`, `_CONFIRMINATION_`, contextual `_YES`/`_NO`, and Aetheryte menu tokens),
  - `BattleTalk` (`_BATTLETALK_`, `_QIB_`, `_DEAD`),
  - `ChatBubbles` (`_BALLOON_`), and
  - `Ui` (`_UI_` plus `QIB` gauge, screen-text, and ballista rows).

  When only a subset of a root's owner components is enabled, `NativeUiPolicy.ScriptRowFilterFor`
  computes a mask. `ExdPageBuilder.FilterScriptRows` (and `PatchFromRawStrings` on cross-patch
  layouts) translates only matching rows and keeps disallowed rows in live client bytes. Sheets with
  zero matching rows are skipped without writing files.
- **Choice-column row filtering (`FilterChoiceRows` / `RowFilterMode.ChoiceColumns`)**:
  `GoldSaucerTalk` stores NPC speech in slot 0 (`Message`) and optional selection choices in slots
  `1..10`. When only `Talk` or only `Selection` uses native pages, `FilterChoiceRows` (and
  `PatchFromRawStrings` with `RowFilterMode.ChoiceColumns`) checks slots `1..N`. Rows with any
  non-empty choice belong to `Selection`. Rows with text only in slot 0 belong to `Dialogue`.
  Matching rows translate all allowed string slots (including slot 0) by row ID.
- **NpcYell output-flag filtering (`FilterNpcYellRows` / `RowFilterMode.NpcYellOutput`)**:
  `NpcYell` mixes overhead chat bubbles and battle talk in one sheet. When only `BattleTalk` or only
  `ChatBubbles` uses native pages, `FilterNpcYellRows` (and `PatchFromRawStrings` with
  `RowFilterMode.NpcYellOutput`) reads the live `OutputType` byte at EXH column 4 via
  `ExhSchema.TryGetColumnOffset`. Bit `0x02` (`ShowBalloon`) maps to `ChatBubbles`, bit `0x04`
  (`ShowBattleTalk`) maps to `BattleTalk`, and rows carrying both flags (`0x07`) match either owner.
  If column 4 is missing or is not a byte, filtering fails closed.
- **FateEvent per-cell filtering (`FilterFateEventCells` / `RowFilterMode.FateEventWidget`)**:
  `FateEvent` stores eight text slots (`Text[0..7]`, EXH columns 56..63) paired with
  `EventParameters[0..7].WidgetType` (EXH byte columns 48..55). When only `Talk` or only `Selection`
  uses native pages, `FilterFateEventCells` (and `PatchFromRawStrings` with
  `RowFilterMode.FateEventWidget`) filters cell by cell. `WidgetType` 0 and 1 translate under `Talk`
  (`Dialogue`), while 2 and 3 translate under `Selection`. Non-matching cells keep live client
  bytes, and a schema mismatch fails closed.
- **Slot-filtered merges (`MergeSelectedSlots`) and `NativeProtection`**: when a sheet has protected
  internal columns or a subset of allowed string slots, `ExdPageBuilder.MergeSelectedSlots` starts
  from the live client's rows and fixed bytes and replaces only the allowed string slots with
  non-empty raw cells. `NativeProtection.Default` is enforced across `BuildRawPage`,
  `PatchFromRawStrings`, and `PrepareRawSheetFromSource` (including `Others` and `PageAllSheets`).
  Whole blocked sheets (`WebURL`, `TextCommandParam`, and `World`) are skipped so global URLs,
  English slash subcommands, and server names matched by plugins stay intact. Protected internal columns keep their live client bytes in
  `CustomTalk` (cols `2..32`, leaving display options `64` and `65` open), `Quest` (`1` and
  `50..149`), `WarpLogic` (`1` and `3..12`), and `TextCommand` (`5, 6, 8, 9`, so only `Description`
  col `7` translates). Asset paths, short codes, and internal tags are also protected in `Mount`
  (`18..20`), `ContentFinderCondition` (`0`), `Snipe` (`11..14`), `QTE` (`6..8`), `ChatBubbleType`
  (`2..4`), `LotteryExchangeShop` (`129`), `Perform` (`0`), `PerformGuideScore` (`0`), `Aetheryte`
  (`17`), `Hud` (`1..2`), `ConfigKey` (`0`), `ContentGauge` (`4`), `GroupPoseFrame` (`2`),
  `EventVfx` (`2`), `ClassJob` (`1, 30`), `MKDSupportJob` (`4`), and `MYCWarResultNotebook` (`8`).
- **Column-slot splitting (`SheetSlotGroup`)**: shared sheets that mix names and descriptions attach
  `SheetSlotGroup(NativeComponent, int[] Slots)` entries to `NativeSheetRule.SlotGroups`. When every
  slot-group owner is enabled, `AllowedStringSlots` stays null and reuses the fast full-sheet `z` or
  `b` pool bucket. When only a subset is enabled, `WithEffectiveRowFilter` unions the enabled owners'
  slots into `AllowedStringSlots`, and `MergeSelectedSlots` writes only those slots while keeping
  disallowed slots in live client bytes:
  - `Items` vs `ItemDescriptions`: `Item` (`[0, 1, 3]` vs `[2]`, bilingual `[0, 3]`), `Glasses`
    (`[0, 1, 3]` vs `[2]`), `DeepDungeonItem` and `DeepDungeonEquipment` (`[0, 1, 2]` vs `[3]`),
    `Orchestrion` (`[0]` vs `[1]`), and `TripleTriadCard` (`[0, 1]` vs `[2]`).
  - `StatusNames` vs `StatusDescriptions`: `Status` (`[0]` vs `[1]`, bilingual `[0]`).
  - `Actions` vs `ActionDescriptions`: 16 same-sheet action tables — 13 two-slot sheets (`[0]` vs
    `[1]`: `CraftAction`, `GeneralAction`, `BuddyAction`, `PetAction`, `CompanyAction`,
    `ExtraCommand`, `BaseParam`, `MKDTrait`, `ClassJobActionUICategory`, `DeepDungeonFloorEffectUI`,
    `MiniGameTurnBreakAction`, `MiniGameTurnBreakStatus`, and `DeepDungeon4GimmickEffectTransient`)
    and 3 four/five-slot sheets (`[0, 1, 2]` vs `[3]`: `MKDSupportJob` with slot `4` protected,
    `DeepDungeonDemiclone`, and `DeepDungeonMagicStone`).
  - `Duties` vs `DutyDescriptions`: `ContentRoulette` (`[0, 1, 2, 4]` vs `[3]`), plus `ContentsNote`,
    `DpsChallenge`, `AOZScore`, `ManeuversArmor`, and `IKDContentBonus` (`[0]` vs `[1]`).
    (`Achievement` is owned whole by `Achievements`.)
- **Dynamic future-patch sheet classification (`ClassifyDynamicSheet` / `ExpandDynamicSheets`)**:
  unlisted non-script sheets from newer FFXIV patches are classified dynamically by ordered
  prefix/pattern rules (checked only after `NativeProtection`, script roots, explicit `Rules`, and
  the `TerritoryType`/`ScenarioTree`/`World`/`TextCommand*` guard). `NativePageService.Prepare`
  expands dynamic sheets alongside scripts via `NativeUiPolicy.ExpandDynamicSheets`, and
  `PrepareExtraRawSheets` skips any sheet claimed by `RuleFor` or `ClassifyDynamicSheet` so `Others`
  never leaks sheets belonging to a disabled component.
- **Cross-patch sheets (`PatchFromRawStrings`)**: when a newer game client adds or shifts columns,
  rows match by row ID and string slot index while honoring all four `RowFilterMode` modes and
  `NativeProtection`. Subrow sheets (`Variant != 1`) keep safe fallback behavior.

The redirect points the game's file descriptor at the prepared page and calls the game's own
dispatcher, which parses the page and fills the Excel resource handle. The game's loose-file branch
reads the wide path at `FileInterface + 0x21` and writes the loaded size at `FileInterface + 8`, so
`FileInterface` must point at a buffer of the caller's. Pointing it at the descriptor's own
`FilePath` (that is, `FilePath - 0x21`) puts the size write on the resource handle at `+0x50`: its
pointer loses its top byte to the file size, and the game's completion call crashes the file
thread. That happened three times before the layout changed. The descriptor is put back afterwards,
all three fields, so a later read of the same descriptor starts from the game's own mode and path.
The descriptor belongs to the game's file thread and outlives the call, so a stack pointer must
never stay in it, and neither must a loose-file mode. A read that already asks for a loose file
keeps its owner: the page redirect does not serve on top of it.

## Upstream manifest

`.github/workflows/data.yml` checks `thewakingsands/ixion` releases daily and publishes `manifest.json`
to Sinophone's `data` release (`cnVersion`, `cnUrl`, `tcVersion`, `tcUrl`). `NativeRawDataStore` reads
that manifest first (falling back to the ixion releases API if unavailable).

```sh
gh workflow run data.yml
```

## Every-sheet override

`PageAllSheets` (**Replace every sheet**, moved to the developer **Testing → Native page** sub-tab)
overrides all per-surface settings and serves the raw page for **every** compatible sheet the game
has, filling missing rows and empty cells from the live game page so new windows stay readable.
Enabling the `Others` component in the **Components** tab achieves equivalent coverage of remaining
localized sheets without enabling the developer override. A sheet whose raw EXH does not match the
game's EXH is skipped, because a page with another layout is worse than English. Because other
plugins read these pages too, `PageAllSheets` is off by default in release builds. It belongs in
the cache key, so switching it rebuilds the cache.

## Cache and restart

Native pages must be ready before the game asks for them. The plugin prepares the cache while the
game is running, and startup reads prepared files via the persistent `GameFileRedirectHook` and
lock-free `GameFileRedirectResolver`.

The cache key covers the game data version, variant, raw source version (and fallback raw version),
page format, conversion, client language, and the enabled component set (including allowed-slot
masks when a rule restricts string slots). Prepared `.exd` files live in a shared per-environment
pool (`NativePagePool` under `native/pages/p_<hash>/`, indexed by `pool.json`), with lightweight
route manifests in `configs/`. `NativePagePool.BucketFor` assigns each build a deterministic,
collision-free bucket directory:

- `z` for all-row, all-slot Chinese-only pages.
- `b` for all-row, all-slot bilingual pages using the sheet's default bilingual slots.
- `f_<hex>` for row-filtered Chinese-only pages with all string slots allowed.
- `m_<z|b>_r<rowHex>_s<slotMask>` (plus `_b<biMask>` for custom bilingual slot sets, or a SHA-256
  fallback `m_<z|b>_h<20hex>` if the name exceeds 32 characters) whenever slot filtering,
  row-filtered bilingual mode, or custom bilingual slot sets apply.

This keeps slot-filtered and bilingual builds from colliding in `b` or `z`. Switching components or
toggling **Use native pages** stages pending changes behind **Apply game pages** (shown only when
pending changes exist, and hidden again if reverted back). Clicking **Apply game pages** reuses
already-built sheets from the pool, builds only newly enabled sheets, swaps active routes
atomically, flushes affected unpinned lazy-loaded (`RingBuffer`) EXD sheet caches via
`ExdCacheReloader`, and raises `RoutesApplied` so plugin-managed handlers refresh. Startup-loaded
`HashTable` sheets (`Addon`, `Action`, `ENpcResident`, `PlaceName`, `Quest`, etc.) still require a
game restart (`ExdModule::ChangeLanguage` crashes mid-world; see
[docs/clientstructs.md](clientstructs.md)). Pressing **Rebuild cache** explicitly clears and
rebuilds the active environment pool.

The product cache is in `NativePageService` under `native/pages`. The development probe uses a
separate directory under `native/probe`, so a probe never changes a user's display.

## Phase A scope

Historical prototype design (superseded by direct ixion SqPack loading):

- `Sinophone.Native` library with EXH/EXD reader and builder, raw page converters, bilingual
  combines, cross-patch patching, and shared page cache pool.
- Tests for every parser, builder, cache rule, and fail-open path.
- A development probe in the **Testing** tab (`NativePageProbe`) that builds pages for one chosen
  sheet from live game data and the installed ixion SqPack, logs `.exd` reads, and serves probe pages.

## Using the probe

In the **Testing** tab, open **Native page**, enter `DefaultTalk`, and press **Build pages**.
`NativePageProbe` reads the live `exd/DefaultTalk.exh`, loads the installed `ixion` SqPack under
`<plugin-config>/native/raw/<cn|tc>/sqpack`, patches the pages via `ExdPageBuilder.PatchFromRawStrings`,
and writes them under `<plugin-config>/native/probe`. Turn on **Serve the built pages** and restart
the game. The read log shows the `.exd` paths the game asks for.

The probe is a development path. It does not touch product settings, and it serves only files under
its own folder. Turning the plugin off drops the hook; the probe cache stays until **Clear probe pages** is pressed.

## Product alpha: phases B to E

The probe path grew into the product path on the same branch. The pack and DataPrep details below
are historical; the current pipeline reads the ixion raw EXD archive directly.

- `NativePageService` prepares the enabled sheets from the installed raw source and the live target
  EXH/EXD, writes a cache keyed by game version, variant, raw source version, conversion, client
  language, and the enabled rules, then serves the pages through the game file reader.
- `NativeUiPolicy` maps 38 `NativeComponent` page owners (inside 41 total `TranslationSurface` components across 3 categories and 10 expandable groups; 16 top-level rows):
  6 standalone leaves (`Talk`, `Subtitles`, `ChatBubbles`, `BattleTalk`, `Selection`, `Others`) plus
  `Quests` (`Quests`, `QuestDetails`, `CodexAndNotes`, `OverworldActivities`),
  `Names` (`Names`, `Interactables`, `MinionsAndPets`, `CollectibleNames`),
  `Items` (`Items` [window-scoped, superseded by `OtherItemNames`], `OtherItemNames`, `ItemDescriptions`, `ItemCategories`, `Shops`, `CraftingLogs`),
  `Actions` (`Actions`, `ActionDescriptions`, `ActionExtraSystems`),
  `Statuses` (`StatusNames`, `StatusDescriptions`),
  `Map` (`Map`, `MapExtras`, `Voyages`),
  `Menus` (`Menus` [window-scoped, superseded by `OtherMenus`], `OtherMenus`, `Guides`),
  `Duties` (`Duties`, `DutyDescriptions`, `DutyExtraDetails`, `Achievements`),
  `ChatLog` (`ChatLog` [window-scoped, superseded by `CombatAndLinkedChatLog`], `CombatAndLinkedChatLog`), and
  `Social` (`Social`, `Housing`, `Portraits`, `GoldSaucer`).
  Each component can be enabled separately, unlisted future-patch sheets are routed automatically via `ClassifyDynamicSheet`, and dead blocked sheets (`WebURL`, `TextCommandParam`) are omitted from `RuleList`. See [component-coverage.md](component-coverage.md) for the complete user-facing coverage reference.
- Short names use `NativePageTextMode.Bilingual`, which writes `中文 (English)` with the game's own
  original bytes (matching Compatible native **Show English** parity across `Quest`, `ENpcResident`/`BNpcName`/`SnipeTalkName`, `EObjName`/`Treasure`, `Item`/`EventItem`/`McGuffinUIData`, `Action`/`Trait`/`ClassJob` + sub-action sheets, `Status`, `PlaceName`/`Aetheryte`/`HousingAethernet`/`Town`/`Weather`/`GatheringPointName`, and `ContentFinderCondition`/`ContentRoulette`/`DeepDungeon`). A masked name stays masked.
- `Addon` belongs to `OtherMenus` only, so turning `Selection` to Full native with `OtherMenus` off
  does not leak the entire game HUD into Chinese. `SelectionDialogHandler`'s native-page fallback covers
  `Addon`-backed prompts when `OtherMenus` is off. `CustomTalk` belongs to `Selection` only and protects
  its internal script-ID and opcode columns (`2..32`) while keeping `MainOption` (`64`) and
  `SubOption` (`65`) translatable.
- Static sheet ownership aligns each sheet with its in-game surface and `docs/sheet-compatibility.md`:
  - Row/cell-filtered shared sheets: `NpcYell` (`BattleTalk`, `ChatBubbles` via `NpcYellOutput`),
    `FateEvent` (`Talk`, `Selection` via `FateEventWidget`), and `GoldSaucerTalk` (`Talk`,
    `Selection` via `ChoiceColumns`).
  - Reassigned and split sheets: `CompleteJournal`/`CompleteJournalCategory` stay on `Quests` (Tier-1/2 sensitive per `sheet-compatibility.md`); `InstanceContentTextData`/`MassivePcContentTextData`/`PublicContentTextData` stay exclusively on `BattleTalk`; `WKSText` stays exclusively on `Talk`; Tier-3 lore/codex/catalog/attribute/map-extra/field-op sheets live in `CodexAndNotes`, `ItemCategories`, `ActionExtraSystems`, `MapExtras`, and `DutyExtraDetails`; `FishParameter` lives in `CraftingLogs` with Dawntrail lure cols `1..3` protected in `NativeProtection`; `CharaMakeName`/`CharaMakeType` live in `OtherMenus`; `EmjVoiceNpc`/`MinionRules`/`MinionStage`/`XBMPet` live in `GoldSaucer`; `DawnMemberUIParam`/`IKDRoute`/`WKSPlanetSelect` live in `DutyExtraDetails`; plugin-matched `GcArmyExpedition`, `GoldSaucerTextData`, and `TripleTriadRule` fall to `Others`.
  - Cross-system guides and tutorials (`Description*`, `HowTo*`, `Guide*`, `MultipleHelp*`,
    `ContentsTutorial*`, `EventTutorial*`) live in `Guides` (inside `GroupMenus`) so `Story-focused`
    does not leak guides and `Plugin-safe` can safely page them while keeping `OtherMenus` (`Addon`,
    `Lobby`, `TextCommand`) English.
  - Promoted from `Others`: `EventPathMove` and `OpenContentCandidateName` (`Selection`), `Snipe`
    (`OverworldActivities`, VFX cols `11..14` protected), `EventSituationIconTooltip` (`MapExtras`),
    `HousingAethernet` (`Map`), `AnimaWeapon5Param` and `AnimaWeapon5PatternGroup` (`CraftingLogs`),
    and `KTGTypeWordTextData` (`GoldSaucer`).
  - Removed internal-ID-only `TerritoryType` and `ScenarioTree` and `NativeProtection`-blocked
    `WebURL` and `TextCommandParam` from `NativeUiPolicy.RuleList`. `PlaceName` bilingual slots are `[0]`.
- Existing handlers check `NativeUiPolicy.Claims`. When a native page is serving, compatible-native
  handlers stop so one line is never written twice (except the explicit `NativePage` fallbacks
  below when `PageAllSheets` is off). A missing raw source or a failed preparation leaves
  `NativeUiRuntime.Serving` false and the old handler keeps working.
- The **Components** section has the game-pages bar (master switch, **Apply game pages** when pending, **Rebuild cache**, **Clear prepared pages**, status)
  and the per-surface mode and **Show English** table; the **Testing** section has the
  `Replace every sheet` override; the **Data** section holds the raw EXD source downloads and
  technical paths.
- Textual macros are converted through `NativeMacroText` and Lumina. The checked-in CN samples and
  real `DefaultTalk` macro rows encode and validate.
- Mixed script roots use row-level filtering (`FilterScriptRows` / `ScriptRowClassifier`
  with the 6-flag `ScriptRowFilter`): `quest/`, `story/`, and `opening/` (`Talk`, `QuestDetails`
  for `_SEQ_`/`_TODO_` `ScriptRowFilter.Quest` rows, `Selection`, `BattleTalk`, `ChatBubbles`);
  `cut_scene/` (`Talk`, `Subtitles`, `Selection`);
  `warp/`, `raid/`, `content/`, `leve/`, and `guild_order/` (`Talk`, `Selection`); `custom/`
  (`Selection`, `OtherMenus` — `Talk` excluded so automation menu rows stay English); and `shop/`
  (`Selection`, `Shops`). `dungeon/` follows `Talk` and `Subtitles` (not `Duties`). `system/` and
  `transport/` (`ChocoboTaxiStand` and `Aetheryte*`) follow `Selection`. Two couplings are inherent to FFXIV's files: `cut_scene/VoiceMan_*` dialogue
  rows feed both `Talk` and `TalkSubtitle`, and `quest/` `SYSTEM` YesNo prompts share keys with
  Talk narration. The first string column of script pages is the text key and is always kept from
  the live game; only the remaining text columns are written.
- When `PageAllSheets` is off, three handlers keep lightweight `NativePage` fallbacks so lines from
  disabled co-owner sheets stay translated:
  - **`TalkHandler` (`Talk` and `TalkSubtitle`)**: checks `NeedsNativePageFallback`
    (`NativePageFallbackText.NeedsFallback`), which detects kana, non-Han letters, and mixed Han +
    non-CJK prose (catching untranslated English lines that hold a paged Han `<Sheet(...)/>` name
    while ignoring bilingual `中文 (English)` annotations, acronyms, tech tokens, and embedded proper
    names). Untranslated `Talk` and `TalkSubtitle` lines fall back to `TranslationStore` without
    registering in `ChatLogRestorer`. `Talk` also updates `AtkValue[1]` for speaker names even when
    the body is already Chinese; `TalkSubtitle` skips line wrapping and speaker names.
  - **`SelectionDialogHandler`**: stays active across all six selection dialogs (`SelectYesno`,
    `DifficultySelectYesNo`, `SelectString`, `SelectIconString`, `SelectOk`,
    `CutSceneSelectString`). It skips nodes that are already Chinese and translates untranslated
    `Addon` prompts (when `Menus` is off), `EventHandlerSelector` shop/map/duty items (when
    co-owners are off), and `quest/` `SYSTEM` YesNo prompts (when `Talk` is off) via its normal
    `PreDraw`/`PostDraw` swap-and-restore path.
  - **`BattleTalkHandler`**: stays active to translate and format speaker names via
    `TalkHandler.ResolveSpeakerName` (even when native pages already translated the body) and falls
    back to `TranslationStore` (without `ChatLogRestorer`) when the body text still triggers
    `NativePageFallbackText.NeedsFallback`.
- Gubal is detected and native pages stay off, so two `.exd` redirects do not fight.

The alpha still has deliberate gaps:

- Quest and story script pages (`_SEQ_`/`_TODO_` rows) belong to `QuestDetails`
  (`Journal & objectives`), while `Quests` owns quest titles and journal headers, and guide sheets
  such as `Description` belong to `Menus`. The in-game journal panels still need a check.
- The data workflow publishes the ixion manifest on the `data` release. `NativeRawDataStore`
  downloads the CN/TC archives into `native/raw`; the **Data** section also has a download button.
  There is no native pack.
- The page cache is prepared ahead of time; clicking **Apply game pages** flushes unpinned lazy-loaded `RingBuffer` sheets live, while startup-loaded `HashTable` sheets still need a restart.
- ULD/layout work is not done. A long Chinese line can overflow a window laid out for English.
- A sheet absent from the CN/TC dump or a macro the converter does not know stays English.

The old `--native` DataPrep command is historical. The tool was removed with the CSV pipeline; the
plugin now downloads the ixion raw EXD archive and reads it directly.

## Raw EXD source

The plugin downloads the exact CN/TC Excel SqPack archives published by `thewakingsands/ixion`
(`sdo-*.zip` for CN, `userjoy-*.zip` for TC). These archives hold the real `0a0000` SqPack binary
EXH/EXD pages and serve all three translation paths: overlay (`TranslationStore`), compatible native
(`NativeSurfaceLookup`), and Full Native game pages (`NativePageService`).

Rules:

- When target and source EXH share fixed row size, string-column layout, and row ranges, raw pages
  serve through `ConvertRawPage` / `MergeFallbackRaw`, or `BuildBilingualFromRaw` for bilingual short
  name sheets.
- When a newer client changes a sheet schema, `PatchFromRawStrings` falls back to row-by-row patching
  on matching string slots instead of leaving the sheet English.
- On start, the plugin checks `manifest.json` on the `data` release (with `thewakingsands/ixion`
  releases API fallback). A newer asset starts a background download. Installed data is used
  immediately on startup while updates download in the background.

## Variant fallback

The General section's **Use fallback variant** setting also applies across the unified ixion pipeline. When it is on:

1. `NativeRawDataStore` downloads both the selected variant's and the opposite variant's ixion archives.
2. On raw page preparation, `NativePageService` fills empty or untranslated (`NativeTextScript.IsProbablyUntranslated`)
   cells from the fallback raw page converted to the target script with `NativeTextScript.ConvertLiterals`
   without altering SeString macros. On schema-mismatched sheets, `PatchFromRawStrings` applies the same
   primary -> converted fallback merge cell by cell.
3. For overlay and script lookups, `RawExdTranslationLoader.LoadFromDirectories` indexes both primary and fallback archives into `TranslationStore` so fallback fills missing keys.

The selected variant's own text always wins, and a cell that already holds Han text is left alone.
The page cache key includes the fallback setting and the fallback raw version, so changing either
rebuilds the cache.

## Display profiles

The **Components** section provides 4 quick presets (**Plugin-safe (Hybrid)**,
**Story-focused (Plugin-safe)**, **Full Chinese**, **Overlay only (No font mod)**), a link to
[component-coverage.md](component-coverage.md), and organizes all 41 components into three
categories (**Story & Dialogue**, **Names & World**, **UI & Systems**) with 10 expandable groups
(**Quests & Journal**, **Names & Entities**, **Items & Shops**, **Actions**, **Statuses & Buffs**,
**Map & Voyages**, **Menus & Guides**, **Duties & Contents**, **Chat Log**, and **Social & Lifestyle**) across the
same 16 top-level rows. **Plugin-safe (Hybrid)** uses `InGameText` for all 23 compatible-native
surfaces, enables `NativePage` for the 13 Tier-3 plugin-safe page-only components (`CodexAndNotes`,
`OverworldActivities`, `ItemCategories`, `CraftingLogs`, `ActionExtraSystems`, `MapExtras`,
`Guides`, `DutyExtraDetails`, `Achievements`, `Social`, `Housing`, `Portraits`, `GoldSaucer`), and keeps the 5
Tier-1/2 sensitive page-only components (`OtherItemNames`, `Voyages`, `OtherMenus`, `CombatAndLinkedChatLog`, `Others`) off.
**Story-focused (Plugin-safe)** (`StoryOnly`) uses `NativePage` for 6 story-critical components
(`Talk`, `Subtitle`, `ChatBubbles`, `BattleTalk`, `CodexAndNotes`, `OverworldActivities`) and
`InGameText` for 14 core world/gameplay surfaces (`Selection`, `Quests`, `QuestDetails`,
`Nameplates`, `Interactables`, `Items`, `ItemDescriptions`, `Actions`, `ActionDescriptions`,
`StatusNames`, `StatusDescriptions`, `Map`, `Duties`, `DutyDescriptions`).
Each category and group has a bulk mode combo, and each leaf row has its own mode selector (`Off`,
`Full native (replaces data)`, `Compatible native (plugin-safe)`, `Overlay`, or disabled
`Covered by full native` when superseded by its Full native sibling). **Show English** toggles appear
on Talk speaker names, `Items`, and the 8 bilingual-page surfaces (`Quests`, `Nameplates`,
`Interactables`, `OtherItemNames`, `Actions`, `StatusNames`, `Map`, and `Duties`), including collapsed
group headers. **Replace every sheet** (`PageAllSheets`) is available in the developer
**Testing → Native page** sub-tab. Legacy `Auto`, `StoryPages`, and `PageSensitiveSheets` fields remain
in `Configuration` for version-5 migration compatibility, and version 9 migrates saved v8 settings
losslessly into the 8 newly split components without silently turning `NativeUiEnabled` on.

`NativeUiPolicy.ModeFor` is the runtime decision, and the page service asks `PageRequested` before
preparing a rule. When `PageAllSheets` is on, it overrides every per-surface mode. Pending game-page
edits show **Apply game pages** and a notice when settings switch a surface into or out of game
pages, while startup-loaded `HashTable` sheets still note that a restart refreshes cached sheets. The first-run window
applies one of the four presets; `/sinophone setup` and the General-section button reopen it.

## Phase A gate (historical)

This gate belonged to the pre-ixion pack path. The pack and DataPrep steps below no longer exist.

- Every test passes.
- A pack built from the fixture CSV has the expected sheet, columns, rows, and gap counts.
- A synthetic EXD page round-trips unchanged when no cell changes.
- A patched page keeps every non-string byte and every protected cell.
- A malformed page, a bad pack, and a wrong sheet all leave the original page.
- In game, the probe builds the `DefaultTalk` pages from the live target EXH/EXD, the read log
  shows the game reading `.exd` files, and the served page draws Chinese after a restart. If the
  file hook cannot serve a page, the result is recorded and Phase B stops at the probe; the
  row-id handler path is still useful. The complete in-game checklist is in
  [release-1.0-checklist.md](release-1.0-checklist.md) and issue #288.

## Phase B outline

A review of the native page path, its Gubal comparison, and the pack-level coverage report is in
[docs/native-page-review.md](native-page-review.md).

The product path above implements the native page part of Phase B:

- Row-id lookup is in `NativeSheetIndex`; the native page path uses it through the pack.
- The textual macro encoder is `NativeMacroText` plus `LuminaMacroEncoder`.
- The product cache, prepare-and-restart flow, and component settings are in `NativePageService`,
  `ConfigWindow.Components.cs`, and `ConfigWindow.NativeUi.cs`.
- Story sheets are in the alpha preset. Journal and objective text stay out because they have no
  sheet page.

The remaining handler-by-id work is for the overlay mode. It can reuse `NativeSheetIndex` without
touching the native page path.

## File map

```
src/Sinophone.Native/
  NativeProtection.cs        sheets and columns the builder never writes
  NativeSeString.cs          payload length validation
  NativeSheetCatalog.cs      script roots and script sheet recognition
  ScriptRowFilter.cs         row-level script key classification and filter buckets
  NativeTextScript.cs        Han script detection and OpenCC literal conversion
  ExhSchema.cs               EXH reader
  ExdFile.cs                 EXD reader/builder
  ExdRowReader.cs            shared binary EXD string-pool cell readers and span helpers
  ExdPageBuilder.cs          patch, combine bilingual, and convert EXD pages (+ .Filtering.cs, .Conversion.cs)
  NativePageCache.cs         cache key, read, write, clear
  NativePagePool.cs          content-addressed pool and route manifests
src/Sinophone/Data/
  SeStringTextConverter.cs   binary SeString -> store text and Addon macros
  RawExdTranslationLoader.cs builds TranslationArtifact from raw EXD SqPack
src/Sinophone/NativeUi/
  NativeComponent.cs         NativeComponent enum
  NativeUiPolicy.cs          component groups, sheet rules, runtime claim (+ .Rules.cs, .Dynamic.cs)
  NativeRawDataStore.cs      downloads and opens ixion CN/TC SqPacks
  NativeRawPageSource.cs     reads sheets and string tables from raw SqPacks
  NativeSurfaceLookup.cs     compatible native lookup maps (+ .Building.cs, .Status.cs, ActionDescriptionEvaluator.cs, SeStringCompact.cs)
  RawLookupHelpers.cs        shared raw-sheet lookup, fallback, and cell decoding helpers
  ExcelSheetReader.cs        shared Lumina sheet reader helpers
  NativePageService.cs       prepare, cache, serve, staged Apply, status (+ .Preparation.cs, .Serving.cs)
  NativePageApplyState.cs    staged-apply state machine for pending page edits
  GameFileRedirectHook.cs    persistent game file reader redirect
  GameFileRedirectResolver.cs lock-free atomically swapped route table
  ExdCacheFlushPolicy.cs     RingBuffer vs HashTable EXD cache flush rules
  ExdCacheReloader.cs        framework-thread RingBuffer EXD cache reloader
src/Sinophone/UI/ConfigWindow.NativeUi.cs      game-pages controls and details
src/Sinophone/Diagnostics/NativePageProbe.cs   dev-only build and serve probe
src/Sinophone/Diagnostics/ExdCacheProbe.cs     read-only EXD & font cache probe
tests/Sinophone.Tests/Native/ & NativeUi/      tests
```

A prepared page can crash the client during startup, before any handler runs: the game loads every
sheet at boot and sizes its page row resolver from its own EXH. So `NativeRawPageSource.CarriesExpectedRows`
checks that every row in a raw page falls within the range the live EXH promises (`[StartId,
StartId + RowCount)`), accepting sparse sheets (such as `Addon` and `NpcYell`) whose row count is
below `RowCount`, and a sheet is served whole or not at all. When a check like that changes, bump
`NativePageService.FormatVersion`; the key changes, the early hook finds no cache, and the game
reads its own pages instead of a set the new rules would no longer write.

The CN/TC client trails the live game, so a raw page can leave a cell empty, lack a row the live
client has, or contain extra CN/TC-only rows. A window added after the CN/TC version then draws
nothing at all, because the game's lookup cannot find a row the page does not hold.
`PrepareEverySheet` and `PrepareRawRule` pass each raw page through `ExdPageBuilder.FillEmptyCells`
(or `ExdPageBuilder.MergeSelectedSlots` when `NativeProtection` or a rule restricts writable string
slots). Both iterate the live game's rows: they keep allowed non-empty Chinese cells byte for byte,
fill empty cells and missing rows from the live page, keep protected or disallowed columns in live
bytes, and drop rows absent from the live page. The output therefore matches the live game's exact
row set, including sparse sheets. Both paths log the rows and cells taken from the live page, per
sheet. The configuration sharing window came out blank this way before the fill.
