# Sheet compatibility

Date: 2026-12-01. Scope: the sheets Sinophone may replace through the native page path.

This audit answers one question: if Sinophone serves a Chinese `.exd` page, which other plugins
will see Chinese where they expect English or Japanese?

## Method

- Took the 45 most downloaded plugins from the official Dalamud `pluginmaster.json`; 42 cloned
  successfully.
- Added ten common third-party plugins: Questionable, AutoDuty, TextAdvance, Lifestream, Artisan,
  Boss Mod, vnavmesh, Splatoon, RotationSolverReborn, and WrathCombo.
- Audited 52 repositories and searched C# sources for `GetSheet<T>`, `GetExcelSheet<T>`,
  `ExcelSheet<T>`, `GetRow<T>`, `GetRowOrDefault<T>`, and `TryGetRow<T>`.
- Checked how each hit uses the value: display, identity, matching, or routing.
- Treated any direct sheet read as a compatibility risk.
- Marked a sheet Unknown when no reader was found but no in-game check was done.

This is a static audit. A plugin can read a sheet through an IPC helper, a generated row, or a
name this search did not cover. Unknown is not proof of safety.

## The main finding

**Script pages are not page-safe for quest automation.**

Questionable reads script dialogue sheets by name:

- `Questionable/Questionable/Functions/ExcelFunctions.cs:55` reads
  `GetExcelSheet<QuestDialogueText>(name: "quest/...")`.
- `Questionable/Questionable/Controller/Steps/Interactions/Say.cs:23` reads the expected line.
- `Questionable/Questionable/Controller/GameUi/DialogueReferenceResolver.cs:20` resolves dialogue
  by sheet and key.

AutoDuty reads custom script text as `RawRow` and `CustomTalk`:

- `AutoDuty/AutoDuty/Managers/CrucibleManager.cs:133`.

If Sinophone replaces those pages, those plugins see Chinese in a path they use to match or choose
the next step. That is a real break, not only a cosmetic change.

`DefaultTalk` and the static story sheets do not appear in those readers, but automation plugins
also interact with the Talk addon. They need an in-game check before they are called safe.

## Compatibility-sensitive sheets

These have one or more direct readers in the sample. The reader count is the number of repositories
that read the sheet through an Excel API.

| Sheet | Component | Readers | Example reader | Class |
| --- | --- | ---: | --- | --- |
| `Item` | Items | 18 | GatherBuddy `GameData.cs`, Item Search | Sensitive |
| `EventItem` | Items | 5 | SimpleTweaks `ItemHotkeys.cs`, Artisan | Sensitive |
| `Action` | Actions | 13 | XivCombo, DelvUI, Questionable | Sensitive |
| `Status` | Actions | 12 | RezPls, DelvUI, RotationSolverReborn | Sensitive |
| `Trait` | Actions | 2 | RotationSolverReborn, WrathCombo | Sensitive |
| `ClassJob` | Actions | 15 | JobBars, NoTankYou, Questionable | Sensitive |
| `PlaceName` | Map | 4 | GatherBuddy, Lifestream, Accountant | Sensitive |
| `Aetheryte` | Map | 7 | Teleporter, Lifestream, Questionable | Sensitive |
| `TerritoryType` | Map | 20 | Lifestream, Splatoon, TextAdvance | Sensitive |
| `ENpcResident` | Nameplates | 5 | InventoryTools, Questionable, Artisan | Sensitive |
| `BNpcName` | Nameplates | 3 | VFXEditor, Splatoon, WrathCombo | Sensitive |
| `EObjName` | Nameplates | 4 | InventoryTools, Lifestream, Questionable | Sensitive |
| `ENpcBase` | Chat bubbles | 4 | InventoryTools, Questionable, Artisan | Sensitive |
| `Addon` | Selection, Menus | 10 | Questionable, AutoDuty, SimpleTweaks, DelvUI | Sensitive |
| `Quest` | Menus | 6 | Questionable, InventoryTools, SimpleTweaks | Sensitive |
| `CompleteJournal` | Menus | 1 | VFXEditor | Sensitive |
| `MainCommand` | Menus | 1 | SimpleTweaks | Sensitive |
| `ContentFinderCondition` | Menus | 11 | Questionable, Splatoon, AutoDuty, DailyDuty | Sensitive |
| `Warp` | Selection | 2 | Lifestream, Questionable | Sensitive |
| `CustomTalk` | Selection, Menus | 1 | AutoDuty | Sensitive |
| `GimmickYesNo` | Selection | 1 | Questionable | Sensitive |
| `SpecialShop` | Menus | 3 | Questionable, Artisan, Item Search | Sensitive |
| `ContentTalk` | Battle talk | 1 | Questionable | Sensitive |
| `InstanceContentTextData` | Battle talk | 1 | VFXEditor | Sensitive |
| Script `quest/`, `custom/`, `cut_scene/`, `dungeon/` pages | Talk | 2+ | Questionable, AutoDuty | Sensitive |

