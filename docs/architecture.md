# Architecture

```
src/Sinophone/
  Plugin.cs               Entry point. Services, windows, /sinophone command, config wiring.
  Configuration.cs        Saved settings. Changing a field changes the config schema.
  PluginLog.cs            Log output filtered by the group switches in the settings window.
  LogCategory.cs          The log groups the settings window can turn on or off.
  Logging/
    SinophoneLogFile.cs   Dev-build session file; separate from Dalamud's log.
  Data/
    TranslationArtifact.cs  Artifact shape: Sheets[sheet][rowId][field] = string[]
    DialogueContext.cs      Optional runtime ids: sheet row + slot, or script text key.
    AddonParameterTemplateFactory.cs Builds the wildcard templates an Addon prompt matches.
    ChocoboTaxiService.cs   The four stand scripts and the speaker titles that pick one.
    CjkLineWrapper.cs       Wraps Chinese for the Talk box without a leading closing mark.
    PlayerConditionEvaluator.cs Evaluates a condition against player state.
    ScriptTextTemplate.cs   The live Lua value's wildcard template for one script key.
    StoreCacheKey.cs        The inputs an index cache entry depends on.
    UiTextStyle.cs          The foreground and glow keys a translated line carries.
    TranslationStore.cs     The lookup facade. Resolves by id first, then the client's text.
    TranslationStore.Loading.cs   Load, Parse, Build, and artifact reading.
    TranslationStore.Indexing.cs  Turns parsed artifacts and live sheet text into the indexes.
    TranslationStoreCache.cs      Reads and writes Sinophone.index.bin.
    DialogueTextIndex.cs    Exact dialogue text, sheet keys, speaker aliases, branch-collapsed keys.
    ScriptIndex.cs          Script keys, sheet rows, cutscene scenes, and shared-key candidates.
    AddonIndex.cs           Addon labels and prompt templates with runtime values.
    NameIndex.cs            Names by text and by sheet row, matched without case.
    KanaText.cs             Prefers a localised row over one the dumps left in Japanese.
    IndexCacheFormat.cs     The primitives each index writes into the cache.
    SheetExtraction.cs      English sheet text read in slices; parsed artifacts awaiting indexing.
    SeStringTextConverter.cs Converts binary SqPack SeStrings to store text and Addon macros.
    RawExdTranslationLoader.cs Builds TranslationArtifacts directly from ixion raw EXD archives.
    SheetCatalog.cs         Which game sheets to index and how to read each one.
    MacroNormalizer.cs      Text cleanup for matching and for display.
    ConditionalText.cs      Picks a branch when the CN/TC text carries <If> tags.
    SeStringVariants.cs     Splits a conditional SeString into one string per branch.
    GenderedPronouns.cs     Collapses gendered pronouns so a script line matches either branch.
    GenderedNouns.cs        Collapses nouns of address (lad/lass, sir/madam) for the same reason.
    TimeOfDayWords.cs       Collapses time-of-day words so a line matches the dump's other branch.
    WordNeutralizer.cs      Shared single-pass word-replacement and contraction-trimming helper.
    TextLanguageHelpers.cs  Shared client-language suffix, opposite-variant, and ASCII-digit helpers.
    ChineseConverter.cs     Optional simplified/traditional conversion, built from OpenCC.
                            Skips text that is already mostly in the target script.
  Fonts/
    FontPackFiles.cs      The 25 required game font files plus extra in-game and lobby files.
    FontPackCoverage.cs   Checks whether a pack's text tables are large enough for CJK glyphs.
    FontPackExtractor.cs  Copies those files out of a .ttmp2 pack (or an unpacked folder, which the
                          tests and the legacy migration use).
    FontPackStore.cs      Keeps the added packs under the plugin folder and lists them.
    FontPackDownload.cs   Downloads the Sinophone CJK pack and imports it with its license.
    FontRedirectRegistry.cs Append-only session registry + atomic active routes for FileThread-safe font hot-swapping.
    FontReloadPolicy.cs   Pure guard, pending-change, and deferred-removal rules for font hot-reload.
    FontReplacementService.cs Points the game's file reader at the selected pack (.Hooks.cs, .Reload.cs).
  Handlers/
    AddonLifecycleRegistration.cs Shared standard AddonLifecycle register/unregister helper.
    AddonTemplateEvaluator.cs Evaluates Addon parameter templates and nested Sheet macros.
    AddonTimeParser.cs    Parses English/Japanese date and clock strings for <Time> macros.
    AtkHash.cs            Zero-allocation FNV-1a hashing for ATK text nodes and component lists.
    AtkNodeHelpers.cs     Shared ATK visibility, player-parameter, button-subtree, and NativeCStringRing helpers.
    SeStringNodeText.cs   Shared SeString byte encoding, newline conversion, and clean plain-text decoding.
    TalkHandler.cs        Watches the Talk and TalkSubtitle addons. Reads text. Feeds the overlay.
    TalkTextPolicy.cs     Pure lookup, gating, speaker-name, scene-memory, and layout policy helpers for TalkHandler.
    TalkEventReader.cs    Reads the active event row and Lua text keys for Talk.
    EventYieldReader.cs   Hooks HandleEventYieldPacket to prioritize LuaTexts[yieldId] for Talk.
    InstanceContentTextClipTracker.cs Hooks InstanceContentTextClip.Publish to expose InstanceContentTextData and BNpcName row ids for battle talk and instanced subtitles.
    NativeTextWriter.cs   Writes Chinese into a game text node for native text mode.
    AtkTextMeasure.cs     Measures a text node with a null-terminated UTF-8 string.
    ChatBubbleHandler.cs  Watches _MiniTalk. Translates yells and default balloons in place.
    BubbleGeometry.cs     The pure background-fit rule for a translated bubble.
    BubbleLayout.cs       Reads the bubble nodes and writes the fitted geometry back.
    RecentBubbleTexts.cs  The last Chinese yell lines, so the sync does not look them up.
    ChatLogRestorer.cs    Puts English back into the Story tab the game filled from Chinese.
    SelectionDialogHandler.cs Translates SelectYesno / DifficultySelectYesNo / SelectString / SelectIconString / SelectOk / CutSceneSelectString in place.
    SelectionLayoutPolicy.cs Pure role-based box sizing and FNV-1a node fingerprinting for selection dialogs.
    SelectionPromptText.cs  The dialog's lookup, template fill, date, and line fitting.
    NamePlateNameWriter.cs Translates the game's nameplates (NPCs, interactables, and summoned minions) through Dalamud's nameplate API.
    TargetHudHandler.cs   Translates _TargetInfo, _TargetInfoMainTarget, _TargetInfoTargetOfTarget, _FocusTargetInfo, and _EnemyList (NPCs, interactables, and summoned minions) in compatible native mode without mutating IGameObject.Name or EXD pages.
    TargetHudTextPolicy.cs Pure entity-to-surface gating, bilingual formatting, and dynamic affix-preserving HUD node matching rules.
    ItemNameHandler.cs    Watches the hovered item and MiragePrismPrismItemDetail. Translates item names (overlay or tooltip) and compatible-native item descriptions with TooltipVerticalReflow.
    ShopHandler.cs        Translates 10 vendor shop addons (Shop, InclusionShop, ShopExchangeCurrency, ShopExchangeItem, CollectablesShop, GrandCompanyExchange, FreeCompanyCreditShop, DisposalShop, LotteryExchangeShop, FittingShop), MiragePrismPrismBoxCrystallize, and NeedGreed in compatible native mode with mandatory PostDraw English restore and HQ \uE03C / Collectible \uE03D preservation.
    ShopTextPolicy.cs     Pure Items/Shops gating, PostDraw policy, HQ/Collectible/stack-suffix preservation, and SeString translation rules.
    ActionStatusHandler.cs Translates ActionDetail (including hotbar Companion/Mount/Ornament tooltips), ActionMenu, _CastBar, AOZNotebook, PvPCharacter (PvpProfile), and Tooltip (statuses, including mixed-mode status titles) in compatible native mode.
    PlaceNameHandler.cs   Translates AreaMap, _NaviMap, _LocationTitle*, _DTR, Teleport, TelepotTown, and map-marker / _NaviMap weather Tooltip in compatible native mode (with mandatory PostDraw English restore on TelepotTown and Teleport).
    MapTextPolicy.cs      Pure Map gating, PostDraw policy, coordinate/rank/level/icon affix preservation, and status-tooltip non-collision rules.
    QuestHandler.cs (+ QuestHandler.Addons.cs) Translates _ToDoList, Journal, JournalDetail (when hosted by Journal/GuildLeve), JournalAccept, JournalResult, ScenarioTree, and RecommendList in compatible native mode (with PostDraw English restore on JournalResult and JournalAccept).
    QuestTextPolicy.cs    Pure gating, bilingual quest title formatting, _ToDoList affix/counter preservation, and right-aligned fitting rules.
    JournalDetailHost.cs  Shared JournalDetail host-ownership resolver (AtkAddonControl.ChildAddons, HostId/ParentId, visible host) separating Duty/Raid Finder instances from Quest/Leve instances.
    DutyHandler.cs (+ DutyHandler.Addons.cs) Translates ContentsFinder, RaidFinder, Duty/Raid-hosted JournalDetail, ContentsFinderConfirm, ContentsFinderStatus, ContentsInfo, ContentsNote, LookingForGroup, and LookingForGroupDetail in compatible native mode (with mandatory PostDraw English restore on LookingForGroup and LookingForGroupDetail).
    DutyTextPolicy.cs     Pure gating, bilingual duty title formatting, affix/badge preservation, roulette reset-time normalization/substitution, and dynamic selected-description matching rules.
    CollectibleHandler.cs Translates MinionNoteBook, MountNoteBook, OrnamentNoteBook, TitleList, and CharacterTitle in compatible native mode using AgentMinionNoteBook / AgentMountNoteBook selection ids and dynamic text-node discovery.
    CollectibleTextPolicy.cs Pure MinionsAndPets / CollectibleNames gating, title bracket preservation, and SeString translation rules.
    MenuChromeHandler.cs  Translates static chrome labels on the curated 14-addon allowlist (Character, CharacterStatus, CharacterInspect, CharacterClass, CharacterRepute, ConfigSystem, ConfigCharacter, ConfigKeybind, SystemMenu, _MainCommand, MainMenuSmall, _HudLayoutScreen, _HudLayoutWindow, Currency) while skipping editable inputs, active keybind recording, buddy examine, and player/FC/stat values.
    MenuChromeTextPolicy.cs Pure allowlist, Menus / CollectibleNames gating, and player/FC/world/numeric-stat exclusion rules.
    ChatLogPanelHandler.cs Translates display-side AddonChatLogPanel.ChatText lines (ChatLogPanel_0..3) using FNV-1a hash-gated persistent swaps without mutating RaptureLogModule or IChatGui.ChatMessage and without PostDraw restore.
    ChatLogTextPolicy.cs  Pure ChatLog gating, player/GM/echo XivChatType exclusion, and timestamp-prefix splitting rules.
    ChatLogTranslationCache.cs Bounded thread-safe ring buffer of English->Chinese chat lines plus short pending LogMessageId correlation queue.
    ChatLogLineRewriter.cs Pure binary SeString line-buffer rewriter preserving timestamps, outer formatting, and separators while skipping any MacroCode.Link line untouched.
    DrawNodeSwapper.cs (+ .Fitting.cs, .Traversal.cs) Shared PreDraw/PostDraw byte-buffer swapper with cached fit metrics, AddonAddress guard, stale node pruning, shared ATK tree walker, and TextFitter column truncation; restores original English on PostDraw or hide/close/disable/dispose.
    TooltipVerticalReflow.cs Shared vertical reflow controller for ActionDetail, ItemDetail, and MiragePrismPrismItemDetail backed by ActionDetailLayoutPolicy.
    TextFitter.cs         Binary-search text truncation helper for fixed-width column labels.
    NativePageFallbackText.cs Detects untranslated text in NativePage mode, including mixed Han and non-CJK prose.
    HookGuard.cs          Runs a hook callback so a throw does not reach the game's frame.
  Localization/
    InterfaceLanguageResolver.cs Maps Dalamud's UI language code to the four settings languages.
    InterfaceText.cs      Resolves the settings language on each read.
    InterfaceStrings.cs   The settings-window string type. Every member is required.
    EnglishStrings.cs     English table.
    SimplifiedChineseStrings.cs   Simplified Chinese table.
    TraditionalChineseStrings.cs  Traditional Chinese table.
    JapaneseStrings.cs    Japanese table.
  Display/
    SurfaceModel.cs       Surface, group, mode, story-policy, preference, and decision types (including SupersededByPageSurface).
    SurfaceRegistry.cs    What each of the 41 surfaces (38 page-capable + 3 window-scoped superseded) and 10 groups supports.
    SurfaceCoverageCatalog.cs Declarative per-component coverage metadata (handlers, addons, sheets, Show English) for audits and doc sync.
    ComponentGroupUiState.cs Ephemeral expand/collapse state for expandable component groups.
    DisplayModeResolver.cs Picks Page, InGameText, Overlay, or Off (yielding superseded surfaces when their page sibling serves).
    ComponentPresets.cs   The four presets (including hybrid Plugin-safe), category- and group-level mode changes, supersede checks, and Show English gating.
    ComponentProfiles.cs  User-saved custom profile slots (Custom 1–4) and portable JSON export/import for migrating translation settings.
    QuickToggleState.cs   Session-only bitmask tracking compatible-native surfaces temporarily paused in English.
    QuickTogglePolicy.cs  Supported-addon catalog, eligibility rules, and window-state evaluation for quick-toggle buttons.
    SetupWizardState.cs   State machine for the 5-step setup wizard (language, font choice, source, preset, summary).
    ConfigurationMigration.cs Migrates v1–v8 configs forward to v9 (v5 surface preferences, v6 Talk ShowEnglish, v7/v8/v9 lossless splits).
  UI/
    UiTheme.cs            Shared colors, cards, alert banners, and sidebar navigation helpers.
    OverlayWindow.cs      The translation overlay.
    ItemNameWindow.cs     Small window above the cursor with the hovered item's Chinese name.
    QuickToggleAnchorLayout.cs Pure geometry helpers for viewport-local bounds conversion, corner anchoring, inside-flip, and occlusion checks.
    QuickToggleOverlay.cs Pooled WindowSystem pill buttons attached to supported compatible-native game windows.
    FirstRunWindow.cs     5-step setup wizard matching ConfigWindow, paired with NativeFontCheckPreview.
    NativeFontCheckPreview.cs Displays the live _TextGimmickHint FFXIV banner with Chinese text for game-font checks.
    SurfaceLabels.cs      Canonical localized labels for categories, groups, surfaces, and display modes.
    ConfigWindow.cs       Settings window: sidebar navigation shell, cards, General, and Appearance sections.
    ConfigWindow.GameFont.cs    Game font guide, pack selector, download, and import cards.
    ConfigWindow.DataAndLogs.cs Data, Logs, and Status tabs.
    ConfigWindow.Profiles.cs    Presets, custom profiles (Custom 1–4), import/export, and quick-toggle toolbar.
    ConfigWindow.Components.cs  Expandable component-group mode table and surface options.
    ConfigWindow.NativeUi.cs    Game-pages card (Components) and raw-source card (Data).
    ConfigWindow.Testing.cs     The dev-only testing view and its run controls.
    FontManager.cs        CJK font loading and font atlas rebuilds.
  NativeUi/
    NativePageService.cs  Prepares and serves page caches; owns the persistent file redirect and staged Apply (.Preparation.cs, .Serving.cs).
    NativePageApplyState.cs Staged-apply state machine for game-page edits before clicking Apply game pages.
    ExdCacheFlushPolicy.cs Pure rules selecting changed sheets and gating safe RingBuffer EXD flushes.
    ExdCacheReloader.cs   Clears unpinned RingBuffer EXD caches on the framework thread when routes change.
    NativeRawDataStore.cs Downloads and keeps the ixion raw source.
    NativeRawPageSource.cs Reads exact raw EXD pages and checks their layout.
    RawLookupHelpers.cs   Shared raw-sheet extraction, OpenCC fallback, clean cell-text decoding, and ExcelSheetReader Lumina helpers.
    SurfaceLookupSections.cs Demand-driven SurfaceLookupSections flags and per-section raw sheet map (with cross-surface dependencies).
    SurfaceLookupExtraction.cs Off-thread GetExcelSheet pre-warming and game-thread sliced row extraction into managed snapshots.
    NativeSurfaceLookup.cs Background-built lookup maps for compatible native handlers (.Building.cs, .Status.cs, ActionDescriptionEvaluator.cs, SeStringCompact.cs).
    QuestLookup.cs        Dynamic Quest/Leve/Journal* index and _ToDoList duty/Cosmic objectives (with QuestScriptCache.cs for bounded LRU on-demand quest/{dir}/{id} script loading).
    DutyLookup.cs         Dynamic ContentFinderCondition / Transient / ContentRoulette / ContentType / ContentUICategory / ContentsNote / DeepDungeon index.
    MapLookup.cs          Dynamic PlaceName / Aetheryte / HousingAethernet / Weather / ExVersion / FishingSpot / GatheringPointName / Town index.
    ShopLookup.cs         Dynamic 17-sheet shop title/category/welcome index plus Item/EventItem id and English lookups.
    CollectibleLookup.cs  Dynamic Companion / Mount / Ornament (plus Transient), Pet, MinionRace, MinionSkillType, Title, Race, Tribe, GuardianDeity, and OnlineStatus index.
    MenuLookup.cs         Dynamic static-only Addon, MainCommand, MainCommandCategory, ConfigKey, LogFilter, LogKind, ClassJob, BaseParam, and BeastTribe index (filtering out parameterized macro rows).
    ChatLogLookup.cs      Dynamic LogMessage (column 0) static ID/English index and strict literal-segment parameterized template resolver.
    WrappedTextNormalizer.cs Shared WordWrap line-break, intra-word dash, and soft-hyphen normalizer for EXD lookup keys.
    NativeComponent.cs    NativeComponent enum mapping 38 page-capable surfaces.
    NativeUiPolicy.cs     Page requests, runtime claims, sheet rules, and SheetSlotGroup column splits (.Rules.cs, .Dynamic.cs).
    GameFileRedirectHook.cs Persistent DoFileJob hook pointing the game's file reader at prepared pages.
    GameFileRedirectResolver.cs Lock-free atomically swapped route table read by GameFileRedirectHook.
```

