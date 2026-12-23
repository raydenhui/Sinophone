# Component Coverage Reference

This guide explains what each of Sinophone's **41 translation components** covers in every display mode, how the **Show English** toggle behaves, and which components stay safe for other Dalamud plugins.

Open `/sinophone` → **Components** to pick a preset or adjust any category, group, or component. Components are organized into **3 categories** and **10 expandable groups** (16 top-level rows).

## Display Modes & Presets

Each component supports a subset of four display modes:

- **Full native (`NativePage`)**: Replaces the game's `.exd` sheet pages in memory via `GameFileRedirectHook`. Widest coverage and fastest rendering. Requires a CJK game font. Clicking **Apply game pages** updates unloaded and lazy-loaded (`RingBuffer`) sheets immediately; startup-loaded (`HashTable`) sheets refresh after a game restart. Other plugins reading those Excel sheets see Chinese text.
- **Compatible native (`InGameText`)**: Translates text inside the game's own UI windows on draw while leaving every Excel sheet untouched. Requires a CJK game font. Plugins reading Excel sheets always see English. On plugin-sensitive windows (selection dialogs, quest accept/result, Party Finder, Teleport, shops, and loot roll), Sinophone swaps text on `PreDraw` and restores the exact original English bytes on `PostDraw`.
- **Overlay (`Overlay`)**: Draws Chinese in Sinophone's own ImGui windows (`OverlayWindow` or `ItemNameWindow`) using a Windows font. Needs no game font setup and touches neither game data nor game UI nodes.
- **Off (`Off`)**: Leaves the surface untouched.
- **Covered by full native**: Shown as a disabled status on window-scoped Compatible native components (`Items`, `Menus`, and `ChatLog`) when their Full native sibling (`OtherItemNames`, `OtherMenus`, or `CombatAndLinkedChatLog`) is set to **Full native** (or when developer `PageAllSheets` is on). The sibling already replaces the underlying sheet game-wide, so the runtime handler yields automatically with zero double-translation.

### Presets

| Preset | Full native | Compatible native | Overlay | Off / Covered | Plugin compatibility & notes |
| --- | ---: | ---: | ---: | ---: | --- |
| **Plugin-safe (Hybrid)** *(default)* | 12 | 24 | 0 | 5 Off | Uses Compatible native for all 24 supported surfaces, Full native for 12 Tier-3 safe page-only components, and leaves the 5 Tier-1/2 sensitive page-only components (`OtherItemNames`, `Voyages`, `OtherMenus`, `CombatAndLinkedChatLog`, `Others`) Off. |
| **Story-focused (Plugin-safe)** | 6 | 14 | 0 | 21 Off | Uses Full native for 6 story-critical components (`Talk`, `Subtitle`, `ChatBubbles`, `BattleTalk`, `CodexAndNotes`, `OverworldActivities`) and Compatible native for 14 core world/gameplay components (`Selection`, `Quests`, `QuestDetails`, `Nameplates`, `Interactables`, `Items`, `ItemDescriptions`, `Actions`, `ActionDescriptions`, `StatusNames`, `StatusDescriptions`, `Map`, `Duties`, `DutyDescriptions`). Keeps plugin-sensitive sheets English. |
| **Full Chinese** | 38 | 0 | 0 | 3 Covered | Enables Full native on all 38 page-capable components and clears **Show English** to Chinese-only. Best when not using English-matching plugins. `Items`, `Menus`, and `ChatLog` are covered by their Full native siblings. |
| **Overlay only (No font mod)** | 0 | 0 | 3 | 38 Off | Uses Overlay for `Talk`, `Subtitle`, and `Items`. Works with the default game font and never modifies game data or UI nodes. |

## Show English Behavior

When **Show English** is off, translated names appear as Chinese only (`中文`). When **Show English** is on, supported short names appear as `中文 (English)` so you can read Chinese while still recognizing English callouts, market searches, and guides.

Ten components have a **Show English** toggle (`Talk`, `Quests`, `Nameplates`, `Interactables`, `Items`, `OtherItemNames`, `Actions`, `StatusNames`, `Map`, and `Duties`), plus `BattleTalk` follows `Talk`'s speaker-name setting:

- **Overlay mode**:
  - `Talk`: Formats the speaker name header as `中文 (English)` when **Show speaker name** is on; dialogue body text is always Chinese only, and masked names (`???`) omit English.
  - `Items`: `ItemNameWindow` draws the Chinese name followed by `(English)` on the same line in `ItemNameOriginalColor`.
- **Compatible native (`InGameText`) mode**:
  - `Talk` and `BattleTalk`: Both format speaker names via `Talk`'s **Show speaker name** and **Show English** switches (`中文 (English)`).
  - `Items`: `ItemDetail` shows `中文 (English)` on one line and wraps to `中文\n(English)` on two lines when the combined line is wider than the tooltip. `MiragePrismPrismItemDetail`, vendor shops, glamour crystallize, and `NeedGreed` loot roll keep HQ (`\uE03C`), Collectible (`\uE03D`), and stack suffixes outside the brackets (`中文 (English) x99`).
  - `Nameplates` and `Interactables`: Overhead nameplates (including NPC titles) and target/focus/enemy HUDs show `中文 (English)`, preserving level prefixes and enemy letter suffixes (`A..Z`) outside the brackets.
  - `Quests`, `Actions`, `StatusNames`, `Map`, and `Duties`: Show `中文 (English)` on short names while keeping descriptions, quest objectives, weather descriptions, and `ExVersion` tabs Chinese only.
- **Full native (`NativePage`) mode**:
  - Eight components build bilingual EXD pages (`SupportsBilingualPage = true`): `Quests`, `Nameplates`, `Interactables`, `OtherItemNames`, `Actions`, `StatusNames`, `Map`, and `Duties`. Changing **Show English** on these marks game pages as pending (**Apply game pages**).
  - `Talk` (and `BattleTalk`): Dialogue sheets are not built bilingual, but `TalkHandler` and `BattleTalkHandler` still format speaker names according to `Talk`'s **Show speaker name** and **Show English** settings (except when developer `PageAllSheets` is on).
  - `Items` vs `OtherItemNames`: When `OtherItemNames` is in **Full native**, `Items`'s **Show English** checkbox is disabled and `OtherItemNames` owns bilingual formatting for `Item`, `EventItem`, and `McGuffinUIData` pages. The **Items & Shops** group checkbox automatically targets whichever sibling is active.
  - Developer `PageAllSheets` override: Disables **Show English** checkboxes in the Components table and stops `TalkHandler`/`BattleTalkHandler` speaker formatting, while bilingual EXD pages still use their saved `ShowEnglish` flags.

## Master Component Matrix