`InstanceContentTextData` is read by VFXEditor to list subtitles, not to drive a quest. It is still a
direct read. Treat it as sensitive until its use is checked in game.

## Page candidates

These had no direct Excel reader in the 52 repositories. They are candidates, not a promise of
safety.

| Sheet | Component | Notes |
| --- | --- | --- |
| `DefaultTalk` | Talk | Most-used story sheet. Test with TextAdvance, Questionable, and AutoDuty because they drive the Talk addon. |
| `GimmickTalk` | Talk | No direct reader found. |
| `GuildleveAssignmentTalk` | Talk | No direct reader found. |
| `CraftLeveTalk` | Talk | No direct reader found. |
| `GoldSaucerTalk` | Talk/Selection | No direct reader found. |
| `PublicContentTextData` | Talk | No direct reader found. |
| `MassivePcContentTextData` | Talk | No direct reader found. |
| `NpcYell` | Battle talk, Chat bubbles | No direct reader found. Test battle-talk automation. |
| `Balloon` | Chat bubbles | No direct reader found. |
| `AddonTransient` | Menus | No direct reader found; in-game check still needed. |
| `TopicSelect` | Menus | No direct reader found; in-game check still needed. |
| `GimmickBill` | Menus | No direct reader found. |
| `SnipeTalk`, `SnipeTalkName` | Talk/Names | No direct reader found. |
| `WKSMissionText`, `WKSText`, `WKSEmergencyInfoText` | Talk | No direct reader found. |
| `HWDDevLevelWebText`, `InclusionShopWelcomText` | Talk | No direct reader found. |
| `PartyContentTextData`, `RideShootingTextData`, `QuickChatTransient` | Talk | No direct reader found. |
| `InclusionShopCategory` | Menus | No direct reader found. |
| `Treasure` | Menus | No direct reader found. |
| `MKDLore` | Talk/Names | No direct reader found. |

`DefaultTalk` is the largest page candidate. Do not call it safe until the automation plugins are
checked in game.

## Recommended profile sets

### Full native

Every sheet. Show the global warning. Other plugins that read a replaced sheet see Chinese. Script
pages and all short-name sheets are affected.

### Native with compatibility exceptions

Page candidates on the left; sensitive sheets stay on text matching or overlay. The first draft is:

- Page: the static page candidates above, except `DefaultTalk` until its automation check passes.
- Text or overlay: every sensitive sheet.
- Script pages: text for now. This is the largest story content, but Questionable and AutoDuty read
  it. Moving it to Page is a separate decision after testing those plugins.
- `DefaultTalk` is the first page candidate to test. Until then, keep it on text in the
  compatibility profile.

This is a deliberately conservative set. It does not reach full coverage for quest scripts. The
coverage goal and automation compatibility conflict here.

### Native text

No page replacement. Every surface uses the text presenter or overlay. This keeps direct sheet
readers on the original text.

### Overlay

No page replacement and no game node writes on the surfaces that have an overlay. Use selection,
battle talk, Talk, subtitle, and target-info overlays as they land.

## Follow-up

- Test the page candidates in game with Questionable, TextAdvance, AutoDuty, Lifestream, Artisan,
  and the official-repo plugins named above.
- Treat script pages as sensitive until those tests show the plugins use row ids or addon state,
  not the text.
- Add a plugin to the evidence table whenever it is found to read another sheet.
- Re-run the audit after a Dalamud API or plugin update; this is a snapshot.


## Repositories checked

Accountant, AdventurerInNeed, BigPlayerDebuffs, ChatBubbles, DailyDuty, Dalamud-VFXEditor,
DeepDungeonDex, EnemyListDebuffs, EngageTimer, FCNameColor, FFTriadBuddyDalamud, FPSPlugin,
FauxHollowsSolver, GatherBuddy, InventoryTools, ItemSearchPlugin, JobBars, MOActionPlugin,
MacroChain, MarketBoardPlugin, MiniCactpotSolver, NoTankYou, OrchestrionPlugin, PatMeDalamud,
PennyPincher, PingPlugin, PixelPerfect, PlayerTrack, PriceCheck, QoLBar, RepairMe, RezPls,
SimpleTweaksPlugin, TeleporterPlugin, VisibilityPlugin, WaymarkPresetPlugin, WondrousTailsSolver,
XivComboPlugin, ZodiacBuddy, delvui, ffxiv-deathrecap, xivPartyIcons, Artisan, AutoDuty,
Lifestream, Questionable, RotationSolverReborn, Splatoon, TextAdvance, WrathCombo, ffxiv_bossmod,
ffxiv_navmesh.

The search was a snapshot. A plugin added after this date is not covered.