Data flow, in order:

```
ixion SqPack (sdo / userjoy) --(NativeRawDataStore)--> local raw EXDs
raw EXDs + live client scripts --(RawExdTranslationLoader + SeStringTextConverter)--> TranslationArtifact
live game sheet row --(SheetCatalog)--> client-language text --(MacroNormalizer)--> dictionary key
Talk addon event --(TalkEventReader)--> event row id / Lua text key and row id --(TranslationStore)--> Chinese
Talk addon event --(TalkHandler)--> client-language text + name --(TranslationStore)--> Chinese (fallback)
Chinese --(ChineseConverter)--> converted Chinese, when the setting is on
converted Chinese --(OverlayWindow)--> screen
```

See [translation-workflow.md](translation-workflow.md) for sequence and flow diagrams of data loading, lookup fallbacks, and each surface handler.

### The indexes

`TranslationStore` is a facade over four indexes. Each one owns its collections, its lookup
methods, and the part of the cache that holds them, so a change to one kind of text has one file
to edit:

- `DialogueTextIndex` holds exact dialogue text. It also keeps the keys a sheet row added, the
  speaker alias each script line carries, and the keys with gender or time-of-day words collapsed.
- `ScriptIndex` holds everything keyed by a dump script key: the Chinese text, the paired English
  line, the sheet row a cutscene subtitle uses, the cutscene scene a `VOICEMAN` key names, the
  blank-gap templates, and the candidates for an English key several script lines share.
- `AddonIndex` holds the short `Addon`, `Error`, and `Lobby` labels and the prompt templates that match runtime values.
- `NameIndex` holds names by text and by sheet row, and matches without case.

`TranslationStore` keeps the id-first sheet row table (`_rowLookup`), UI text styles, the sheet
descriptors, and the display resolver. A new lookup collection belongs to one of the four indexes;
do not add another dictionary to the facade. `SheetExtraction`, `ExtractedRow`, and
`ParsedArtifacts` live in `SheetExtraction.cs`, because they are loading inputs rather than
lookup state.

Some dialogue has no Lumina row at all. It lives in the game's script sheets, which the ixion raw
EXD archive holds under `custom/`, `cut_scene/`, `quest/`, and the other script roots.
`RawExdTranslationLoader.LoadScriptSheets` scans every sheet that
`NativeSheetCatalog.IsScriptSheet` marks, pairs each localized row with the live client's script
EXD by its `TEXT_...` key (or row id), and writes a `Scripts` section into the artifact. Each entry
keeps the sheet name and the row id the game's `LuaTexts` map uses. The client's English line
travels in the artifact as the fallback key, not the only identity.

`quest/` also holds journal steps, objectives, and unused entries, which no Talk window shows.
The loader skips keys with `_SEQ_`, `_TODO_`, `_DUMMYTODO_`, `_SAYTODO_`, or `_QIB_TODO`.
`_SYSTEM_` keys and non-TODO `_QIB_` battle-talk rows are kept. It is the largest part of the
artifact.

### Id-first dialogue lookup

The game exposes ids for some dialogue. `TranslationStore.TryGetDialogue` accepts a
`DialogueContext` and tries them before the English text:

1. A script key and row id from the game's `LuaTexts` map. A matching row id proves
   the key is the live line, so no text comparison is needed and any client language
   works. Without a live row id, the store keeps the older English comparison.
2. A script sheet and row id, such as a cutscene subtitle matched against the live
   `VoiceMan` sheet. Row ids are the same in every language.
3. A sheet row id and field. A known slot wins; otherwise the store compares the
   client's text with that row's own slots. This is what separates two rows that share
   the same line.
4. The existing normalized text lookup, including the player-name and gendered
   pronoun fallbacks.

Every layer fails open. A missing event, a changed game structure, or an old artifact
falls through to text, so a surface without an id keeps the old behaviour.

For script lines, the game's `LuaTexts` value is matched against the live line with a
single wildcard only where the script marks a dynamic span, such as a player name or
Grand Company rank. The rest of the line still has to match exactly. This lets a line
resolve from the game's own key even when the dump stores the dynamic span as a blank.
The comparison is same-language, so it works on any client.