<!-- begin:master-matrix -->
| Category | Group | ID | Component | Modes | Full Chinese | Plugin-safe | Story-focused | Overlay only | Show English | Plugin-Safe Tier |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Story & Dialogue | — | `Talk` | Talk | Off, Full native, Compatible native, Overlay | Full native | Compatible native | Full native | Overlay | Yes (speaker name) | Tier 3 (Safe) |
| Story & Dialogue | — | `Subtitle` | Subtitles | Off, Full native, Compatible native, Overlay | Full native | Compatible native | Full native | Overlay | No | Tier 3 (Safe) |
| Story & Dialogue | — | `ChatBubbles` | Chat bubbles | Off, Full native, Compatible native | Full native | Compatible native | Full native | Off | No | Tier 3 (Safe) |
| Story & Dialogue | — | `BattleTalk` | Battle talk | Off, Full native, Compatible native | Full native | Compatible native | Full native | Off | Follows Talk | Tier 1/2 (Sensitive) |
| Story & Dialogue | — | `Selection` | Selection | Off, Full native, Compatible native | Full native | Compatible native | Compatible native | Off | No | Tier 1/2 (Sensitive) |
| Story & Dialogue | Quests & Journal | `Quests` | Quest names | Off, Full native, Compatible native | Full native | Compatible native | Compatible native | Off | Yes | Tier 1/2 (Sensitive) |
| Story & Dialogue | Quests & Journal | `QuestDetails` | Journal & objectives | Off, Full native, Compatible native | Full native | Compatible native | Compatible native | Off | No | Tier 1/2 (Sensitive) |
| Story & Dialogue | Quests & Journal | `CodexAndNotes` | Codex, lore & activity notes | Off, Full native, Compatible native | Full native | Compatible native | Full native | Off | No | Tier 3 (Safe) |
| Story & Dialogue | Quests & Journal | `OverworldActivities` | FATEs, leves & field events | Off, Full native | Full native | Full native | Full native | Off | No | Tier 3 (Safe) |
| Names & World | Names & Entities | `Nameplates` | NPC & enemy nameplates | Off, Full native, Compatible native | Full native | Compatible native | Compatible native | Off | Yes | Tier 1/2 (Sensitive) |
| Names & World | Names & Entities | `Interactables` | World objects & interactables | Off, Full native, Compatible native | Full native | Compatible native | Compatible native | Off | Yes | Tier 1/2 (Sensitive) |
| Names & World | Names & Entities | `MinionsAndPets` | Minions & pets | Off, Full native, Compatible native | Full native | Compatible native | Off | Off | No | Tier 1/2 (Sensitive) |
| Names & World | Names & Entities | `CollectibleNames` | Mounts, fashion & titles | Off, Full native, Compatible native | Full native | Compatible native | Off | Off | No | Tier 1/2 (Sensitive) |
| Names & World | Items & Shops | `Items` | Item tooltips & shop names | Off, Compatible native, Overlay | Covered by full native | Compatible native | Compatible native | Overlay | Yes | Tier 1/2 (Sensitive) |
| Names & World | Items & Shops | `OtherItemNames` | All item lists & windows | Off, Full native | Full native | Off | Off | Off | Yes | Tier 1/2 (Sensitive) |
| Names & World | Items & Shops | `ItemDescriptions` | Item tooltip descriptions | Off, Full native, Compatible native | Full native | Compatible native | Compatible native | Off | No | Tier 3 (Safe) |
| Names & World | Items & Shops | `ItemCategories` | Item categories, dyes & catalogs | Off, Full native | Full native | Full native | Off | Off | No | Tier 3 (Safe) |
| Names & World | Items & Shops | `Shops` | Shops & vendors | Off, Full native, Compatible native | Full native | Compatible native | Off | Off | No | Tier 1/2 (Sensitive) |
| Names & World | Items & Shops | `CraftingLogs` | Crafting & gathering logs | Off, Full native | Full native | Full native | Off | Off | No | Tier 3 (Safe) |
| Names & World | Actions | `Actions` | Action names & tooltips | Off, Full native, Compatible native | Full native | Compatible native | Compatible native | Off | Yes | Tier 1/2 (Sensitive) |
| Names & World | Actions | `ActionDescriptions` | Action descriptions | Off, Full native, Compatible native | Full native | Compatible native | Compatible native | Off | No | Tier 3 (Safe) |
| Names & World | Actions | `ActionExtraSystems` | Job, attribute & special mode terms | Off, Full native | Full native | Full native | Off | Off | No | Tier 3 (Safe) |
| Names & World | Statuses & Buffs | `StatusNames` | Status names | Off, Full native, Compatible native | Full native | Compatible native | Compatible native | Off | Yes | Tier 1/2 (Sensitive) |
| Names & World | Statuses & Buffs | `StatusDescriptions` | Status descriptions | Off, Full native, Compatible native | Full native | Compatible native | Compatible native | Off | No | Tier 3 (Safe) |
| Names & World | Map & Voyages | `Map` | Place names & map | Off, Full native, Compatible native | Full native | Compatible native | Compatible native | Off | Yes | Tier 1/2 (Sensitive) |
| Names & World | Map & Voyages | `MapExtras` | World, travel & marker labels | Off, Full native | Full native | Full native | Off | Off | No | Tier 3 (Safe) |
| Names & World | Map & Voyages | `Voyages` | Submersible & airship voyages | Off, Full native | Full native | Off | Off | Off | No | Tier 1/2 (Sensitive) |
| UI & Systems | Menus & Guides | `Menus` | Character & system menus | Off, Compatible native | Covered by full native | Compatible native | Off | Off | No | Tier 1/2 (Sensitive) |
| UI & Systems | Menus & Guides | `OtherMenus` | Other menus, UI labels & lobby | Off, Full native | Full native | Off | Off | Off | No | Tier 1/2 (Sensitive) |
| UI & Systems | Menus & Guides | `Guides` | Tutorials, guides & help | Off, Full native | Full native | Full native | Off | Off | No | Tier 3 (Safe) |
| UI & Systems | Duties & Contents | `Duties` | Duty & roulette names | Off, Full native, Compatible native | Full native | Compatible native | Compatible native | Off | Yes | Tier 1/2 (Sensitive) |
| UI & Systems | Duties & Contents | `DutyDescriptions` | Duty Finder & challenge descriptions | Off, Full native, Compatible native | Full native | Compatible native | Compatible native | Off | No | Tier 3 (Safe) |
| UI & Systems | Duties & Contents | `DutyExtraDetails` | Field ops, Cosmic, Firmament & PvP | Off, Full native | Full native | Full native | Off | Off | No | Tier 3 (Safe) |
| UI & Systems | Duties & Contents | `Achievements` | Achievements | Off, Full native | Full native | Full native | Off | Off | No | Tier 3 (Safe) |
| UI & Systems | Chat Log | `ChatLog` | System & story chat messages | Off, Compatible native | Covered by full native | Compatible native | Off | Off | No | Tier 1/2 (Sensitive) |
| UI & Systems | Chat Log | `CombatAndLinkedChatLog` | Combat log, linked lines & log settings | Off, Full native | Full native | Off | Off | Off | No | Tier 1/2 (Sensitive) |
| UI & Systems | Social & Lifestyle | `Social` | Emotes, FC & Grand Company | Off, Full native | Full native | Full native | Off | Off | No | Tier 3 (Safe) |
| UI & Systems | Social & Lifestyle | `Housing` | Housing & Island Sanctuary | Off, Full native | Full native | Full native | Off | Off | No | Tier 3 (Safe) |
| UI & Systems | Social & Lifestyle | `Portraits` | Portraits, plates & GPose | Off, Full native | Full native | Full native | Off | Off | No | Tier 3 (Safe) |
| UI & Systems | Social & Lifestyle | `GoldSaucer` | Gold Saucer & minigames | Off, Full native | Full native | Full native | Off | Off | No | Tier 3 (Safe) |
| UI & Systems | — | `Others` | Others (Remaining sheets) | Off, Full native | Full native | Off | Off | Off | No | Tier 1/2 (Sensitive) |
<!-- end:master-matrix -->

## Detailed Coverage by Category

### Story & Dialogue

<!-- surface:Talk -->
#### Talk (`Talk`)
- **Description:** Main story, sidequest, and NPC dialogue boxes and speaker names.
- **Game UI covered:**
  - *Compatible native:* `Talk` (`AddonTalk`) pre-layout `AtkValue[0]` (body) and `AtkValue[1]` (speaker) via `TalkHandler`, covering `DefaultTalk`, `GimmickTalk`, `GimmickBill`, `GuildleveAssignmentTalk`, `CraftLeveTalk`, `SnipeTalk`, `WKSText`, `AnimaWeapon5SpiritTalkParam`, `AnimaWeaponFUITalkParam`, `GoldSaucerTalk`, `FateEvent`, `ContentTalk`, and script dialogue sheets.
  - *Full native:* Replaces those static sheets, Dialogue rows of `GoldSaucerTalk`/`FateEvent`, and Dialogue rows across all 10 dialogue script roots (`quest/`, `story/`, `opening/`, `cut_scene/`, `dungeon/`, `raid/`, `warp/`, `content/`, `leve/`, `guild_order/`; `custom/` and `transport/` stay on `Selection`/`OtherMenus` so automation menus remain English). `TalkHandler` also stays active (unless `PageAllSheets` is on) to translate missed lines and format speaker names.
  - *Overlay:* `OverlayWindow` drawn above the Talk box.