`TalkEventReader` reads `EventFramework` and the active handlers at Talk time.
The current target's `EventHandler` is the first choice, because the event state is
cleared when the Talk window opens and `Scene` is -1 for most handlers. If no handler
owns the target, the reader falls back to `EventState1`/`EventState2`, then to the old
scene filter. `TalkEventSurfaces` maps an event content id to a sheet row; currently
that is `DefaultTalk`, `GuildleveAssignmentTalk`, `CraftLeveTalk`, `GimmickTalk`,
`GimmickBill`, and `GoldSaucerTalk`. A row is used only when exactly one active handler
maps to one, so an ambiguous scene does not guess. Quest and custom talk lines get
candidate script keys from `LuaEventHandler.LuaTexts`. When `EventYieldReader` holds a fresh
yield from `PacketDispatcher.HandleEventYieldPacket` for that handler's event id and scene,
`TalkEventReader.ApplyYieldPriority` checks `LuaTexts[yieldId]` first and prepends the verified
key and row id ahead of value-matched candidates (failing open on any mismatch, stale TTL, or
pure-wildcard template). `DefaultTalk` row ids are packed
as `(content << 16) | entry`, so use `EventId.Id`, not `EntryId`; the other mapped sheets
use `EntryId` as their row id.

Display resolves Grand Company parameters 52, 53, and 54 against the player's
current company and rank. A line can contain one block per company, and only the
current company block should render.

A script key read from `LuaEventHandler.LuaTexts` is used only when the dump paired
that key with the same English line. The live Lua map can reuse a key for another
menu line, and the old code would then show the dump's unrelated Chinese. The
comparison also accepts the dump's wording when the live Lua value's own template
could have drawn it. The game marks the spans that vary, such as a gender branch, so
a word the branch lists do not know still matches. A template has to keep enough
fixed text to say which line it belongs to: a value that sits entirely inside one
conditional is a single wildcard and matches every other line, so it is not used.
The same check keeps such a value out of the live key candidates in the first place.
A template with no wildcard has to match exactly, so a reused key is still rejected.

Several script lines can share one English line. The dumps pair by text key, and a generic line such
as "You bastard!" appears in three scenes with three different Chinese texts, one of which names a
different NPC. A sheet row can share the same English line with script lines; the sheet text stays
as the fallback while the script candidates are kept for the identity steps. The text index never
answers a script key directly: `ScriptIndex` keeps the candidates in `_ambiguous` and narrows them
by the speaker name, the cutscene number, and the event
script hints. The hints come from a Lua handler key, the tracked quest ids in
`UIState.QuestTodoList`, a sibling option, or a fallback scan of every Lua handler when the active
filter finds no key. The speaker name is matched against the speaker token in the dump key, such as
`..._JULLUS` for "Jullus"; a two-part name is one token in the key (`..._GRAHATIA` for "G'raha
Tia"), so the whole name without its punctuation is matched as well as each word. The cutscene
number the game is playing is matched against the number in a `VOICEMAN` key:
`TEXT_VOICEMAN_06005_003840_THANCRED` is cutscene 6005. A key with no name and no cutscene, or
with more than one candidate left, stays unanswered and the line stays English. One exception:
when every remaining candidate belongs to the one cutscene that is playing, the first branch
answers. A cutscene can hold two versions of one line for different player progress, and the
addon exposes no flag for that choice. The id path is not affected: the game can still name the
exact script key, which always wins.

The cutscene number comes from the path in `PlayCutSceneTask.CutscenePath` (`cut_scene/060/
VoiceMan_06005` is scene 6005); a path with no number leaves the scene at 0, because the cutscene
row id is not a `VOICEMAN` number. The task is the one with
`EventSceneTaskType.PlayCutScene` under
`EventFramework.EventSceneModule.TaskManager.Tasks`. The task id is the cutscene row, which is not
the number a `VOICEMAN` key carries, so the path is what to read. It is read on the addon event
and travels in `DialogueContext.CutsceneId`; 0 means no cutscene, and every read failure leaves it at
0 so the lookup behaves as before. Each candidate keeps the dump keys that hold its Chinese
(`ScriptCandidate.Keys`), because a line used by two cutscenes needs both keys to be told apart.

A chocobokeep's greeting is a third case with the same shape. The question
(`..._CHOCOBOTAXI_01`) and the announcement for a stand that has just become usable
(`..._CHOCOBOTAXI_UNLOCK_01`) are one English line, so the text cannot pick one.
`UIState.IsChocoboTaxiStandUnlocked(EventId.Id)` can: a `ChocoboTaxiStand` handler's `EventId.Id` is
already the sheet row, and the bit is set once the stand is usable. The reader passes that state in
`DialogueContext.ChocoboTaxiStandUnlocked`, and the ambiguous step keeps the candidate whose key
carries `_UNLOCK` only for a locked stand. No stand handler, more than one stand, a row outside the
sheet, or a read failure leaves it null and the line stays English.

A line that holds only a sound, such as `<squeal> <squeal>`, is the last case. The dumps write the
sound as a lowercase word in angle brackets, and the game draws it as it stands, so `NormalizeKey`
keeps it. Several script lines can share that key with different Chinese, for example 嗷嗷嗷！ and
嗷嗷，嗷嗷。 A balloon has no speaker name and no id, so the candidates cannot be told apart, and
`MacroNormalizer.IsOnlySoundMarkers` answers with the first one: every candidate says the same
thing. Before this, the strip left an empty key, so those lines were skipped and never translated.

To add a surface, prefer a handler-specific reader and reuse `DialogueContext` rather
than adding a second lookup path. The **Testing** tab's `Talk probe` sub-tab logs the event
ids, scene data and Lua text pairs, so the mapping can be checked in game before it is
trusted. Do not read game memory on a per-frame path; these reads happen on addon
events only.

### Testing section

`Diagnostics/` holds a developer harness plus two probes. The section appears only when the build
defines `SINOPHONE_TESTING` and Dalamud loaded the plugin as a dev plugin.

- **Always compiled:** `HarnessCase`, `HarnessSettle`, `HarnessAssertions`, `HarnessMeasurement`,
  `HarnessLineTracker`, `HarnessRun`, `HarnessSession`, `HarnessReport`, `HarnessCatalog`,
  `HarnessBubbleTarget`, `HarnessBuild`, `ExdCacheProbe` pure helpers/report formatting, and
  `UI/HarnessTabState`. These carry no game types, so `Test.ps1` covers them against a Release
  build. Put every rule here, not in the draw code.
- **`SINOPHONE_TESTING` only:** `HarnessHost`, the surface drivers, `TalkHarnessSurface`,
  `ChatBubbleHarness`, `HarnessCapture`, `GlyphProbe`, and `ExdCacheProbe.CaptureLive`. A release
  DLL holds none of it.
- **Probes:** `NativeTextProbe` and `TalkContextProbe`, on their own sub-tabs.
- **Failure recording:** `FailureCase`, `FailureTrace`, and `FailureRecorder` are always compiled;
  only `Plugin.CreateFailureRecorder` is inside `SINOPHONE_TESTING`, so a release build never
  constructs one. The store and each handler take an optional `FailureTrace?` and record the
  layers they try. A null trace costs one null check, and a dev build writes one JSON file per
  unique case under `pluginConfigs/Sinophone/failures/`.

A run sends `HarnessCase` values through an `IHarnessDriver`, one per frame, and stops a case when
its text has not changed for `HarnessSettle.SettleFrames` samples. `HarnessAssertions` then turns
the measurement into findings. A new surface is one driver class.

### Overlay window

`OverlayWindow` is a Dalamud `Window`. Two Dalamud details are easy to get wrong:

- `AllowClickthrough` only controls whether the title bar's "Make clickthrough" option exists.
  `IsClickthrough` is the real state. Dalamud applies `NoInputs` only when `IsClickthrough` is true,
  so set both. While `LockOverlay` is off on a non-subtitle Talk overlay, `ShouldBeClickthrough`
  yields click-through so the user can drag the window.
- Dalamud re-applies a non-null `Window.Position` every frame. Setting it once keeps forcing it
  unless the plugin sets `Position = null`. The overlay snaps only on first show or while
  `LockOverlay` is on, and clears `Position` otherwise so a drag sticks.
- A conversation ends by hiding the Talk addon, not by closing it. `PostClose` alone leaves the
  last line on screen. `TalkHandler` hides the overlay on `PostHide` and `PreFinalize` too.
- The overlay shows the Chinese translation only. When a line has no translation and
  `HideWhenNoTranslation` is off, it falls back to the English line. It never shows both
  languages at once. Colors and opacity fall back to the global values unless the component's
  `...UseGlobalAppearance` switch is off; the Talk and subtitle windows share the Talk values.

### Settings window language

`Configuration.InterfaceLanguage` picks the settings-window language. `Auto`, the default, reads
`PluginInterface.UiLanguage`: Dalamud reports `zh` for Simplified Chinese, `tw` for Traditional
Chinese, `ja` for Japanese, and `en` for English. Any other code falls back to English. An explicit
setting wins over Dalamud's language.

Dalamud does not translate plugin UI, so the plugin carries four `InterfaceStrings` tables. Every
member is `required`, so a language that misses a line fails the build. `InterfaceText` resolves the
table on each read, so a change in Dalamud's settings or in the plugin's own takes effect on the
next frame without a reload. The tab labels carry stable `###` ids so changing the language does
not reset the selected tab.

The settings language is separate from `Configuration.Variant`, which picks the translation data.
Runtime text stays English: the data updater's progress, the font service's status, and command
output. That text is also what the log and chat show, and the game draws chat with its own font,
which has no CJK glyphs on the English client.

The default ImGui font merges Noto Sans CJK only when Dalamud's own UI language is Chinese.
`FontManager.EnsureUiFont` therefore builds a second handle at the default font size, from a system
Chinese font chosen by the settings language, and `ConfigWindow.Draw` pushes it while drawing.
English and Japanese use the default font, which already covers the game's own scripts.

### Configuration and migrations

`Configuration.Version` records the one-time migrations a config has had. On startup,
`ConfigurationMigration.Migrate` runs every pending step in order and saves the config:

| Version | Change |
| --- | --- |
| 2 | Selection dialogs stopped following `NativeTextMode` (upgraded during v5 migration). |
| 3 | A dev build turns every component on once (`EnableEveryComponent` loops `SurfaceRegistry.All`). |
| 4 | Subtitles got their own `SubtitleNativeTextMode`, seeded from `NativeTextMode` (upgraded during v5 migration). |
| 5 | Legacy per-surface booleans migrate via `JsonExtensionData` to `SurfacePreference` modes, `StoryPages`, and `PageSensitiveSheets` and are never written back. |
| 6 | `TalkSettings.ShowEnglish` defaults back to `true` unless the user chose Full Chinese with bilingual names off. |
| 7 | Lossless split into 22 components across 6 expandable groups while keeping all 16 existing JSON property names. `QuestDetailSettings` copies `QuestSettings.Mode` (with `QuestSettings.ShowEnglish = false`). `DutyDescriptionSettings` copies `DutySettings.Mode` (with `DutySettings.ShowEnglish = false`). `ItemDescriptionSettings` and `CollectibleNameSettings` become `NativePage` only when `ItemNameSettings` / `NameplateSettings` used `NativePage` (or `Auto` with `NativeUiEnabled`), else `Off`. `StatusNameSettings` copies `ActionSettings` (`Mode` and `ShowEnglish`) and `StatusDescriptionSettings` copies `ActionDescriptionSettings.Mode`. |
| 8 | Lossless split into 33 components across 9 expandable groups (16 top-level rows unchanged) to isolate Tier-1/2 plugin-sensitive sheets from Tier-3 safe components. `InteractableSettings` copies `NameplateSettings` (`Mode` and `ShowEnglish`); the 10 new page-only components (`OverworldActivitySettings`, `MinionAndPetSettings`, `ShopSettings`, `GuideSettings`, `CraftingLogSettings`, `VoyageSettings`, `AchievementSettings`, `HousingSettings`, `PortraitSettings`, `GoldSaucerSettings`) inherit `NativePage` only when their v7 parent resolved to page mode, else `Off`, without silently enabling `NativeUiEnabled`. |
| 9 | Lossless split into 41 components across 10 expandable groups (`ChatLog` promoted to a group; 16 top-level rows unchanged; 38 `NativeComponent` page owners). Monolithic `NativePage` ownership on `Items`, `Menus`, and `ChatLog` moves to page-only siblings (`OtherItemNames`, `OtherMenus`, `CombatAndLinkedChatLog`) using `SupersededByPageSurface` (copying `Items.ShowEnglish` to `OtherItemNames.ShowEnglish` and keeping `InGameText`/`Overlay`/`Off` modes intact). Five new Tier-3 page-only splits (`CodexAndNotes`, `ItemCategories`, `ActionExtraSystems`, `MapExtras`, `DutyExtraDetails`) inherit `NativePage` only when their v8 parent resolved to page mode, else `Off`. |

The font replacement's old single-path fields (`BuiltInFontEnabled`, `BuiltInFontPackPath`) are not
versioned. `FontReplacementService.MigrateLegacySelection` imports the `.ttmp2` (or adopts the old
`<plugin config>/fonts` folder) into an added pack and clears them on the first start that sees
them. **Reset All** clears `ActiveFontPack` but keeps the added packs and the interface language.

### Native text mode

The Components section provides 4 quick presets (**Plugin-safe (Hybrid)**,
**Story-focused (Plugin-safe)**, **Full Chinese**, **Overlay only (No font mod)**), a link to
[docs/component-coverage.md](component-coverage.md), and organizes all 41 surfaces into one
aligned 3-column table under three categories (**Story & Dialogue**, **Names & World**,
**UI & Systems**). Ten expandable `SurfaceGroup` rows (**Quests & Journal**,
**Names & Entities**, **Items & Shops**, **Actions**, **Statuses & Buffs**, **Map & Voyages**,
**Menus & Guides**, **Duties & Contents**, **Chat Log**, and **Social & Lifestyle**) sit alongside 6 standalone
leaf rows (keeping 16 top-level rows). Window-scoped Compatible native surfaces (`Items`, `Menus`,
`ChatLog`) set `SupportsPage = false` and `SupersededByPageSurface` to their Full native siblings
(`OtherItemNames`, `OtherMenus`, `CombatAndLinkedChatLog`); when the sibling uses Full native (or
`PageAllSheets` is on), the row displays **Covered by full native** and handlers/overlays yield
automatically. Each category and group has a bulk mode
combo (`ComponentPresets`), and each leaf row offers the modes from
`SurfaceDescriptor.AvailableModes()` (`Full native (replaces data)`,
`Compatible native (plugin-safe)`, `Overlay`, `Off`). **Show English** toggles appear on every
surface with `SupportsShowEnglish` (10 surfaces), including collapsed group headers; page-level bilingual EXD
output is gated independently by `SurfaceDescriptor.SupportsBilingualPage` (8 surfaces: `Quests`,
`Nameplates`, `Interactables`, `OtherItemNames`, `Actions`, `StatusNames`, `Map`, and `Duties`, while `Talk`
stays speaker name only). `SettingsSnapshot` captures `(Mode, ShowEnglish)` across
`SurfaceRegistry.All` and checks `SupportsPage` / `SupportsBilingualPage` before flagging `PageSettingsChanged`.

`ComponentGroupUiState` keeps the expand/collapse state for the 10 groups in memory (not saved in
`Configuration`):

- Groups in a mixed child state start expanded; uniform groups (all off or all in one mode) start
  collapsed.
- Picking an enabled mode on a parent group that was all off (or ending in a mixed state)
  auto-expands the group; setting the parent group to `Off` auto-collapses it.
- Clicking the FontAwesome chevron or group label always toggles expansion manually, even when all
  children are `Off`.
- Editing an individual child never auto-collapses its parent group.
- Applying a preset or category bulk change collapses groups that became all `Off`, expands groups
  that became mixed, and leaves uniformly enabled groups as they were.

Changing one leaf row does not change another. Prepared `.exd` files are stored in a shared
per-environment pool (`NativePagePool`), so toggling component modes reuses previously prepared
pages instead of rebuilding every sheet from scratch.
`TranslationSurface.Talk` mode `InGameText` writes into the Talk box; mode `Overlay` keeps the
plugin window. `TranslationSurface.Subtitle`
uses `NativePage`/`InGameText`/`Overlay` for `TalkSubtitle`. The first-run **Plugin-safe** preset
uses `InGameText` for all 24 compatible-native surfaces, enables `NativePage` for the 12 Tier-3
plugin-safe page-only components, and leaves the 5 Tier-1/2 sensitive page-only components `Off`;
**Story-focused** (`StoryOnly`) uses `NativePage` for 6 story-critical components (`Talk`,
`Subtitle`, `ChatBubbles`, `BattleTalk`, `CodexAndNotes`, `OverworldActivities`) and `InGameText`
for 14 core world/gameplay surfaces; **Full Chinese** selects `NativePage` for every page-capable
surface; and **Overlay only** uses the overlay.
Native modes warn that a CJK game font is required. Subtitles also have their own overlay width and
position settings, always anchored to the bottom line when text grows.

The Chinese goes in before the game lays the window out. `TalkHandler` hooks each addon's own
`OnSetup` and `OnRefresh` (from that addon's `VirtualTable`) and replaces the English strings in the
`AtkValue` array with the translation, so the game measures, wraps, and sizes the window for the
Chinese line. This is the same thing the Chinese client does, and it is the only way a long line
stays inside the box: a node written after layout only makes the text node taller than the panel
the game sized for English. `Talk` and `TalkSubtitle` are separate addon classes, so each gets its
own hook pair from its own vtable.

The caller's `AtkValue` strings are put back inside the same hook call, right after the addon has read
them. The addon copies the line, so the Chinese stays on screen, while everything that reads the
caller's values afterwards - the chat log's Story tab, other plugins that see the caller's data -
sees the English line. The Chinese is handed over as a plain `String` value pointing into a small
ring of unmanaged buffers, so the game never owns the memory and a pointer it keeps stays valid for
the last few lines.

Compatible native mode (`InGameText`) always restores the caller's original text so other plugins
and the game's chat log continue to read the original language (`TalkHandler.SharesTranslation`
always returns `false`, `SelectionDialogHandler`, `QuestHandler` (`JournalResult` / `JournalAccept`), `DutyHandler` (`LookingForGroup` / `LookingForGroupDetail`), `PlaceNameHandler` (`TelepotTown` / `Teleport`), and `ShopHandler` (`Shop`, `InclusionShop`, `ShopExchangeCurrency`, `ShopExchangeItem`, `MiragePrismPrismBoxCrystallize`) restore on `PostDraw` with cached dimensions, `ItemNameHandler` / `ActionStatusHandler` / `PlaceNameHandler` (`AreaMap`, `_NaviMap`, `_LocationTitle*`, `_DTR`, map-marker `Tooltip`) / `QuestHandler` (`_ToDoList`, `Journal`, `JournalDetail`) / `DutyHandler` (`ContentsFinder`, `ContentsFinderConfirm`, `ContentsInfo`) keep display nodes translated with zero per-frame `SetText` and restore on hide/disable while game sheets stay original, and
`BattleTalkHandler` records lines in `ChatLogRestorer`). Legacy v1–v4 per-surface flags are read
only once during v5 migration via JSON extension data and are never written back to disk.

The game sometimes logs the text it was given: the chat log's Story tab logs NPC dialogue, and a yell
bubble with the print-to-log flag logs the yell. Restoring the caller's values does not cover a line
the game logs from the addon's own copy, so `ChatLogRestorer` listens to `IChatGui.ChatMessage` and
swaps the message back to the English line and the speaker name when they match one of the last
sixty-four lines the plugin laid out. The window is that large because the game can write a whole
conversation to the Story tab at once, several seconds after the lines were shown; a line repeated in
the conversation takes one slot, not one per appearance. A story message that matches nothing is
logged at debug level with its kind and first line, which is how a missed line is traced. The display stays Chinese and the chat log stays English; the speaker name is restored the
same way.

`NativeTextWriter` is the fallback. It writes the Chinese into the addon's text node (node 2 is the
speaker name, node 3 is the dialogue) when the hook is not in place, then `WriteFitted` shrinks the
font, one step at a time down to `MinimumFitFontSize`, until the node fits the room the addon has.
The budget is the panel's own height, not the node's, because a node that has not been laid out
reports one line and fitting a long line into that draws the remaining lines on top of each other.
The fit also turns `WordWrap` on first: without it the resize measures a long line as one line while
the game still wraps it in the box, which is the same overlap. If nothing fits, it restores the
game's text and the line falls back to the overlay, so a long translation is never drawn outside the
box. `Restore` and `RestoreAt` use `DrawNodeSwapper.RestoreOriginalTextWithoutRewrap` to clear
`TextFlags.WordWrap | TextFlags.Ellipsis` during `SetText` and restore original flags afterward, so
already-wrapped `Talk` and `_MiniTalk` lines are not re-wrapped or truncated. The `AtkValue` hook
also skips the `PostRefresh` lookup: the values already hold Chinese, so a second pass would miss.

`TalkSubtitle` takes the same value swap but no node write. The band draws one line and scales it
to `SubtitleMaxWidth`, so the Chinese is not pre-wrapped, the speaker name is not read, and
a subtitle always gets the caller's values
back. The overlay stays hidden only when the hook laid that English line out; with no hook, no
data, or a line it left English, the overlay draws the line.

The line is wrapped to the Talk text area's width before the game reads the values, by
`CjkLineWrapper`. The Chinese data is broken for the Chinese client's box, and with the CJK font the
glyphs are a little wider, so the game breaks the last character of a data line onto the next
rendered line; a closing mark such as the full stop then starts a line, which Chinese typesetting
does not do. The wrapper measures each candidate line with the Talk text node's own font, wraps to
that width, never starts a line with a closing mark and never ends one with an opening mark, and
keeps the data's own paragraph breaks. When the last line would hold less than a quarter of the
width, it is rebalanced with the line before it, so one character and its mark never sit alone. A box
that is not laid out yet leaves the line alone.