- **What changes when enabled:** NPC dialogue renders in Chinese with CJK line wrapping. In Compatible native, `TalkHandler` restores caller `AtkValue` pointers immediately after layout and `ChatLogRestorer` keeps the Story chat log in English. If a line cannot fit in the game box, it falls back to `OverlayWindow`.
- **Show English:** **OFF** shows Chinese speaker names only (dialogue body is always Chinese only). **ON** shows `中文 (English)` for speaker names when **Show speaker name** is enabled; masked names (`???`) stay Chinese only. Applies in Overlay, Compatible native, and Full native (except `PageAllSheets`).

<!-- surface:Subtitle -->
#### Subtitles (`Subtitle`)
- **Description:** Cutscene and voiced movie subtitle bands.
- **Game UI covered:**
  - *Compatible native:* `TalkSubtitle` (`AddonTalkSubtitle`) via `TalkHandler` (cutscene script lines from `cut_scene/` and `dungeon/`).
  - *Full native:* Replaces `MovieSubtitle`, `MovieSubtitle500`, `MovieSubtitleVoyage`, `CutsceneName`, and Dialogue rows of `cut_scene/` and `dungeon/` scripts.
  - *Overlay:* Bottom-anchored `OverlayWindow`.
- **What changes when enabled:** Cutscene subtitles appear in Chinese. Compatible native swaps `AtkValue[0]` pre-layout and restores caller values, falling back to `OverlayWindow` if needed.
- **Show English:** Not applicable (subtitles are always Chinese only).

<!-- surface:ChatBubbles -->
#### Chat bubbles (`ChatBubbles`)
- **Description:** Overhead NPC speech bubbles and field mini-talk balloons.
- **Game UI covered:**
  - *Compatible native:* `NpcYellBalloon.OpenBalloon` detour (`NpcYell` `ShowBalloon` rows) and `_MiniTalk` (`AddonMiniTalk` bubbles from `Balloon` and script lines) via `ChatBubbleHandler`.
  - *Full native:* Replaces `Balloon`, `ChatBubbleSampeTextList`, `ChatBubbleType`, ChatBubbles rows of `NpcYell`, and Balloon rows of `quest/`/`story/`/`opening/` scripts.
  - *Overlay:* Not supported.
- **What changes when enabled:** Speech bubbles above NPC heads appear in Chinese and resize to fit CJK text (`BubbleLayout.FitTo`). `ChatLogRestorer` keeps yell lines English in chat.
- **Show English:** Not applicable (chat bubbles are always Chinese only).

<!-- surface:BattleTalk -->
#### Battle talk (`BattleTalk`)
- **Description:** Duty boss shouts, dungeon narration, and battle callout banners.
- **Game UI covered:**
  - *Compatible native:* `_BattleTalk` via `UIModule` vtable hooks (`ShowBattleTalk`, `ShowBattleTalkImage`, `ShowBattleTalkSound`) in `BattleTalkHandler`, covering `NpcYell` (`ShowBattleTalk`), `InstanceContentTextData`, `MassivePcContentTextData`, `PublicContentTextData`, `ContentTalk`, and `quest/` `_QIB_` battle lines.
  - *Full native:* Replaces those static sheets (BattleTalk rows of `NpcYell`) and BattleTalk rows of `quest/`/`story/`/`opening/` scripts. `BattleTalkHandler` stays active (unless `PageAllSheets` is on) to format speaker names and translate missed lines.
  - *Overlay:* Not supported.
- **What changes when enabled:** Boss callouts and duty NPC banners render in Chinese in the game's top-of-screen box while keeping Excel sheets original in Compatible native (`ChatLogRestorer` restores yell chat lines).
- **Show English:** No dedicated toggle. Speaker names follow **Talk**'s **Show speaker name** and **Show English** settings (**OFF** shows Chinese only; **ON** shows `中文 (English)`) in both Compatible native and Full native (except `PageAllSheets`).

<!-- surface:Selection -->
#### Selection (`Selection`)
- **Description:** NPC choice lists, Yes/No prompts, OK dialogs, and cutscene choices.
- **Game UI covered:**
  - *Compatible native:* `SelectYesno`, `DifficultySelectYesNo`, `SelectString`, `SelectIconString`, `SelectOk`, and `CutSceneSelectString` via `SelectionDialogHandler` (`Warp`, `WarpLogic`, `CustomTalk`, `PointMenu`, `PointMenuString`, `HalloweenNpcSelect`, `GimmickYesNo`, `GoldSaucerTalk`, `FateEvent`, `Addon`/`Error`/`Lobby` templates, and script choices).
  - *Full native:* Replaces `Warp`, `WarpLogic`, `CustomTalk`, `PreHandler`, `PointMenu`, `PointMenuString`, `HalloweenNpcSelect`, `GimmickYesNo`, `EventPathMove`, `OpenContentCandidateName`, choice rows of `GoldSaucerTalk`/`FateEvent`, and Selection rows across all 13 selection script roots (`system/` plus row-filtered story/menu/shop roots). `SelectionDialogHandler` stays active as a fallback (unless `PageAllSheets` is on) for unpaged `Addon` prompts when `OtherMenus` is off.
  - *Overlay:* Not supported.
- **What changes when enabled:** Prompts and option buttons display in Chinese. In Compatible native, `SelectionDialogHandler` swaps nodes on `PreDraw` and **restores original English on `PostDraw`** so automation plugins (TextAdvance, Questionable, AutoDuty) always read English between frames.
- **Show English:** Not applicable (selection prompts and options are always Chinese only).

#### Group: Quests & Journal

<!-- surface:Quests -->
#### Quest names (`Quests`)
- **Description:** Quest titles, journal categories, MSQ guide names, and recommendations headings.
- **Game UI covered:**
  - *Compatible native:* `_ToDoList`, `Journal`, quest/leve-hosted `JournalDetail`, `JournalAccept`, `JournalResult`, `ScenarioTree` (MSQ Guide HUD), and `RecommendList` (Recommendations) via `QuestHandler` (`Quest`, `Leve` names, `JournalCategory`, `JournalGenre`, `JournalSection`, `PlaceName` region headers, and static `Addon` journal chrome).
  - *Full native:* Replaces `Quest` (name col 0; internal script columns `1, 50..149` protected), `CompleteJournal`, `CompleteJournalCategory`, `JournalCategory`, `JournalGenre`, and `JournalSection`. (`CompleteJournal` stays on `Quests` because VFXEditor reads it directly.)
  - *Overlay:* Not supported.
- **What changes when enabled:** Quest titles and journal headings display in Chinese. In Compatible native, `JournalAccept` and `JournalResult` **restore English on `PostDraw`** for quest plugins; `_ToDoList`, `Journal`, quest-hosted `JournalDetail`, `ScenarioTree`, and `RecommendList` use persistent display swaps while keeping `Quest` EXD bytes English.
- **Show English:** **OFF** *(default)* shows Chinese quest names only. **ON** shows `中文 (English)` in both Compatible native and Full native (`Quest` col 0).

<!-- surface:QuestDetails -->
#### Journal & objectives (`QuestDetails`)
- **Description:** Quest journal summaries, step objectives, and todo-list instructions.
- **Game UI covered:**
  - *Compatible native:* `_ToDoList` (including duty/Cosmic objectives from `InstanceContentTextData`, `MassivePcContentTextData`, `PublicContentTextData`, and `WKSMissionText`), `Journal`, quest/leve-hosted `JournalDetail` (including static `Addon` section headings and buttons; `JournalAccept`/`JournalResult` buttons stay English), `JournalAccept`, and `JournalResult` via `QuestHandler` (`quest/*` `_TODO_`/`_SEQ_` scripts, `Leve` descriptions, and duty objectives).
  - *Full native:* Replaces `ContentTodo`, `MassivePcContentTodo`, `QuestCustomTodo`, `WKSMissionToDo` (zero-string reference sheets skipped when stringless), `GimmickBill`, and `Quest | Ui` rows of `quest/`/`story/`/`opening/` scripts.
  - *Overlay:* Not supported.