The name field shows the Chinese name, with the English name in brackets when **Show English**
is enabled for Talk (`TalkSettings.ShowEnglish`), using the same shape the overlay and nameplates
use. `TalkHandler.ResolveSpeakerName` and `TalkHandler.FormatSpeakerName` build that string,
respecting `ShowSpeakerName`, leaving masked names such as `???` masked, and resolving Chinese-only
or bilingual names that arrive from game pages through `TranslationStore.TryGetName`,
`TrySplitBilingualName`, or `TranslationStore.TryGetEnglishSpeakerName`. In `NativePage` mode
(`PageAllSheets` off), `TalkHandler`'s `AtkValue` hook runs `NeedsNativePageFallback` (via
`NativePageFallbackText.NeedsFallback`) on both `Talk` and `TalkSubtitle`. When `AtkValue[0]` still
holds untranslated text—including mixed Han and non-CJK prose after a paged `<Sheet(...)/>`
substitution—it falls back to `TranslationStore` without registering in `ChatLogRestorer`. When
`AtkValue[0]` is already Chinese (or lookup misses), `Talk` leaves `AtkValue[0]` untouched and still
updates `AtkValue[1]` so speaker names translate even when name sheets are off or in compatible
native mode; `TalkSubtitle` skips wrapping and speaker names. An empty translation is never written into `AtkValue[0]`, because an empty string
would blank the dialogue box. A debug log of the name, text, and box heights is written once
per laid-out line, so a box taller than its text can be seen in the log instead of guessed at: a box
that keeps the English height leaves blank space above a shorter translated line, because the box
grows upward.

Do not grow the dialogue panel from the plugin. The game recomputes it, and chasing the layout is
the same fight that damaged the nameplate bake atlas.

The selection dialogs (`SelectYesno`, `DifficultySelectYesNo`, `SelectString`, `SelectIconString`,
`SelectOk`, and `CutSceneSelectString`) have their own switch,
`TranslationSurface.Selection` mode `InGameText`, independent of Talk. Their handler
walks the addon's text nodes, looks each visible string up in the store, swaps the
Chinese into the node on `PreDraw`, and restores the original English on `PostDraw`
so other plugins always read English. There is no overlay for these surfaces.
`IsSelectionDialogEnabled` selects which of the dialogs are translated
(`DifficultySelectYesNo` follows `SelectionYesNo`). Turning the switch off calls
`RestoreAll` so an open dialog gets the game's text back. When `Selection` is in `NativePage`
mode (and `PageAllSheets` is off), `SelectionDialogHandler` stays active across all six dialogs as
a fallback. It skips nodes that are already Chinese (`NativePageFallbackText.NeedsFallback`) and
defers event and cutscene context reads until an untranslated node appears. Unpaged `Addon`,
`Error`, and `Lobby` prompts (including title-screen login and queue dialogs),
`EventHandlerSelector` items from disabled co-owner sheets, and `quest/` `SYSTEM` YesNo
prompts then translate through the same `PreDraw`/`PostDraw` swap-and-restore path.

Identity runs before text lookup. For open selection menus, `TalkEventReader` reads
`EventHandlerSelector.Instance()` and `SelectionLayoutPolicy.BuildSelectorRowMap` pairs
each option's `EventHandler` against `PopupMenu.EntryNames` by verifying the live client
sheet text (`CustomTalk.MainOption`/`SubOption`, `Warp`, `TopicSelect`, `SpecialShop`,
`GilShop`, `CollectablesShop`, `FccShop`, `DisposalShop`, `ChocoboTaxiStand`, `Quest`)
plus `LuaKey` script hints; `TryTranslate` also verifies `Row` text before accepting
`TryGetNameById` so a misaligned or button-leaked row never shows a neighbor's text.
`CutSceneSelectString` also reads the live cutscene sheet row through `DataManager`, or
falls back to the cutscene scene number from `PlayCutSceneTask.CutscenePath` or a
sibling option in the same dialog. When a prompt or option is an entity name (such as
an Aethernet shard, duty, quest, or class), the lookup falls back to
`TryGetSelectionEntityName` (sheet-scoped `PlaceName`, `ContentFinderCondition`, `Quest`,
`ClassJob`, `GrandCompany`, `FCAuthority`, `GcArmyExpedition` kept isolated from the
shared NPC/item `TryGetName` table so cross-sheet collisions like `PlaceName` "Mist" vs
`BNpcName` "Mist" never shadow each other or pollute nameplates).

An `Addon` prompt can hold runtime parameters (`IntegerParameter`, `StringParameter`,
`TopLevelParameter`, `<Sheet>`, `<Time>`, `<Format>`, `<If>`, `<Switch>`). The store
keeps parameterized `Addon` rows raw in `AddonIndex` instead of pre-stripping them at
index time, and dispatches templates through first-character prefix buckets merged with
wildcard-leading templates in specificity order using a zero-allocation cursor.
`AddonIndex.TryResolveText` tries exact parameterized rows and every matching template
in order until one resolves cleanly. `SeStringTextConverter.ToAddonMacroTemplate` also
reads the Chinese binary SeString as a Lumina macro string, and the handler evaluates it
with the captured values. `Format` and `ZeroPaddedValue` keep the value the live line
showed, including thousands separators, and spelled-out English counts (`one`..`twelve`)
fill numeric slots when no digit tokens are present. Nested
`<Sheet(...,<Sheet(...)/>,...)/>` lookups (such as Aetheryte and TerritoryType inside
`PlaceName`) are parsed with balanced depth and resolved within the outer sheet name so
`BNpcName`/`Item` entries and `Addon` labels never hijack entity macros. Unknown or
out-of-range runtime `<Switch(IntegerParameter|TopLevelParameter)>` tags fail open to
English instead of guessing `<Case(1)>`. `EnNoun` and its language siblings are treated
as wildcards like `Sheet`.

`SelectionDialogHandler` keeps steady-state `PreDraw` allocation-free by tracking a
64-bit FNV-1a byte fingerprint (`SelectionLayoutPolicy.HashBytes`) on every translated
and missed node, pruning node pointers that leave the live tree on every `Translate`,
and re-translating immediately only when the addon address, store, or any node's live
English bytes change (such as scrolling a list or late cutscene option population).
`SelectionLayoutPolicy.ComputeFittedBounds` preserves original button and list-item
minimum dimensions so centered labels do not shift left.

The dialog is laid out for the line count of the English text. When the Chinese prompt has more
lines, the handler joins them into one line and writes it only when the joined line measures no
wider or taller than the node the game sized for the English text. Otherwise the extra line keeps
its break and can reach over whatever sits below the prompt, such as the item icon in an exchange
dialog.

A date or clock prompt works the other way round. The Chinese row uses one or more `Time`
tags (or bare `TopLevelParameter(215..222)` references inside `<Switch>`/`<If>`) and
reads the registers back as `TopLevelParameter(n)`. The game keeps the timestamp to
itself, so the handler reads every date, clock (including minute-less `9 p.m.` and
Japanese `年月日`/`時`/`分`/`午前`/`午後`), and English weekday name from the live
line and fills each segment sequentially. A value it cannot read leaves the English line
in place.

The handler no longer skips a node for having no Latin letter. A Japanese prompt is looked up like
any other text; a miss leaves it alone. The dialog's `AtkValues` are logged once per dialog at
debug level, because the exact index mapping to `IntegerParameter(n)` still needs an in-game
check.

A row can also draw a name from another sheet, such as the retainer's class in
`Sheet(ClassJob,IntegerParameter(1),0)`. The English line shows the name the game chose, so the
handler translates that name through the store's name and Addon label lookups. The class names
come from the `Addon` sheet, which carries the client's own class list. A name the store does not
know leaves the English line in place.

- Node 2 is the speaker name and node 3 is the dialogue in the `Talk` addon, confirmed from the
  live addon log. These are the fallback write targets, used when the `AtkValue` hook could not be
  placed. Re-confirm with the `Native text` sub-tab of the Testing section (testing builds only)
  before changing either constant.
- The game's font has no complete Chinese glyph set. Without a font pack or a mod the line shows
  the missing-glyph character, so the settings section warns and links the README font setup. The
  first-run setup shows a live preview but does not run an automatic font test: the user picks a
  font choice and a preset, because a mod can supply the font after the game builds its font sets.
  The Testing section can still list the missing characters in a dev build.
- A write saves the game's text, colors, flags, and node size for that node first. `RestoreAll`
  puts them back when the setting is turned off and on plugin unload. A second write must not save
  Chinese as the original, so the writer only saves when the node does not already hold text this
  writer put there.
- The game redraws the line while its text stream runs, so a write on `PostSetup` or `PostRefresh`
  lasts about one frame and the English comes back. `TalkHandler` therefore calls
  `NativeTextWriter.Reapply` on every `PreDraw`, which puts the Chinese back. This is the one
  guarded per-frame write: `Reapply` compares `NodeText.AsSpan()` with the bytes it last wrote, so a
  matching node costs no allocation and no write. Do not replace it with a one-shot write.
- An untranslated line, a missing store, or a failed write calls `Forget`, which drops the saved
  node without writing it. Without that, `Reapply` would keep the previous line's Chinese over the
  game's new English line.
- `Talk` writes text nodes and reapplies them every frame. `TalkSubtitle` writes no node, as above.
  A subtitle with no hook or no data falls back to the overlay, and a line with no translation
  stays English. The two addons are separate classes, so each vtable is hooked on its own. A
  subtitle layout logs the band's scale and width once per line (native text log group), so an
  in-game run can tell whether a long line scales or overflows.

#### The game font

The built-in replacement in `FontReplacementService` is a normal setting. With the game's original
font selected it installs no hooks, so it costs nothing until the user adds a pack; the rest of this
section records how it works when one is selected.

The plugin can also download a Sinophone CJK pack. When built locally by `tools/fontpack` (not in CI), the preset combines the local game install's official fonts (for Latin letters, numbers, UI metrics, and FFXIV PUA icons `U+E000–U+E0FF`) with Source Han Sans (SIL Open Font License 1.1) for CJK glyphs. The repository and plugin DLL ship no font files. The
pack covers the 25 required files, any extra in-game atlas textures (`font3.tex`..), and the lobby
aliases; the license travels in the release zip and in the imported pack folder. **Game font** downloads
the unified pack and imports it through `FontPackStore`, so the DLL still carries no
font data. `FontPackCoverage` inspects added packs and warns in settings and logs when an active pack
leaves in-game text families Latin-only.

`FontReplacementService` can supply the Chinese font itself, so native mode does not need a mod
manager. The game's original font is selected until a pack is added. **Game font** and **Appearance**
have their own top-level navigation entries in the sidebar alongside **General**.

- A pack is added once with **Add a .ttmp2 font pack**, like a mod. `FontPackStore` copies the
  pack's files into `<plugin config>/fontPacks/<id>` and records the pack's manifest name. The
  downloaded `.ttmp2` can then be deleted; nothing reads it again. Packs live in that folder and the
  settings list them; one is selected at a time, or **Use the game's original font**. A new
  selection takes effect right away when you click **Apply & reload font** (shown only when the
  selection differs from the active font), or on the next game start. `FontPackExtractor` does the copying; the pack
  itself is only read. The plugin ships no font data. A `.ttmp2` keeps its files in `TTMPD.mpd`,
  which is an SqPack block container: each manifest entry points at a file header and its compressed
  blocks, so the extractor decompresses it with `Lumina.Data.SqPackStream` instead of copying the
  span. Copying the span stores a chunk of packed data where the game expects a font, which draws no
  glyphs at all.
- The old single-path setting (`BuiltInFontEnabled` / `BuiltInFontPackPath`) is migrated once at
  startup into a pack folder, from the `.ttmp2` if it still exists or by moving the old
  `<plugin config>/fonts` staging folder. The legacy fields are then cleared.
- A pack must replace all 25 font files the global client loads. An `.fdt` left at its original
  would point into an atlas that was re-laid out, so a partial pack is refused and the missing
  names are listed. A pack for the Chinese client replaces `chnaxis_*` and `font_chn_*` instead;
  that pack is refused with a message pointing to a global-client pack or the built-in Sinophone CJK font, because the global client
  loads none of those files and the game font would stay unchanged.
- `FontReplacementService` hooks `ResourceManager.GetResourceSync` / `GetResourceAsync` and swaps
  the UTF-8 path and its CRC32 hash to the copied file before the resource handle is created, so the
  handle is keyed to the local file rather than to the SqPack. The path it hands the game uses
  forward slashes, because the game hashes and checks that same string. It also hooks `ReadSqPack`
  and reads the game's `ReadFile` by signature: when a resource handle asks for a replaced path, it
  switches the file descriptor to `LoadUnpackedResource`, writes the wide path, calls `ReadFile`, and
  then puts the caller's descriptor fields back. Every other path goes to the original. The file
  redirection comes from the MIT VFXEditor code and Penumbra's resource loader; see
  `THIRD-PARTY-NOTICES.md`.
- A replaced `.tex` cannot load through that path alone. Since Dawntrail, the game checks a
  texture's key in its resource state file before reading it, and a file on disk has no entry, so
  the normal load fails. The service reports its textures as absent (which fails the normal load on
  purpose), then loads the file with the game's own `LoadTexFileLocal` after the failed
  `TextureResourceHandle.OnLoad`. This is Penumbra's `RsfService` path. If any of those signatures is
  missing, the pack is refused instead of loading half of it.
- The plugin manifest loads the plugin at Dalamud's earliest stage and synchronously
  (`LoadRequiredState: 2`, `LoadSync: true`), like Penumbra and other file replacers. At the default
  stage the game has already read its fonts, so the hooks would arrive too late.