- **What changes when enabled:** Quest step instructions and journal paragraphs appear in Chinese. In Compatible native, `JournalAccept` and `JournalResult` **restore English on `PostDraw`**; quest scripts stay English in game memory for automation plugins.
- **Show English:** Not applicable (journal and objective text is always Chinese only).

<!-- surface:CodexAndNotes -->
#### Codex, lore & activity notes (`CodexAndNotes`)
- **Description:** Unending Codex, Field Notes, Variant Dungeon records, Wondrous Tails, New Game+, relic notes, and loading tips.
- **Game UI covered:**
  - *Compatible native:* `AkatsukiNote` (The Unending Codex), `WeeklyBingo` (Wondrous Tails), `MYCWarResultNotebook` (Field Record), `VVDNotebook` (Variant Dungeon Survey Record), `MKDLoreBook` (Occult Crescent Field Notes), `QuestRedo` (New Game+), and `RelicNoteBook` (Trials of the Braves) via `CodexHandler` (`AkatsukiNoteString`, `MYCWarResultNotebook` cols 9/10, `VVDNotebookContents`, `VVDNotebookSeries`, `VVDVoteRouteLabel`, `MKDLore`, `WeeklyBingoText`, `QuestRedoChapterUI*`, `RelicNoteCategory`, and static `Addon` labels).
  - *Full native:* Replaces Tier-3 safe sheets: `AkatsukiNoteString`, `MYCWarResultNotebook` (col 8 protected), `VVDNotebookContents`, `VVDNotebookSeries`, `VVDVoteRouteLabel`, `MKDLore`, `WeeklyBingoText`, `QuestRedoChapterUI*`, `QuestChapter`, `QuestSelectTitle`, `DeliveryQuest`, `LegacyQuest`, `ScenarioType`, `QuestRewardOther`, `ScenarioTreeTips*`, `PhantomWeaponExTodo*`, `RelicNoteCategory`, and `LoadingTips*`.
  - *Overlay:* Not supported.
- **What changes when enabled:** Codex articles, lore notebooks, New Game+ chapter lists, and Wondrous Tails tasks display in Chinese. In Compatible native, `CodexHandler` swaps text on `PreDraw` without modifying EXD pages and restores English on hide, close, disable, or dispose. Full native also covers loading tips and remaining static note sheets.
- **Show English:** Not applicable.

<!-- surface:OverworldActivities -->
#### FATEs, leves & field events (`OverworldActivities`)
- **Description:** FATEs, guildleves, guildhests, tribal quests, hunting logs, sightseeing logs, and field duties.
- **Game UI covered:**
  - *Compatible native:* Not supported (Full native only).
  - *Full native:* Replaces Tier-3 safe sheets: `Leve`, `LeveAssignmentType`, `LeveClient`, `LeveString`, `GuildleveAssignment`, `GuildOrder`, `Fate`, `DynamicEvent*`, `BeastTribe`, `BeastReputationRank`, `MonsterNote`, `SkyIsland2Mission*`, `Snipe` (cols 11..14 protected), and `Adventure`.
  - *Overlay:* Not supported.
- **What changes when enabled:** FATE banners, leve descriptions, tribal rank labels, hunting logs, and sightseeing entries appear in Chinese via native game pages. Safe to enable in **Plugin-safe**.
- **Show English:** Not applicable.

---

### Names & World

#### Group: Names & Entities

<!-- surface:Nameplates -->
#### NPC & enemy nameplates (`Nameplates`)
- **Description:** Overhead NPC and enemy nameplates (including NPC titles) plus target, focus-target, and enemy list HUD names.
- **Game UI covered:**
  - *Compatible native:* `NamePlate` (via Dalamud `INamePlateGui`) plus `_TargetInfo`, `_TargetInfoMainTarget`, `_TargetInfoTargetTarget`, `_FocusTargetInfo`, and `_EnemyList` via `NamePlateNameWriter` and `TargetHudHandler` (`ENpcResident` name + `Title`, `BNpcName`, `SnipeTalkName`). Player names and retainers are never touched.
  - *Full native:* Replaces `ENpcResident`, `BNpcName`, and `SnipeTalkName` EXD pages.
  - *Overlay:* Not supported.
- **What changes when enabled:** Visible NPC names, NPC titles (such as `<Mender>`), and enemy names render in Chinese on nameplates and target HUDs. In Compatible native, Excel name sheets stay English for combat/tracking plugins.
- **Show English:** **OFF** shows Chinese only. **ON** *(default)* shows `中文 (English)` on nameplates, target HUDs (keeping level prefixes and enemy letters `A..Z` outside brackets), and Full native `ENpcResident`/`BNpcName`/`SnipeTalkName` [0].

<!-- surface:Interactables -->
#### World objects & interactables (`Interactables`)
- **Description:** World objects, summoning bells, doors, treasure coffers, aetherytes, and gathering points on nameplates and target HUDs.
- **Game UI covered:**
  - *Compatible native:* `NamePlate` and target HUDs (`_TargetInfo*`, `_FocusTargetInfo`, `_EnemyList`) for `EventObj`, `Treasure`, `Aetheryte`, and `GatheringPoint` objects via `NamePlateNameWriter` and `TargetHudHandler` (`EObjName`, `Treasure`, `GatheringPointName`).
  - *Full native:* Replaces `EObjName` and `Treasure` EXD pages.
  - *Overlay:* Not supported.
- **What changes when enabled:** Interactable world objects, coffers, and gathering nodes show Chinese names while keeping `EObjName` English for navigation plugins in Compatible native.
- **Show English:** **OFF** shows Chinese only. **ON** *(default)* shows `中文 (English)` in Compatible native and Full native (`EObjName` [0], `Treasure` [0]).

<!-- surface:MinionsAndPets -->
#### Minions & pets (`MinionsAndPets`)
- **Description:** Minion and pet nameplates, target HUDs, hotbar tooltips, and the Minion Guide window.
- **Game UI covered:**
  - *Compatible native:* `NamePlate`, target HUDs (`_TargetInfo*`, `_FocusTargetInfo`, `_EnemyList`), `MinionNoteBook` (`CollectibleHandler`), and hotbar `ActionDetail` tooltips (`DetailKind.Companion` via `ActionStatusHandler`). Skips player Chocobo companions (`BattleNpcSubKind.Buddy`).
  - *Full native:* Replaces `Companion`, `CompanionMove`, `CompanionTransient`, `Pet`, `PetMirage`, `MinionRace`, and `MinionSkillType`.
  - *Overlay:* Not supported.
- **What changes when enabled:** Summoned minions, job pets, Minion Guide entries, and minion hotbar tooltips display in Chinese. Compatible native keeps `Companion`/`Pet` EXD data English for plugins such as PetRenamer.
- **Show English:** Not applicable (minion and pet names are always Chinese only).

<!-- surface:CollectibleNames -->
#### Mounts, fashion & titles (`CollectibleNames`)
- **Description:** Mounts, fashion accessories, titles, character profile race/clan/deity/online status, and mount/fashion hotbar tooltips.
- **Game UI covered:**
  - *Compatible native:* `MountNoteBook`, `OrnamentNoteBook`, `TitleList`, `CharacterTitle` (`CollectibleHandler`), profile fields on `Character`/`CharacterStatus`/`CharacterInspect` (`MenuChromeHandler`), and hotbar `ActionDetail` tooltips (`DetailKind.Mount`, `DetailKind.Ornament` via `ActionStatusHandler`).
  - *Full native:* Replaces `Mount` (cols 18..20 protected), `MountTransient`, `Ornament`, `OrnamentTransient`, `Race`, `Tribe`, `GuardianDeity`, `Title`, and `OnlineStatus`.
  - *Overlay:* Not supported.
- **What changes when enabled:** Mount/fashion guides, titles, character examine/profile details, and hotbar tooltips appear in Chinese. Compatible native keeps `Mount`/`Ornament` EXD data English for plugins such as CustomizePlus.
- **Show English:** Not applicable (collectible names are always Chinese only).

#### Group: Items & Shops

<!-- surface:Items -->
#### Item tooltips & shop names (`Items`)
- **Description:** Hovered item tooltips, glamour dresser tooltips, vendor/exchange item rows, glamour crystallize, and loot roll item names.
- **Game UI covered:**
  - *Compatible native:* `ItemDetail`, `MiragePrismPrismItemDetail` (`ItemNameHandler`), plus item rows in `Shop`, `InclusionShop`, `ShopExchangeCurrency`, `ShopExchangeItem`, `CollectablesShop`, `GrandCompanyExchange`, `FreeCompanyCreditShop`, `DisposalShop`, `LotteryExchangeShop`, `FittingShop`, `MiragePrismPrismBoxCrystallize`, and `NeedGreed` (`ShopHandler`).
  - *Full native:* Covered by sibling **All item lists & windows** (`OtherItemNames`). When `OtherItemNames` is in Full native, this row shows **Covered by full native** and its handlers/overlay yield automatically.
  - *Overlay:* `ItemNameWindow` floating above the mouse cursor when hovering items.
- **What changes when enabled:** Hovered tooltips, shop item lists, and loot rolls show Chinese item names while keeping `Item` and `EventItem` Excel sheets English for inventory/market/crafting plugins. All shop, crystallize, and `NeedGreed` addons **restore original English on `PostDraw`** and preserve HQ (`\uE03C`), Collectible (`\uE03D`), and stack suffixes.
- **Show English:** **OFF** shows Chinese only. **ON** *(default)* shows `中文 (English)` in `ItemNameWindow`, `ItemDetail` (wrapping to `中文\n(English)` if wider than the tooltip), `MiragePrismPrismItemDetail`, shops, and `NeedGreed`. Disabled when superseded by `OtherItemNames`.

<!-- surface:OtherItemNames -->
#### All item lists & windows (`OtherItemNames`)
- **Description:** Game-wide `Item`, `EventItem`, and `McGuffinUIData` names across inventory, Armoury Chest, retainers, Market Board, crafting lists, and mail.
- **Game UI covered:**
  - *Compatible native:* Not supported (Full native only; use **Item tooltips & shop names** for plugin-safe Compatible native).
  - *Full native:* Replaces `Item` name/singular/plural slots `[0, 1, 3]` (leaving description slot `[2]` to `ItemDescriptions`), `EventItem`, and `McGuffinUIData` globally. Supersedes `Items`.
  - *Overlay:* Not supported.
- **What changes when enabled:** Every item name across the entire client renders in Chinese. Because `Item` and `EventItem` are read by many plugins (InventoryTools, GatherBuddy, Artisan, MarketBoard), this component stays **Off** in **Plugin-safe**.
- **Show English:** **OFF** shows Chinese only. **ON** *(default)* builds bilingual `中文 (English)` EXD pages for `Item` `[0, 3]`, `EventItem` `[0, 2]`, and `McGuffinUIData` `[0]`.

<!-- surface:ItemDescriptions -->
#### Item tooltip descriptions (`ItemDescriptions`)
- **Description:** Hovered item tooltip descriptions and key-item help text.
- **Game UI covered:**
  - *Compatible native:* `ItemDetail` and `MiragePrismPrismItemDetail` description nodes via `ItemNameHandler` (`Item` slot 2, `EventItemHelp` slot 0).
  - *Full native:* Replaces `Item` description slot `[2]` (via `SlotGroups`) and `EventItemHelp`.
  - *Overlay:* Not supported.
- **What changes when enabled:** Item flavor text, effect descriptions, and key-item help text display in Chinese with automatic vertical tooltip reflow and suffix splicing.
- **Show English:** Not applicable (descriptions are always Chinese only).

<!-- surface:ItemCategories -->
#### Item categories, dyes & catalogs (`ItemCategories`)
- **Description:** Item search/UI categories, dyes, eyewear, chocobo barding, orchestrion rolls, Triple Triad cards, and furnishing catalogs.
- **Game UI covered:**
  - *Compatible native:* Not supported (Full native only).
  - *Full native:* Replaces Tier-3 safe sheets: `Stain`, `Glasses`, `GlassesStyle`, `BuddyEquip`, `EurekaAetherItem`, `DeepDungeonItem`, `DeepDungeonEquipment`, `Orchestrion`, `OrchestrionCategory`, `TripleTriadCard`, `TripleTriadCardType`, `EventItemCategory`, `ItemSearchCategory`, `ItemSeries`, `ItemSpecialBonus`, `ItemUICategory`, `CabinetSubCategory`, `MYCTemporaryItemUICategory`, `FurnitureCatalogCategory`, and `YardCatalogCategory`.
  - *Overlay:* Not supported.
- **What changes when enabled:** Dye names, orchestrion roll titles/descriptions, Triple Triad cards, and item category labels appear in Chinese via native game pages. Safe to enable in **Plugin-safe**.
- **Show English:** Not applicable.

<!-- surface:Shops -->
#### Shops & vendors (`Shops`)
- **Description:** Vendor shop titles, category tabs, currency exchange headers, and shop prompts.
- **Game UI covered:**
  - *Compatible native:* `Shop`, `InclusionShop`, `ShopExchangeCurrency`, `ShopExchangeItem`, `CollectablesShop`, `GrandCompanyExchange`, `FreeCompanyCreditShop`, `DisposalShop`, `LotteryExchangeShop`, and `FittingShop` via `ShopHandler` (`ShopLookup` indexing all 17 shop sheets).
  - *Full native:* Replaces all 17 shop EXD sheets (`GilShop`, `SpecialShop*`, `TopicSelect`, `CollectablesShop*`, `DisposalShop*`, `FccShop`, `GCShopItemCategory`, `InclusionShop*`, `LotteryExchangeShop` [col 129 protected], `FittingShop*`, `TomestoneConvert`) and `Ui` rows of `shop/*` scripts.
  - *Overlay:* Not supported.
- **What changes when enabled:** Shop window titles, exchange categories, and vendor headers appear in Chinese. In Compatible native, all 10 vendor addons **restore original English on `PostDraw`** for vendor/automation plugins.
- **Show English:** Not applicable (shop labels are always Chinese only).

<!-- surface:CraftingLogs -->
#### Crafting & gathering logs (`CraftingLogs`)
- **Description:** Crafting and gathering logs, master recipe books, company workshop drafts, custom deliveries, and fishing log entries.
- **Game UI covered:**
  - *Compatible native:* Not supported (Full native only).
  - *Full native:* Replaces Tier-3 safe sheets: `SecretRecipeBook`, `RecipeSubCategory`, `NotebookDivision*`, `CompanyCraft*`, `BankaCraftWorks`, `HugeCraftworksNpc`, `SharlayanCraftWorks`, `AnimaWeapon5Param`, `AnimaWeapon5PatternGroup`, `ValentionSweets*`, `Spearfishing*`, `AquariumWater`, and `FishParameter` (col 0 `Text` only; Dawntrail lure cols `1..3` stay English for `AutoHook` and `GatherBuddyReborn`).
  - *Overlay:* Not supported.
- **What changes when enabled:** Recipe book tabs, gathering notebook divisions, custom delivery logs, workshop drafts, and fishing log details display in Chinese via native game pages. Safe to enable in **Plugin-safe**.
- **Show English:** Not applicable.

#### Group: Actions

<!-- surface:Actions -->
#### Action names & tooltips (`Actions`)
- **Description:** Action, trait, job, crafting, general, pet, buddy, company, and PvP action names across tooltips, menus, and cast bar.
- **Game UI covered:**
  - *Compatible native:* `ActionDetail`, `ActionMenu`, `_CastBar`, `AOZNotebook` (Blue Mage Spellbook), and `PvPCharacter` (`PvpProfile`) via `ActionStatusHandler` (`Action`, `Trait`, `ActionComboRoute`, `CraftAction`, `GeneralAction`, `BuddyAction`, `PetAction`, `CompanyAction`, `BgcArmyAction`, `ExtraCommand`, `PvPSelectTrait`, `MKDTrait`, `Perform`).
  - *Full native:* Replaces those action/trait sheets plus `ClassJob` and `EventAction` (name slot `[0]` on shared sheets via `SlotGroups`; protected internal columns on `ClassJob`, `Perform`, and `PerformGuideScore` stay untouched).
  - *Overlay:* Not supported.