- Selecting a pack (or **Use the game's original font**) records `ActiveFontPack` and shows **Apply
  & reload font** in **Game font** (and in the first-run wizard) only when the selection differs
  from the active font (`FontReloadPolicy.HasPendingChange`). Clicking **Apply & reload font**
  installs the five file/texture hooks persistently (if not already installed at startup), registers
  the pack in the append-only session `FontRedirectRegistry`, swaps the active game-path map
  atomically, and dispatches `AtkModule` vtable slot `43` (`ReloadFonts(false, true)`) on
  `IFramework.RunOnFrameworkThread` once `AtkModule.IsUIReady()` holds and Penumbra is absent.
  Reverting to the original font clears active routes and reloads without unhooking `FileThread`
  readers mid-session. Deleting a pack served during the session hides it and defers disk cleanup
  until `Dispose()`. A dev reload that happens **in the world** skips auto-reloading the live atlas
  and waits until the user clicks **Apply & reload font**.
- At apply time the service asks Penumbra over IPC (`ResolvePlayerPath`, then
  `ResolveDefaultPath`) whether a font mod already resolves any of the paths. If it does, the
  built-in font stays off. A descriptor another plugin already redirected is left alone. The early
  load means this check can run before Penumbra has registered its IPC, so it can miss a font that
  Penumbra supplies; the two would then replace the same files, which is harmless only when both
  point at the same pack.

### Chat bubbles

`TranslationSurface.ChatBubbles` mode `InGameText` turns on chat bubble translation. It needs
the Chinese goes into the game's own bubble and needs a Chinese font. `ChatBubbleHandler` covers the two
things that feed the `_MiniTalk` addon:

- **Yells.** An `NpcYell` row whose output type has the balloon flag. The game starts the bubble
  through `NpcYellBalloon.OpenBalloon`, so the handler hooks that call and replaces the text before
  the bubble is measured. The game then sizes the bubble for the Chinese, and nothing has to be
  reapplied. The row id comes from `NpcYell.Instance().YellInfo`, matched by the yell's own message,
  so two yells that share an English line still resolve. A yell whose output type has only the
  battle talk flag is not touched, so the two surfaces never fight over one line.
- **Default balloons.** An `ENpcBase.Balloon` row. There is no function to hook, so the handler
  translates the bubble's `TalkBubbleEntry.BubbleTextNode` in place. The original text and sizes are
  kept and put back when the setting is turned off and on unload, but **not** on `PostHide`: a bubble
  stream hides and shows the addon between lines, and restoring there put the English back only for
  the next show to translate it again. Every one of those writes rebuilds the node's font cache,
  which showed up as a hitch each time a bubble appeared or vanished. The next line's English text
  replaces the Chinese on its own, so nothing stale is shown.

  Sizing is `BubbleLayout.FitTo`, and it never touches the text node. The node's width and flags
  are what the game wraps at; changing either makes the game write the line back with hard breaks,
  and the next lookup then sees fragments instead of the line. Instead the background is fitted to
  the text: the game drew the English line plus the margin the balloon keeps, so a background that
  holds that line gives the margin to keep. The margin is trusted only when it is a real inset:
  larger than zero and no wider than the nine-grid's fixed corners. A background outside that range
  is holding another line or has not been laid out for this one, and then the corners are the
  padding. The target is always `chinese + padding`, so a shorter translation shrinks and a longer
  one grows. The corners are a fallback, not a floor: applying them to a line that already fits is
  what made the bubble taller than its text (issue 223).

  Width grows to both sides, so the tail the game placed under the text stays in the middle, and
  shrinks from the right, so the left-aligned text keeps its left edge. Height keeps the bottom
  edge, because the text is bottom-aligned and the tail hangs under it. The nine-grid and the
  bubble's res node follow the same size, so they never disagree. The node's size and position come
  back with the game's text on the setting and on unload.

  The fit rule is pure (`BubbleGeometry`); `BubbleLayout` reads the nodes and writes the result.
  `BubbleGeometryTests` covers the rule and `BubbleLayoutTests` runs the writes against allocated
  ATK nodes, so both halves are tested without the game.

  The addon fills the text node itself, and it does that after `PostSetup`, so the node is empty
  when the bubble starts. The handler therefore looks at the nodes on each draw: a hash of the
  node's bytes is compared with the last text seen, and only a text it has not seen is looked up.
  A line with no translation is remembered, so it is not retried on every frame. The same English
  line coming back, which the game does while a balloon's text stream runs, is rewritten from the
  saved Chinese. A different line landing in the same node drops the old translation but **keeps
  the layout the game gave the new line**; restoring the previous line's sizes before capturing put
  back a background that did not hold the new text, which is how a short line inherited a long
  line's empty box. A yell bubble is recognised by the bytes this handler passed to the balloon
  start: `RecentBubbleTexts` keeps the last eight Chinese yell lines, so the sync does not look a
  yell's Chinese up as English and leaves the game's own size alone. This is the same guarded
  per-frame compare the Talk and item surfaces use, without the allocation a lookup would need.

Bubbles carry no speaker name, so the name lookup and the shared-script-line speaker pick are not
used here. The bubble geometry is logged once per translated bubble, because the bubble layout is
the part that has to be checked in game. A bubble that the handler cannot translate keeps the
English text; there is no overlay for this surface.

### Battle talk

`TranslationSurface.BattleTalk` mode `InGameText` turns on battle talk: the large line a boss,
dungeon narration, or a duty NPC shows near the top of the screen. It needs a Chinese font.
The surface is named **Battle talk** in the components tab, next to the font setup link.

The game shows the line through three virtual functions on `UIModule`: `ShowBattleTalk`,
`ShowBattleTalkImage`, and `ShowBattleTalkSound` (virtual table indices 198, 199, and 201, from
ClientStructs' `UIModuleInterface`). Each takes the name and the text as UTF-8 pointers.
`BattleTalkHandler` hooks all three and swaps those pointers for the Chinese, then calls the original.
The game then wraps and sizes its own box for the translation, exactly like the `AtkValue` approach
native Talk mode uses.

Nothing is written into a text node and nothing is restored. A line with no translation is passed
through unchanged, so the game's English stays. The replaced strings live in `Marshal.AllocHGlobal`
buffers, and the last eight are kept: the game copies the line into its own fields, but a copy that
lands after the call returns would otherwise read freed memory. Every hook body is wrapped in
try/catch that logs and calls the original, because an exception inside the game's call is not an
option.

Rows are already indexed. `NpcYell` holds boss and enemy shouts whose output type includes the battle
talk flag; the handler reads `NpcYell.Instance()->YellInfo` for the row id, the name, the
`HideSpeakerName` flag, and the four message parameters. `InstanceContentTextData` holds dungeon
narration and `ContentTalk` holds duty NPC lines. When no `NpcYell` row matched,
`BattleTalkHandler` checks `InstanceContentTextClipTracker` (Tier B, hooking
`InstanceContentTextClip.Publish` to read the row id and optional `BNpcName` speaker row id) and
then scans `EventFramework.GetContentDirector()->InstanceContentTexts` (Tier A, requiring a unique
normalized match). `TalkHandler` uses the same two tiers for instanced `TalkSubtitle` lines when
no `VoiceMan` or event row matched. All row ids are verified with `TranslationStore.VerifyRowText`
and fail open to normalized text lookup. The name goes through `TryGetNameById("BNpcName", ...)`
when a clip supplies a row id, otherwise `TranslationStore.TryGetName`, and then
`TalkHandler.FormatSpeakerName`, so it follows `ShowSpeakerName` and keeps a masked `???` masked.

The id comes first: a yell with a row id passes `DialogueRowId("NpcYell", rowId, "Text")`, which
separates two yells with the same English line, and instanced battle talk passes
`DialogueRowId("InstanceContentTextData", rowId, "Text")`. Everything else falls back to the
normalized text.

In `NativePage` mode (when `PageAllSheets` is off), `BattleTalkHandler` stays active through
`ResolveNativePage`. If the body text still looks untranslated
(`NativePageFallbackText.NeedsFallback`), it falls back to `TranslationStore` without registering
the line in `ChatLogRestorer`. Even when native pages already translated the body,
`ResolveNativePageSpeakerName` translates or formats the speaker name through
`TalkHandler.ResolveSpeakerName` (following `ShowSpeakerName`, `ShowEnglish`, and
`HideSpeakerName`) so speaker names stay localized when `Names` is off.

`ChatBubbleHandler` filters the same `NpcYell` rows on the balloon flag, so a yell with both flags is
written once per surface and neither handler fights the other. A line turned off mid-display stays
Chinese until its box hides; the next line is English.

### Native nameplates

`TranslationSurface.Nameplates` mode `InGameText` turns on name translation in the game's own
nameplates. Every visible nameplate is translated, not only the target. This covers NPCs and objects
such as a summoning bell, company chest, or door. `NamePlateNameWriter` replaces each plate's name through
Dalamud's nameplate API (`INamePlateGui.OnNamePlateUpdate`). It is the only surface for these
names: there is no overlay window for them.

- The event fires inside the nameplate addon's update, before the game sets the plate's text.
  The game then measures our text and bakes the plate at that size, so a wider Chinese name is
  not clipped.
- Do not write the text node after the addon update and mark the plate `NeedsToBeBaked`. The
  bake keeps the size the game gave the English name, so the sides of a longer name are cut off.
  Do not change `NamePlateObject.TextW` or `TextH` to fit: the game resets them while it
  measures, and the plates share one bake atlas, so the fight corrupts names on other plates,
  including the player's.
- A plate draws one line, so the English name follows the Chinese name in brackets when it is
  shown.
- The event only passes plates with a new or changed name, so this is not a per-frame path. The
  name is looked up in the store each time.
- A plate slot carries no object id, so the translation follows the name text. Two visible objects
  with the same name get the same Chinese name.
- `Enable` and `Disable` subscribe and unsubscribe, then call `RequestRedraw`, which makes the
  game lay out every visible plate again. That shows the Chinese names at once, and puts the
  English names back when the mode is turned off.
- Player characters, retainers, player-named Chocobo Companions (`BattleNpcSubKind.Buddy`),
  `BattleNpcSubKind.Player`, `RaceChocobo`, and non-NPC objects (such as gathering points or
  housing objects) are skipped. Summoned pets (`BattleNpcSubKind.Pet`) route to `MinionsAndPets`
  alongside minions so PetRenamer gating stays consistent. Nameplates must be visible in the game
  settings; a hidden plate is left alone.

### Item names and descriptions

`ItemNameHandler` translates hovered item names and descriptions independently, checking
`NativeUiPolicy.Claims` for both `Items` and `ItemDescriptions` so native pages keep ownership when
served.

- **Item names (`Items`).** Supports **Overlay** (`ItemNameWindow` above the cursor) and
  **Compatible native (`InGameText`)**. In `ItemDetail`, the handler writes into
  `AddonItemDetail.ItemNameText`, clearing `WordWrap` and `Ellipsis`, growing the width to the
  measured text, and keeping the original height (moving English to a second line when both names do
  not fit `AvailableWidth`). A missing `ItemNameText` node falls back to the overlay.
- **Item descriptions (`ItemDescriptions`, Compatible native).** `NativeSurfaceLookup` indexes every
  `Item` col 2 (`Description`) and `EventItemHelp` col 0 (`Description`) row present in the
  installed raw archives (with OpenCC conversion and fallback variant support, and zero hardcoded
  item ids). On `ItemDetail`, `ItemNameHandler` targets only the typed
  `AddonItemDetail.DescriptionText` and `AddonItemDetail.DescriptionGroup` pointers—never touching
  `ShopSellingPriceText` or plugin-appended nodes. `ItemDescriptionSplicer` replaces only the
  matched game description span inside `DescriptionText`, keeping game-appended lines (such as
  `Crafting Material`) and third-party plugin suffixes intact. `TooltipVerticalReflow` expands or
  shrinks `DescriptionGroup`, shifts lower sibling groups and inner siblings (`CrafterNameText`),
  adjusts full-height background/frame nodes (including live frames shorter than `RootNode->Height`),
  and clamps `addon->Y` inside the screen.
- **Glamour Dresser tooltip (`MiragePrismPrismItemDetail`).** Because FFXIVClientStructs has no
  `AddonMiragePrismPrismItemDetail` struct, the handler never casts it to `AddonItemDetail*`; it
  reads `AgentMiragePrismPrismItemDetail.Instance()->ItemId` and dynamically matches visible text
  nodes against the English `Item.Name` (preserving HQ `\uE03C` / collectible `\uE03D` suffixes) and
  `Item.Description`.
- **Lifecycle and cleanup.** `PreDraw` re-applies with zero allocations via cached byte spans and
  `DrawNodeSwapper` (which tracks `AddonAddress` and skips `ResizeNodeForCurrentText()` on re-apply).
  `PostHide` / `PostClose` restore original text and reflow geometry; `PreFinalize` drops tracked
  pointers without dereferencing freed nodes.

`TranslationSurface.Items` Show English puts the English name in brackets after the Chinese name,
the same shape the nameplates use; off shows Chinese only. The overlay keeps the name on one line.
Native mode moves the English name to a second line when both names are too wide for the tooltip.

### Quests and quest details

`QuestHandler` translates quest titles (`Quests`, including optional `ShowEnglish` bilingual labels)
and quest objectives/summaries (`QuestDetails`) independently in compatible native (`InGameText`)
mode, checking `NativeUiPolicy.Claims` for both components so Native Page keeps ownership when
served.

- **Dynamic quest data (`QuestLookup`).** Indexes `Quest` col 0 (`Name`, both English and Chinese
  including duplicate titles) + col 1 (`Id`), `Leve` col 0/1, `JournalCategory`, `JournalGenre`,
  and `JournalSection` from installed raw SqPack archives with OpenCC conversion and fallback
  variant support (zero hardcoded quest ids; compact 16-bit ids normalize via `65536 + ushort`).
  Quest script `_TODO_` / `_SEQ_` rows (`quest/{dir}/{id}`, classified by `ScriptRowClassifier`,
  expanding `<If>` / `<IfPcGender>` / `<Switch>` branches via `SeStringVariants`) load off-frame
  through a bounded worker queue (`MaxConcurrentScriptLoads = 2`) into a 64-quest LRU cache,
  coalescing `ScriptLoadVersion` bumps per batch, skipping cache writes on transient/disposed read
  errors with a retry cooldown, and falling back to `TranslationStore`.
- **Surfaces and restore rules.** `_ToDoList` (reads `UIState.QuestTodoList.Todo.TrackedQuests`,
  preserves leading icons/bullets/level badges and trailing progress counters or timers via
  `QuestTextPolicy.SplitAffixes`, and uses `FitColumnEllipsis` when `RightAligned` is set),
  `Journal` (dynamic `AtkUnitBase` node walk), and `JournalDetail` (`AgentQuestJournal` selected
  quest id + typed `DutyNameTextNode` and conservative `maxWrapExtraHeight = 0` detail swaps that
  leave `AtkComponentJournalCanvas` geometry intact) use persistent `PreDraw` swaps via
  `DrawNodeSwapper`. `JournalAccept` (`QuestTitleText` + `JournalCanvasText`) and `JournalResult`
  (`AtkTextNode250` / `AtkTextNode258`, never touching reward item rows) restore exact original
  English bytes on `PostDraw` so plugins such as TextAdvance and Questionable always read English
  between frames.

### Duties and duty descriptions

`DutyHandler` translates duty/roulette/category names (`Duties`, including optional `ShowEnglish`
bilingual labels) and duty descriptions (`DutyDescriptions`) independently in compatible native
(`InGameText`) mode, checking `NativeUiPolicy.Claims` for both components so Native Page keeps
ownership when served.

- **Dynamic duty data (`DutyLookup`).** Indexes `ContentFinderCondition` (EXH string slots 1 `Name`
  and 2 `NameShort`, skipping slot 0 `ShortCode`), `ContentFinderConditionTransient` (`Description`,
  expanding `<If>` gender branches via `SeStringVariants` for rows 243 and 658), `ContentRoulette`
  (slots 0/1/4 names & categories; slot 3 description with reset-time normalization for English
  lookup and `{SINOPHONE_RESET_HOUR}` placeholder preservation for CN `<SetResetTime><If>` rows),
  `ContentType`, `ContentUICategory`, `ContentsNote` (slots 0/1), and `DeepDungeon` directly from
  installed raw SqPack archives with OpenCC conversion and fallback variant support (zero hardcoded
  duty ids).
- **Surfaces and restore rules.** `ContentsFinder` (`AgentContentsFinder` `ContentList`,
  `SelectedDuty`, and left-pane duty list/tabs), Duty/Raid-hosted `JournalDetail` (embedded via
  `AddonContentsFinder.AddonControl` / `AddonRaidFinder.AddonControl`; owned by `DutyHandler` via
  `JournalDetailHost` while `QuestHandler` yields on Duty-owned instances, translating
  `DutyNameTextNode` and the `JournalCanvasNode` description with `maxWrapExtraHeight = 0` and
  SeString `NewLine` encoding), `ContentsFinderConfirm` (`ContentsFinder.QueueInfo.PoppedQueueEntry`
  and `QueuedContentRouletteId`), and `ContentsInfo` (dynamic `AtkUnitBase` node walk) use
  persistent `PreDraw` swaps via `DrawNodeSwapper`. `LookingForGroup` (scoped strictly to
  `StandardViewList`, `CompactViewList`, and `CategoryButtons` with exact single-line
  duty/roulette/category matches) and `LookingForGroupDetail` (targeting ONLY typed
  `DutyNameTextNode` via `AgentLookingForGroup.LastViewedListing.DutyId` and `LocationTextNode`,
  explicitly never touching `DescriptionTextNode` player comments or `PartyLeaderTextNode` leader
  names) enforce mandatory `PostDraw` English restoration so plugins such as SimpleTweaks
  (`EchoPartyFinder`) always read English between frames.

### Map, teleport, and map-marker tooltips

`PlaceNameHandler` translates zone, area, sub-area, aetheryte, housing aethernet, weather,
fishing-spot, gathering-point, and town labels in compatible native (`InGameText`) mode, checking
`NativeUiPolicy.Claims(NativeComponent.Map)` so Native Page keeps ownership when served.

- **Dynamic map data (`MapLookup`).** Indexes `PlaceName` (slots 0/1), `Aetheryte` (slots 0/1 plus
  linked `PlaceName`/`AethernetName`), `HousingAethernet` (linked `PlaceName` or direct raw slot 0),
  `Weather` (slots 0/1), `FishingSpot` (linked `PlaceName`/`PlaceNameMain`/`PlaceNameSub`),
  `GatheringPointName` (slots 0/1), and `Town` (slot 0) directly from installed raw SqPack archives
  with OpenCC conversion and fallback variant support (zero hardcoded row ids).
- **Mandatory `PostDraw` restore (`TelepotTown`, `Teleport`).** `TelepotTown` reads authoritative
  row ids from `AgentTelepotTown.Instance()->Data->Entries` (`AetheryteId`, `PlaceNameId`,
  `PlaceNameId2`) and walks `List`/`List2`/`Node12`/`Node15`; `Teleport` walks `TeleportTreeList`
  and region tabs. Both apply Chinese on `PreDraw` and restore exact original English bytes on
  `PostDraw` (and `Refresh()` clears without translating) so plugins such as Lifestream and
  GatherBuddyReborn always read English between frames.
- **Map surfaces and shared `Tooltip`.** `AreaMap` (skipping `CurrentPositionTextNode` and
  `CursorPositionTextNode`), `_NaviMap`, `_LocationTitle*`, and `_DTR` use persistent `PreDraw`
  swaps while preserving inline SeString icon macros, PUA glyphs, level/rank badges, and trailing
  coordinates (`MapTextPolicy.SplitAffixes`). Shared `Tooltip` runs only while `AreaMap`,
  `TelepotTown`, or `Teleport` is visible, adds `Weather` and `GatheringPointName` matches, and
  yields to `ActionStatusHandler` whenever `MapTextPolicy.IsStatusTooltipText` detects a status
  tooltip.

### Shops and glamour crystallize

`ShopHandler` translates vendor shop headers, categories, tabs, and item rows in compatible native
(`InGameText`) mode across `Shop`, `InclusionShop`, `ShopExchangeCurrency`, `ShopExchangeItem`, and
`MiragePrismPrismBoxCrystallize`. `Items` (with optional bilingual `ShowEnglish`) and `Shops` are
gated independently and yield whenever `NativeUiPolicy.Claims` reports Native Page ownership;
`MiragePrismPrismBoxCrystallize` activates only for `Items`.

- **Dynamic shop and item data (`ShopLookup`).** Indexes all 17 shop/category/welcome sheets
  (`GilShop`, `SpecialShop`, `SpecialShopItemCategory`, `TopicSelect`, `InclusionShop`,
  `InclusionShopCategory`, `InclusionShopWelcomText`, `CollectablesShop`,
  `CollectablesShopItemGroup`, `DisposalShop`, `DisposalShopFilterType`, `FccShop`,
  `GCShopItemCategory`, `LotteryExchangeShop` slot 0 only, `FittingShopCategory`,
  `FittingShopItemSet`, `TomestoneConvert`) plus `Item` and `EventItem` directly from installed raw
  SqPack archives with OpenCC conversion and fallback variant support (zero hardcoded row ids).
- **Mandatory `PostDraw` restore on all five addons.** Every addon applies Chinese on `PreDraw`
  (capturing its English signature beforehand so steady frames stay on the zero-rescan,
  zero-resize `ApplyForDraw` fast path), restores exact original English bytes on `PostDraw`, and
  clears without translating in `Refresh()`, so ItemVendorLocation, PandorasBox
  (`DisableKnownGlam`), AutoRetainer, and PennyPincher always read original English between frames.
- **HQ `\uE03C`, Collectible `\uE03D`, and stack-suffix preservation.** `ShopTextPolicy` peels
  leading PUA/bullet markers and trailing `\uE03C`, `\uE03D`, `x99`, `×5`, and `(3)` counts before
  lookup, re-appends the exact original suffix verbatim, and reserves suffix width during
  `FitColumnEllipsis` truncation so HQ badges are never clipped on narrow columns.

### Runtime data updates

The plugin uses `thewakingsands/ixion` raw EXD archives (`0a0000` SqPack files) as its single data source for overlay lookup, compatible native lookups, and Full Native game pages. `NativeRawDataStore` downloads and updates them under `<config>/native/raw/{cn,tc}/`.

`.github/workflows/data.yml` runs daily at 00:00 UTC+8, checks the latest `sdo-*.zip` (CN) and `userjoy-*.zip` (TC) assets in `thewakingsands/ixion`, and updates `manifest.json` on Sinophone's `data` release whenever a version or asset URL changes.

A fresh install downloads the needed ixion archive in the background when **Download data updates on load** is enabled (or when triggered manually from the **Data** tab). Downloads stage in unique per-run `.zip` and `.tmp` paths, release any live `NativeRawPageSource` for that variant before directory swap so open SqPack handles never block Windows moves, roll back and reopen on failure, and swap atomically after extraction and `ffxivgame.ver` validation. `NativeRawDataStore` exposes `ConsumeReloadRequest()` for `Plugin.OnTick`, which reloads `TranslationStore`, `NativeSurfaceLookup`, and `NativePageService` cleanly on the game thread while existing data keeps serving until the swap is ready.

- Both variants can be kept updated via **Download both language variants**. Loading the opposite variant into memory for fallback is opt-in via **Use fallback variant** (`UseFallbackVariant`).
- On a cold start or after a data update, `StartStoreLoad` runs `RawExdTranslationLoader.LoadFromDirectories` on a worker task (pairing the 33 sheet slots in `RawExdTranslationLoader.SheetSpecs` and script sheets `NativeSheetCatalog.IsScriptSheet` with the live client's `GameData.GetFile`), `SheetExtraction` slices live Lumina sheet reads across frames (~4 ms/frame budget on `Plugin.OnTick`), and `TranslationStore.Build` indexes the store off the main thread.
- `NativeSurfaceLookup` builds only the `SurfaceLookupSections` required by enabled `InGameText` surfaces (preserving cross-surface fallbacks). It pre-warms enabled `ExcelSheet<T>` handles off-thread (`SurfaceLookupExtraction.PreWarmSheets`), slices live row/RSV reads on `Plugin.OnTick` under the remaining time of the shared 4 ms `SheetReadBudget` (pausing while `_loadExtraction` is incomplete and resuming once extraction finishes), and executes pure off-thread building in `NativeSurfaceLookup.BuildFromSnapshot`, releasing each section's raw buffers as soon as its builder completes.
- The finished index is cached in `Sinophone.index.bin` in the plugin config directory. Cache keys include variant, fallback flag, conversion setting, client game version, client language, primary/fallback `NativeRawDataStore.SourceIdentity` (`<version>:<dat0-size>:<ticks>`), and `TranslationStore.IndexFormatVersion`. A hit skips raw EXD parsing, live sheet reads, and indexing.
- Only one parse may be in flight. A settings change or finished download cancels or supersedes the older task cleanly.

Two files hold the same configured sheet list: `SheetCatalog.Create` and `RawExdTranslationLoader.SheetSpecs`. If you add, remove, or rename a sheet in one, update the other in the same commit.

## Native UI

The native UI pipeline lives in `src/Sinophone.Native`, a plain `net10.0` library with no Dalamud
dependencies. It parses EXH schemas (including non-string column offsets via
`ExhSchema.TryGetColumnOffset`) and EXD pages. `ExdPageBuilder` filters rows and cells in shared
sheets: `FilterScriptRows` (using the 6-flag `ScriptRowClassifier`), `FilterChoiceRows`
(`GoldSaucerTalk`), `FilterNpcYellRows` (`NpcYell` via EXH `OutputType` col 4), and
`FilterFateEventCells` (`FateEvent` via `EventParameters[0..7].WidgetType`). It also merges
selected string slots (`MergeSelectedSlots`), builds bilingual pages (`BuildBilingualFromRaw`),
and ports strings across patch layouts (`PatchFromRawStrings`). `NativeProtection.Default` skips
blocked sheets (`WebURL`, `World`, and unlisted `TextCommand*` sheets such as `TextCommandParam`) and preserves live client bytes for protected
internal columns across `BuildRawPage`, `PatchFromRawStrings`, and `PrepareRawSheetFromSource`.
`NativePagePool` stores prepared pages in collision-free buckets (`NativePagePool.BucketFor`: `z`,
`b`, `f_<hex>`, and composite `m_<z|b>_...`) so row-filtered, slot-filtered, and bilingual builds
never overwrite each other.

`src/Sinophone/NativeUi` is the product layer. `NativeUiPolicy` maps all 38 `NativeComponent` page owners to static
sheets, script roots, `SheetSlotGroup` column splits for shared name/description sheets, and dynamic
future-patch sheet classification (`ClassifyDynamicSheet` / `ExpandDynamicSheets`).
`NativePageService` prepares enabled sheets from `NativeRawDataStore` (skipping language-agnostic or
stringless schemas via `!schema.HasLanguages || schema.StringColumns.Length == 0`), serves them
through `GameFileRedirectHook`, and keys the prepared pool by game version, variant, raw source
version, fallback version/flag, conversion, client language, and enabled rules. At startup,
`InstallEarly` loads the prepared cache and installs the file hook before `NativePageService.LockSession()`
and `NativeUiRuntime.BeginSession()` lock `NativePage` membership for the running game session.
Game-page edits stage behind **Apply game pages** (shown only when pending changes exist, while
**Rebuild cache** clears and rebuilds the pool). Clicking **Apply game pages** prepares the updated
page cache on disk for the next game launch without swapping live routes or flushing EXD caches
mid-session, and raises `RestartPending` whenever the prepared or configured `NativePage` set
differs from the running session. Switching between `NativePage` and non-`NativePage` modes takes
effect only after restarting the game, while switching between `Off`, `InGameText`, and `Overlay`
applies immediately (`ExdModule::ChangeLanguage` crashes mid-world; see
[docs/clientstructs.md](clientstructs.md)).
When fallback is enabled (`UseFallbackVariant`), `NativePageService` fills empty or untranslated
(`IsProbablyUntranslated`) cells from the fallback raw archive converted to the target script with
OpenCC (`NativeTextScript.ConvertLiterals`, including embedded `0xFF` branch strings inside
text-bearing conditional, switch, and ruby macros while leaving all other binary macros untouched).
When the primary archive trails live on a non-script sheet whose string column indices still match
while the fallback archive is layout-compatible, `NativePageService` prefers cross-patch row
patching so official primary translations are kept and fallback fills only missing cells. See
[docs/native-ui-alpha.md](native-ui-alpha.md) and [docs/component-coverage.md](component-coverage.md) for details.

`src/Sinophone/Display` is the surface model. `SurfaceRegistry` declares all 41 leaf surfaces across
3 categories (`StoryDialogue`, `NamesWorld`, `UiSystems`) and 10 expandable `SurfaceGroup` groups
(`Quests`, `Names`, `Items`, `Actions`, `Statuses`, `Map`, `Menus`, `Duties`, `ChatLog`, `Social`),
paired with `SurfaceCoverageCatalog` for automated coverage audits and doc-sync tests.
`SurfaceDescriptor.SupersededByPageSurface` links `Items`, `Menus`, and `ChatLog` to `OtherItemNames`,
`OtherMenus`, and `CombatAndLinkedChatLog` so runtime handlers and overlays yield cleanly when their
Full native sibling serves. `SurfaceDescriptor.SupportsBilingualPage` decouples bilingual EXD page support from
`SurfaceCategory.NamesWorld`, enabling bilingual pages on 8 name surfaces (`Quests`, `Nameplates`,
`Interactables`, `OtherItemNames`, `Actions`, `StatusNames`, `Map`, and `Duties`) while keeping `Talk`
speaker-name only. `ComponentGroupUiState` manages the ephemeral expand/collapse state of the 10
groups in the settings window. `ComponentPresets` provides 4 presets (including Hybrid
`Plugin-safe`) plus category- and group-level bulk mode, **Show English**, and **Quick toggle**
helpers, and `DisplayModeResolver` picks `NativePage`, `InGameText`, `Overlay`, or `Off`.
Configuration version 9 stores one `SurfacePreference` (`Mode`, `ShowEnglish`, `ShowQuickToggle`)
per surface, and `ConfigurationMigration.Migrate` upgrades saved versions 1–8 forward through v5, v6,
v7, v8, and v9 losslessly. Turning on `PageAllSheets` (**Replace every sheet**, in the developer
Testing → Native page sub-tab) overrides all per-surface settings and serves every compatible sheet
as a game page; enabling all components including `Others` achieves the same localized coverage
through the normal UI.

`NativeUiPolicy.ModeFor` is the runtime decision, and `NativeUiPolicy.GetSurfaceStatus` compares the
active session mode against the configured next-restart mode so each component row displays a
colored active-mode dot and an amber `[Restart]` badge when a `NativePage` change is pending
restart. Handlers ask `ModeFor` for the active mode, and `Claims` is true only when a page is
actually serving. `NativePageService` asks `PageRequested` before preparing rules. The Components
section hosts the presets and custom profiles bar, game-pages bar, a link to
[docs/component-coverage.md](component-coverage.md), the quick-toggle toolbar (master toggle, corner
selector, and conditional **Resume all**), and 3 category sections with expandable component groups
and an optional per-component **Quick toggle** column; the Data section hosts the raw EXD source
downloads and technical paths. The first-run window applies one of four component presets.
`ConfigurationMigration` maps saved versions 1–4 into version 5 once via `LegacyProperties`
(clearing legacy keys on save), then runs v6, v7, v8, and v9 migrations in order.