- **What changes when enabled:** Hovered action tooltips, Actions & Traits lists, Blue Mage spells, PvP actions, and cast-bar skill names render in Chinese while keeping `Action`/`Trait`/`ClassJob` EXD pages English for combat/rotation plugins in Compatible native.
- **Show English:** **OFF** shows Chinese only. **ON** *(default)* shows `中文 (English)` across both Compatible native and Full native (`[0]` on action, trait, job, and sub-action sheets).

<!-- surface:ActionDescriptions -->
#### Action descriptions (`ActionDescriptions`)
- **Description:** Action, trait, crafting, general, pet, buddy, and Blue Mage tooltip descriptions.
- **Game UI covered:**
  - *Compatible native:* `ActionDetail` and `AOZNotebook` description nodes via `ActionStatusHandler` (`ActionTransient`, `ActionComboRouteTransient`, `BgcArmyActionTransient`, `AozActionTransient`, `TraitTransient`, `PvPSelectTraitTransient`, `PerformTransient`, plus slot 1 of `CraftAction`, `GeneralAction`, `BuddyAction`, `PetAction`, `CompanyAction`, `ExtraCommand`, and `MKDTrait`).
  - *Full native:* Replaces those `*Transient` sheets and description slot `[1]` of the 7 shared action sheets.
  - *Overlay:* Not supported.
- **What changes when enabled:** Tooltip effect descriptions display in Chinese with dynamic potency/recast/range parameter evaluation and vertical tooltip reflow.
- **Show English:** Not applicable (descriptions are always Chinese only).

<!-- surface:ActionExtraSystems -->
#### Job, attribute & special mode terms (`ActionExtraSystems`)
- **Description:** Action categories, job categories, base stats/attributes, gathering/crafting types, Eureka magicite, Occult Crescent support jobs, and Deep Dungeon pomander/demi-clone terms.
- **Game UI covered:**
  - *Compatible native:* Not supported (Full native only).
  - *Full native:* Replaces Tier-3 safe sheets: `ActionCategory`, `ClassJobActionUICategory`, `ClassJobCategory`, `BaseParam`, `AttackType`, `GatheringCondition`, `GatheringPointBonusType`, `GatheringSubCategory`, `GatheringType`, `CraftType`, `MKDSupportJob` (col 4 protected), `MiniGameTurnBreak*`, `DeepDungeon4GimmickEffectTransient`, `DeepDungeonDemiclone`, `DeepDungeonFloorEffectUI`, `DeepDungeonMagicStone`, `EurekaMagiciteItemType`, and `Relic6Magicite`.
  - *Overlay:* Not supported.
- **What changes when enabled:** Attribute labels, action/job categories, and special-content ability terms appear in Chinese via native game pages. Safe to enable in **Plugin-safe**.
- **Show English:** Not applicable.

#### Group: Statuses & Buffs

<!-- surface:StatusNames -->
#### Status names (`StatusNames`)
- **Description:** Buff and debuff status effect names on hovered status tooltips.
- **Game UI covered:**
  - *Compatible native:* Hovered status `Tooltip` title line via `ActionStatusHandler` (`Status` slot 0).
  - *Full native:* Replaces `Status` name slot `[0]` (via `SlotGroups`).
  - *Overlay:* Not supported.
- **What changes when enabled:** Buff/debuff names appear in Chinese when hovering status icons (and across all status UI in Full native). Compatible native leaves `Status` EXD bytes English for combat/HUD plugins.
- **Show English:** **OFF** shows Chinese only. **ON** *(default)* shows `中文 (English)` in both Compatible native and Full native (`Status` [0]).

<!-- surface:StatusDescriptions -->
#### Status descriptions (`StatusDescriptions`)
- **Description:** Buff and debuff status effect descriptions on hovered status tooltips.
- **Game UI covered:**
  - *Compatible native:* Hovered status `Tooltip` body text via `ActionStatusHandler` (`Status` slot 1). Supports mixed mode when `StatusNames` is in Full native.
  - *Full native:* Replaces `Status` description slot `[1]` (via `SlotGroups`).
  - *Overlay:* Not supported.
- **What changes when enabled:** Status tooltip descriptions display in Chinese.
- **Show English:** Not applicable (descriptions are always Chinese only).

#### Group: Map & Voyages

<!-- surface:Map -->
#### Place names & map (`Map`)
- **Description:** Zone banners, minimap, world map, Teleport, Aethernet, weather tooltips, and Party Finder locations.
- **Game UI covered:**
  - *Compatible native:* `_LocationTitle`, `_LocationTitleShort`, `_DTR`, `_NaviMap`, `AreaMap`, `Teleport`, `TelepotTown`, map-marker and `_NaviMap` weather `Tooltip` (`PlaceNameHandler`), and `LookingForGroupDetail` location (`DutyHandler`), using `PlaceName`, `Aetheryte`, `HousingAethernet`, `Town`, `Weather`, `ExVersion`, `FishingSpot`, and `GatheringPointName`.
  - *Full native:* Replaces `PlaceName`, `Aetheryte` (col 17 protected), `HousingAethernet`, `Town`, `Weather`, `ExVersion`, `FishingSpot`, and `GatheringPointName`.
  - *Overlay:* Not supported.
- **What changes when enabled:** Zone titles, maps, weather tooltips, and teleport destinations render in Chinese. In Compatible native, `Teleport` and `TelepotTown` **restore original English on `PostDraw`** for teleport/navigation plugins (Lifestream, Teleporter, GatherBuddy).
- **Show English:** **OFF** shows Chinese only. **ON** *(default)* shows `中文 (English)` on `PlaceName`, `Aetheryte`, `HousingAethernet`, `Town`, `Weather` (name only; descriptions stay Chinese), and `GatheringPointName` in both Compatible native and Full native. `ExVersion` and `FishingSpot` alerts stay Chinese only.

<!-- surface:MapExtras -->
#### World, travel & marker labels (`MapExtras`)
- **Description:** Chocobo porter stands, field markers, event icon tooltips, player-search regions, and data-center region labels.
- **Game UI covered:**
  - *Compatible native:* Not supported (Full native only).
  - *Full native:* Replaces Tier-3 safe sheets: `ChocoboTaxiStand`, `EventSituationIconTooltip`, `FieldMarker`, `Marker`, `PlayerSearchLocation`, `PlayerSearchSubLocation`, `WorldPhysicalDC`, and `WorldRegionGroup`.
  - *Overlay:* Not supported.
- **What changes when enabled:** Chocobo porter labels, map markers, and region search names appear in Chinese via native game pages. Safe to enable in **Plugin-safe**.
- **Show English:** Not applicable.

<!-- surface:Voyages -->
#### Submersible & airship voyages (`Voyages`)
- **Description:** Free Company submersible and airship exploration maps, sectors, and voyage logs.
- **Game UI covered:**
  - *Compatible native:* Not supported (Full native only).
  - *Full native:* Replaces `SubmarineMap`, `SubmarineExploration`, `SubmarineExplorationLog`, `SubmarineSpecCategory`, `AirshipExplorationLog`, `AirshipExplorationParamType`, and `AirshipExplorationPoint`.
  - *Overlay:* Not supported.
- **What changes when enabled:** Submersible/airship sector names and voyage logs display in Chinese via native game pages. Stays **Off** in **Plugin-safe** because `AutoRetainer` compares Lumina `SubmarineExploration` names against live `AirShipExploration` addon text.
- **Show English:** Not applicable.

---

### UI & Systems

#### Group: Menus & Guides

<!-- surface:Menus -->
#### Character & system menus (`Menus`)
- **Description:** Static labels in allowlisted Character, Examine, System/Character Config, Keybind, System Menu, Main Menu, HUD Layout, and Currency windows.
- **Game UI covered:**
  - *Compatible native:* `Character`, `CharacterStatus`, `CharacterInspect`, `CharacterClass`, `CharacterRepute`, `ConfigSystem`, `ConfigCharacter`, `ConfigKeybind`, `SystemMenu`, `_MainCommand`, `MainMenuSmall`, `_HudLayoutScreen`, `_HudLayoutWindow`, and `Currency` via `MenuChromeHandler` (`MenuLookup` indexing static non-macro `Addon`, `MainCommand`, `MainCommandCategory`, `ConfigKey`, `LogFilter`, `LogKind`, `ClassJob`, `BaseParam`, `BeastTribe`).
  - *Full native:* Covered by sibling **Other menus, UI labels & lobby** (`OtherMenus`). When `OtherMenus` is in Full native, this row shows **Covered by full native** and `MenuChromeHandler` yields automatically.
  - *Overlay:* Not supported.
- **What changes when enabled:** Static labels in the 14 allowlisted windows display in Chinese while leaving `Addon`, `MainCommand`, and `ConfigKey` EXD pages English for other plugins. Player names, inspected player/FC/search comments, buddy examine, world names, numeric stats, editable text inputs, and active keybind recording are strictly excluded.
- **Show English:** Not applicable (menu labels are always Chinese only).

<!-- surface:OtherMenus -->
#### Other menus, UI labels & lobby (`OtherMenus`)
- **Description:** All game-wide `Addon` UI strings, HUD layout, title/lobby screens, system errors, auto-translate dictionary, slash-command descriptions, and character creation.
- **Game UI covered:**
  - *Compatible native:* Not supported (Full native only; use **Character & system menus** for plugin-safe Compatible native).
  - *Full native:* Replaces `Addon`, `AddonTransient`, `MainCommand`, `MainCommandCategory`, `Hud` (cols 1..2 protected), `ConfigKey` (col 0 protected), `Lobby`, `Error`, `Completion`, `QuickChat`, `QuickChatTransient`, `TextCommand` (only col 7 Description; slash commands stay English), `ColorFilter`, `Platform`, `Attributive`, `QTE` (cols 6..8 protected), `CharaMakeName`, `CharaMakeType`, and `Ui` rows of `custom/*` scripts. Supersedes `Menus`. (`WebURL` and `TextCommandParam` are blocked by `NativeProtection`.)
  - *Overlay:* Not supported.
- **What changes when enabled:** Nearly every menu, tab, button, and lobby screen in the client displays in Chinese. Stays **Off** in **Plugin-safe** because many plugins read `Addon` and `MainCommand`.
- **Show English:** Not applicable.

<!-- surface:Guides -->
#### Tutorials, guides & help (`Guides`)
- **Description:** Active Help popups, tutorials, Play Guide pages, credits, and multi-page help windows.
- **Game UI covered:**
  - *Compatible native:* Not supported (Full native only).
  - *Full native:* Replaces Tier-3 safe sheets: `HowTo`, `HowToCategory`, `HowToPage`, `GuideTitle`, `GuidePageString`, `ContentsTutorial*`, `EventTutorial*`, `MultipleHelp*`, `Description`, `DescriptionStandAloneTransient`, `DescriptionString`, `CreditCast`, `CreditListText`, and `WebGuidance`.
  - *Overlay:* Not supported.
- **What changes when enabled:** Active Help popups, tutorial windows, and Play Guide pages appear in Chinese via native game pages. Safe to enable in **Plugin-safe**.
- **Show English:** Not applicable.

#### Group: Duties & Contents

<!-- surface:Duties -->
#### Duty & roulette names (`Duties`)
- **Description:** Duty Finder, High-end Duty, Duty Commenced confirm, Duty Queue status, Timers, Challenge Log headings, and Party Finder duty/roulette names.
- **Game UI covered:**
  - *Compatible native:* `ContentsFinder`, `RaidFinder`, duty/raid-hosted `JournalDetail`, `ContentsFinderConfirm`, `ContentsFinderStatus`, `ContentsInfo`, `ContentsNote`, `LookingForGroup`, and `LookingForGroupDetail` via `DutyHandler` (`ContentFinderCondition`, `ContentRoulette`, `ContentType`, `ContentUICategory`, `ContentsNote`, `DeepDungeon`).
  - *Full native:* Replaces `ContentFinderCondition` (col 0 `ShortCode` protected), `ContentRoulette` slots `[0, 1, 2, 4]`, `ContentsNote` slot `[0]`, `DeepDungeon`, `ContentType`, `ContentUICategory`, `ContentEntry`, `PublicContent`, and `MassivePcContent`.
  - *Overlay:* Not supported.
- **What changes when enabled:** Duty names, roulette names, queue status, and Party Finder duty headers display in Chinese. In Compatible native, `LookingForGroup` and `LookingForGroupDetail` **restore original English on `PostDraw`** and never touch player PF comments or leader names.
- **Show English:** **OFF** *(default)* shows Chinese only. **ON** shows `中文 (English)` for `ContentFinderCondition`, `ContentRoulette`, and `DeepDungeon` names in both Compatible native and Full native (`ContentsNote` and categories stay Chinese only).

<!-- surface:DutyDescriptions -->
#### Duty Finder & challenge descriptions (`DutyDescriptions`)
- **Description:** Duty Finder and High-end Duty descriptions, daily roulette reset notices, and Challenge Log descriptions.
- **Game UI covered:**
  - *Compatible native:* `ContentsFinder`, duty/raid-hosted `JournalDetail`, and `ContentsNote` via `DutyHandler` (`ContentFinderConditionTransient`, `ContentRoulette` slot 3, `ContentsNote` slot 1).
  - *Full native:* Replaces `ContentFinderConditionTransient`, `ContentRoulette` slot `[3]`, `ContentsNote` slot `[1]`, and `ContentsNoteCategory`.
  - *Overlay:* Not supported.
- **What changes when enabled:** Duty descriptions, gender-branched duty text, daily roulette reset notices (preserving the live reset hour), and Challenge Log objective descriptions appear in Chinese.
- **Show English:** Not applicable (descriptions are always Chinese only).

<!-- surface:DutyExtraDetails -->
#### Field ops, Cosmic, Firmament & PvP (`DutyExtraDetails`)
- **Description:** Cosmic Exploration, Occult Crescent, Ishgardian Restoration, Ocean Fishing, Masked Carnivale, Stone Sky Sea, Trust/Duty Support, and PvP details.
- **Game UI covered:**
  - *Compatible native:* Not supported (Full native only).
  - *Full native:* Replaces Tier-3 safe sheets: `WKS*` (except `WKSText` on `Talk`, `WKSMissionToDo` on `QuestDetails`, `WKSAchievement` on `Achievements`), `MKDRelicGrowth2*`, `HWD*`, `IKD*`, `ContentGauge` (col 4 protected), `PartyContent*`, `CSBonusTextData`, `DpsChallenge`, `AOZScore`, `ColosseumMatchRank`, `PvPRankTransient`, `ManeuversArmor`, `XPVPGroupActivity`, and `DawnMemberUIParam`.
  - *Overlay:* Not supported.
- **What changes when enabled:** Field operation UI text, Cosmic Exploration missions/planets, Firmament notices, Ocean Fishing routes/bonuses, Masked Carnivale, and PvP rank labels display in Chinese via native game pages. Safe to enable in **Plugin-safe**.
- **Show English:** Not applicable.

<!-- surface:Achievements -->
#### Achievements (`Achievements`)
- **Description:** Achievement names, descriptions, categories, and Cosmic Exploration achievements.
- **Game UI covered:**
  - *Compatible native:* Not supported (Full native only).
  - *Full native:* Replaces Tier-3 safe sheets: `Achievement`, `AchievementCategory`, `AchievementKind`, and `WKSAchievement`.
  - *Overlay:* Not supported.
- **What changes when enabled:** The Achievements window and achievement unlock notices appear in Chinese via native game pages. Safe to enable in **Plugin-safe**.
- **Show English:** Not applicable.

#### Group: Chat Log

<!-- surface:ChatLog -->
#### System & story chat messages (`ChatLog`)
- **Description:** Display-side system, error, quest, and non-linked log messages in chat panels while keeping chat module bytes English.
- **Game UI covered:**
  - *Compatible native:* `ChatLogPanel_0`, `ChatLogPanel_1`, `ChatLogPanel_2`, and `ChatLogPanel_3` display text nodes via `ChatLogPanelHandler` (non-branching, non-linked `LogMessage` templates on system/game channels only). Player chat channels, echo/debug lines, and lines with clickable links (`MacroCode.Link`) are never modified.
  - *Full native:* Covered by sibling **Combat log, linked lines & log settings** (`CombatAndLinkedChatLog`). When `CombatAndLinkedChatLog` is in Full native, this row shows **Covered by full native** and `ChatLogPanelHandler` restores original English and yields automatically.
  - *Overlay:* Not supported.
- **What changes when enabled:** Supported system and story messages render in Chinese inside the chat panels while `RaptureLogModule` and Dalamud's `IChatGui` keep exact original English bytes for parsers and chat plugins.
- **Show English:** Not applicable (chat messages are always Chinese only).

<!-- surface:CombatAndLinkedChatLog -->
#### Combat log, linked lines & log settings (`CombatAndLinkedChatLog`)
- **Description:** All `LogMessage` rows (including combat log, linked items/quests/map lines, and branching templates) plus chat log filter and kind labels.
- **Game UI covered:**
  - *Compatible native:* Not supported (Full native only; use **System & story chat messages** for plugin-safe Compatible native).
  - *Full native:* Replaces `LogMessage`, `LogFilter`, and `LogKind` EXD pages globally. Supersedes `ChatLog`.
  - *Overlay:* Not supported.
- **What changes when enabled:** Every game-generated chat log line—including combat log entries and linked-item lines—and chat filter names display in Chinese. Stays **Off** in **Plugin-safe** because combat parsers and chat plugins match English `LogMessage` lines.
- **Show English:** Not applicable.

#### Group: Social & Lifestyle

<!-- surface:Social -->
#### Emotes, FC & Grand Company (`Social`)
- **Description:** Emotes, Free Company ranks/rights/activity, Grand Company ranks/squadrons, Fellowships, retainers, and Eternal Bonding music.
- **Game UI covered:**
  - *Compatible native:* Not supported (Full native only).
  - *Full native:* Replaces Tier-3 safe sheets: `Emote*`, `FCActivity*`, `FCAuthority*`, `FCChestName`, `FCHierarchy`, `FCProfile`, `FCReputation`, `FCRights`, `GrandCompany`, `GCRank*`, `GcArmy*` (except `GcArmyExpedition`, which falls to `Others` because `DailyDuty` matches it against live `GcArmyExpeditionResult` text), `CircleActivity`, `WeddingBGM`, and `RetainerTaskRandom`.
  - *Overlay:* Not supported.
- **What changes when enabled:** Emote menus, Free Company management labels, Grand Company/squadron screens, and Fellowship activities display in Chinese via native game pages. Safe to enable in **Plugin-safe**.
- **Show English:** Not applicable.

<!-- surface:Housing -->
#### Housing & Island Sanctuary (`Housing`)
- **Description:** Housing estates, estate tags, interior/exterior presets, tenant permissions, and Island Sanctuary.
- **Game UI covered:**
  - *Compatible native:* Not supported (Full native only).
  - *Full native:* Replaces Tier-3 safe sheets: `HousingAppeal`, `HousingEmploymentNpcRace`, `HousingMateAuthority`, `HousingMerchantPose`, `HousingPlacement`, `HousingPreset`, `HousingRenovation`, `HousingUnplacement`, `MateAuthorityCategory`, and `MJI*` (Island Sanctuary).
  - *Overlay:* Not supported.
- **What changes when enabled:** Housing menus, tenant settings, and Island Sanctuary UI appear in Chinese via native game pages. Safe to enable in **Plugin-safe**.
- **Show English:** Not applicable.

<!-- surface:Portraits -->
#### Portraits, plates & GPose (`Portraits`)
- **Description:** Portraits, Adventurer Plates, Group Pose frames/stickers, and studio presets.
- **Game UI covered:**
  - *Compatible native:* Not supported (Full native only).
  - *Full native:* Replaces Tier-3 safe sheets: `Banner*`, `CharaCard*`, `GroupPoseFrame` (col 2 protected), `GroupPoseStamp*`, and `Tofu*`.
  - *Overlay:* Not supported.
- **What changes when enabled:** Portrait backgrounds/frames/poses, Adventurer Plate designs, and Group Pose frames/stickers display in Chinese via native game pages. Safe to enable in **Plugin-safe**.
- **Show English:** Not applicable.

<!-- surface:GoldSaucer -->
#### Gold Saucer & minigames (`GoldSaucer`)
- **Description:** Gold Saucer events, Chocobo Racing, Lord of Verminion rules/stages, Triple Triad tournaments, Doman Mahjong, Fashion Report, and minigames.
- **Game UI covered:**
  - *Compatible native:* Not supported (Full native only).
  - *Full native:* Replaces Tier-3 safe sheets: `ChocoboRace*`, `RacingChocobo*`, `GoldSaucerArcadeMachine`, `RideShootingTextData`, `GFate*`, `FashionCheck*`, `TripleTriadCompetition`, `EmjAddon`, `EmjCostumeData`, `EmjVoiceNpc`, `FGSAddon`, `KTGTypeWordTextData`, `MinionRules`, `MinionStage`, `Omikuji*`, `XBM*` (including `XBMPet`), and `YKW`. (`GoldSaucerTextData` and `TripleTriadRule` fall to `Others` because `Saucy` and `TriadBuddy` match them against live addons.)
  - *Overlay:* Not supported.
- **What changes when enabled:** Gold Saucer GATEs, Chocobo Racing, Verminion, Triple Triad tournaments, Doman Mahjong, and Fashion Report prompts appear in Chinese via native game pages. Safe to enable in **Plugin-safe**.
- **Show English:** Not applicable.

<!-- surface:Others -->
#### Others (Remaining sheets) (`Others`)
- **Description:** Catch-all for any remaining localized non-script EXD sheets not assigned to a dedicated component or blocked by `NativeProtection`.
- **Game UI covered:**
  - *Compatible native:* Not supported (Full native only).
  - *Full native:* Replaces every remaining localized non-script game sheet not explicitly listed in `NativeUiPolicy.Rules`, not routed by `NativeUiPolicy.ClassifyDynamicSheet`, and not blocked by `NativeProtection.Default`.
  - *Overlay:* Not supported.
- **What changes when enabled:** Translates miscellaneous and unlisted localized game tables. Stays **Off** in **Plugin-safe** so unknown sheets cannot affect other plugins.
- **Show English:** Not applicable.

## Sheet Ownership & Verification

- **Future-patch routing (`NativeUiPolicy.ClassifyDynamicSheet`)**: Unlisted non-script sheets added in new FFXIV patches are classified by prefix/suffix rules (checking Tier-1/2 sensitive prefixes first) so they follow their owning component instead of leaking into `Others`.
- **Safety protection (`NativeProtection.Default`)**: `WebURL`, `World`, and unlisted `TextCommand*` sheets (such as `TextCommandParam`) are always blocked from Full native replacement, and verified internal/script columns (such as `Quest` opcodes, `CustomTalk` instructions, and `TextCommand` slash aliases) always preserve the live client's bytes.
- **Automated verification**:
  - Run `pwsh -File scripts/Test-Coverage.ps1 -AuditStatic` to verify every component's modes, sheet ownership, slot splits, `NativeProtection` safety, `SupersededByPageSurface` links, and `SurfaceCoverageCatalog` consistency offline (no game data needed).
  - Run `pwsh -File scripts/Test-Coverage.ps1` with installed ixion archives to measure live coverage across both Full native (`NativePage`) and Compatible native (`InGameText`) modes.
  - `tests/Sinophone.Tests/Display/ComponentDocsSyncTests.cs` runs on every `pwsh -File scripts/Test.ps1` invocation and fails if this document drifts from `SurfaceRegistry`, `ComponentPresets`, or `EnglishStrings`.
