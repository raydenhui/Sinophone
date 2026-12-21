# Text coverage

> **Note:** For the current, up-to-date guide to all 41 components across Full native, Compatible
> native, and Overlay modes (including **Show English** behavior and plugin safety), see
> [component-coverage.md](component-coverage.md). The tables below are historical sheet-research
> notes from the earlier CSV-era audit.

Which sheets Sinophone translates today, which ones are missing, and what to add next.

The data now comes from the ixion raw EXD archive (`0a0000` SqPack) that `NativeRawDataStore`
downloads. The sheet inventory below was measured from the older CN and TC CSV dumps and is kept as
the coverage map. `RawExdTranslationLoader.SheetSpecs` lists the fields the text and overlay path
reads, and `NativeUiPolicy.RuleList` lists the sheets the page path can serve. The native page
review records the page totals. The compatibility audit in
[sheet-compatibility.md](sheet-compatibility.md) records which sheets are safe to replace for other
plugins.

The reference for "all text" is
[FFXIVChnTextPatch-GP](https://github.com/GpointChen/FFXIVChnTextPatch-GP). It ships 444 top-level
CSVs, but only 382 of them contain Chinese, and the dump covers all 382. The other 62 carry no
Chinese.

Row counts below are rows containing Chinese text in the CN dump, counted on 2026-10-26. They show
how much text a sheet adds. They do not predict how many lines the game will hit at runtime.

## Indexed today

| Sheet | Field | Kind | Used for |
| --- | --- | --- | --- |
| `DefaultTalk` | `Text[0..2]` | Dialogue | Standard NPC dialogue |
| `Balloon` | `Dialogue` | Dialogue | NPC chat bubbles |
| `NpcYell` | `Text` | Dialogue | Enemy and boss shouts |
| `InstanceContentTextData` | `Text` | Dialogue | Dungeon and raid narration |
| `ContentTalk` | `Text` | Dialogue | Duty NPC lines |
| `SnipeTalk` | `Text[0..2]` | Dialogue | Snipe event dialogue |
| `GuildleveAssignmentTalk` | `Talk[0..7]` | Dialogue | Guildleve NPC dialogue |
| `CraftLeveTalk` | `Talk[0..5]` | Dialogue | Crafting leve dialogue |
| `GoldSaucerTextData` | `Text` | Dialogue | Gold Saucer text |
| `CSBonusTextData` | `Text` | Dialogue | Content bonus text |
| `RideShootingTextData` | `String` | Dialogue | Ride shooting minigame |
| `QuickChatTransient` | `Text` | Dialogue | Quick chat phrases |
| `PublicContentTextData` | `TextData` | Dialogue | Public content narration |
| `PartyContentTextData` | `Data` | Dialogue | Party content text |
| `GimmickTalk` | `Message` | Dialogue | Object interaction text |
| `GimmickBill` | `Text` | Dialogue | Signboards and world text |
| `Warp` | `Name`, `Question` | Dialogue | Aetheryte and warp names and prompts |
| `WarpLogic` | `Question`, `ResponseYes`, `ResponseNo` | Dialogue | Warp confirmation prompts and answers |
| `CustomTalk` | `MainOption`, `SubOption` | Dialogue | NPC interaction menu options |
| `TopicSelect` | `Name` | Dialogue | Topic selection menu options |
| `SpecialShop` | `Name` | Dialogue | Special shop menu options |
| `GilShop` | `Name` | Dialogue | Gil shop menu options |
| `InclusionShopCategory` | `Name` | Dialogue | Inclusion shop category options |
| `CollectablesShop` | `Name` | Dialogue | Collectables shop menu options |
| `FccShop` | `Name` | Dialogue | Free Company credit shop options |
| `DisposalShop` | `ShopName` | Dialogue | Disposal shop menu options |
| `PointMenu` | `Unknown0` | Dialogue | Point menu prompts |
| `PointMenuString` | `Unknown0` | Dialogue | Point menu options |
| `HalloweenNpcSelect` | `Description` | Dialogue | Seasonal disguise menu descriptions |
| `ChocoboTaxiStand` | `PlaceName` | Dialogue | Chocobo porter destination names |
| `GimmickYesNo` | `Message`, `YesButton`, `NoButton` | Dialogue | Prompt, yes label, no label |
| `Addon` | `Text` | Dialogue | Selection prompts and button labels |
| `GoldSaucerTalk` | `Message`, `ChoicesText` | Dialogue | Message, then choice labels |
| `MassivePcContentTextData` | `Text` | Dialogue | Large-scale content text |
| `WKSMissionText` | `Text` | Dialogue | Cosmic Exploration missions |
| `WKSText` | `Text` | Dialogue | Cosmic Exploration text |
| `WKSEmergencyInfoText` | `Text` | Dialogue | Cosmic Exploration alerts |
| `HWDDevLevelWebText` | `Unknown0`, `Unknown1` | Dialogue | Firmament text, in-progress text |
| `InclusionShopWelcomText` | `Unknown0` | Dialogue | Inclusive shop welcome |
| `MKDLore` | `Name` | Name | Occult Crescent lore names |
| `MKDLore` | `Description` | Dialogue | Occult Crescent lore text |
| `ENpcResident` | `Singular` | Name | NPC speaker names |
| `BNpcName` | `Singular` | Name | Enemy names |
| `SnipeTalkName` | `Name` | Name | Snipe event names |
| `EObjName` | `Singular` | Name | Names of objects you interact with |
| `Item` | `Name` | Name | Item names, shown on the item tooltip |
| `EventItem` | `Singular` | Name | Event and key item names |
| `PlaceName` | `Name` | Name | Place names for Aethernet options and Addon `<Sheet>` macros |
| `ClassJob` | `Name` | Name | Class/job names for selection options and Addon `<Sheet>` macros |
| `ContentFinderCondition` | `Name` | Name | Duty names for selection options and Addon `<Sheet>` macros |
| `Quest` | `Name` | Name | Quest names for selection options and Addon `<Sheet>` macros |
| `GrandCompany` | `Name` | Name | Grand Company names for Addon `<Sheet>` macros |
| `FCAuthority` | `Name` | Name | Free Company rank permissions for Addon `<Sheet>` macros |
| `GcArmyExpedition` | `Name` | Name | Squadron mission names for Addon `<Sheet>` macros |

Add a sheet in three places: the raw field mapping in `RawExdTranslationLoader.SheetSpecs` for the
text and overlay path, the descriptor in `SheetCatalog.Create` for the live sheet text, and the page
rule in `NativeUiPolicy.RuleList` when the sheet can be served as a native page. The test fixture is
frozen; there is no fixture builder or DataPrep step now.

## Positional sheets (historical CSV mapping)

These sheets were read by CSV column position before the ixion pipeline. The current mapping is the
`StringSlots` array in `RawExdTranslationLoader.SheetSpecs`, which indexes the EXH string columns,
not the CSV columns. The table is kept as the sheet inventory. Do not use the old CSV column numbers
in `SheetSpecs`.

| Sheet | Text column | Rows | What it contains |
| --- | --- | ---: | --- |
| `SnipeTalk` | columns 4, 5, 6 | 76 | Snipe event dialogue: three spoken lines per row |
| `GimmickTalk` | last column | 67 | Object interaction text |
| `GimmickBill` | column 1 | 95 | Signboards and world text |
| `GimmickYesNo` | columns 1, 2, 3 | 161 | Prompt, yes label, no label |
| `GoldSaucerTalk` | columns 18 and up | 477 | Message, then choice labels |
| `MassivePcContentTextData` | column 1 | 499 | Large-scale content text |
| `WKSMissionText` | column 1 | 386 | Cosmic Exploration missions |
| `WKSText` | column 1 | 29 | Cosmic Exploration text |
| `WKSEmergencyInfoText` | column 1 | 102 | Cosmic Exploration alerts |
| `HWDDevLevelWebText` | columns 1, 2 | 125 | Firmament text, in-progress text |
| `InclusionShopWelcomText` | column 1 | 14 | Inclusive shop welcome |

The old CSV numbers counted the key column as 0, so "column 1" was the first field after the row
id. The current `StringSlots` values are different: they index `ExhSchema.StringColumns`.

`GimmickTalk`, `GimmickBill`, `GimmickYesNo`, and `GoldSaucerTalk` are likely shown in the Talk
window, so the overlay should pick them up with no new handler. The others have their own UI and
need a handler before the text appears. The in-game check for each sheet is a checklist item on
the pull request that added it.

## Script sheets

The counts below are historical, measured from the old CSV dumps.

Some dialogue has no Lumina row. It lives in the ixion raw EXD archive's script sheets.
`RawExdTranslationLoader.LoadScriptSheets` stores it in the artifact's `Scripts` section, keyed by
the text key (`TEXT_...`) instead of a sheet and row id. The client's English line travels with the
artifact as the fallback key; the loader pairs each localized row with the live client's script EXD.

| Folder | Lines indexed | What it holds |
| --- | ---: | --- |
| `quest/` | 220,731 | Quest dialogue, spoken by NPCs and quest objects |
| `custom/` | 31,023 | NPC interaction dialogue, including the Sundhimal aetherial travel line |
| `cut_scene/` | 27,141 | Voiced cutscene dialogue, shown in `TalkSubtitle` |
| `content/`, `dungeon/`, `raid/`, `transport/`, and the rest | 1,779 | Instance, raid, leve, shop, and transport text |

Entries are paired between the localized ixion row and the live client's script EXD by text key or
row id. A line with no client counterpart is skipped, because the plugin has nothing to match it
against.

`quest/` sheets hold more than dialogue: journal steps (`_SEQ_`), objectives (`_TODO_`), and unused
markers (`_QIB_`). None of those appear in the Talk window, so `RawExdTranslationLoader` drops them.
`_SYSTEM_` keys are kept: quest objects and story triggers draw them in the Talk window, for example
the broken magitek armor in `AktKmb112_04391`. Only about 2% of the kept lines contain markup or
parameters, so most match the text the game shows.

The live client's script SeString can resolve a conditional to one branch. The loader stores the
first variant and a wildcard template, so a line whose conditional word the template covers still
matches. Sheet rows do not have this problem: the plugin reads the live SeString and keys every
branch.

## Checked and found empty

These sheets look like text sources but contain no prose. Do not spend time on them.

- `ContentNpcTalk`, `ContentDirectorBattleTalk`, `MassivePcContentBattleTalk`: row ids that point
  at `ContentTalk`.
- `ItemConvertTalk`, `ChatBubbleSampeTextList`, `AddonTalkParam`, `ContentTalkParam`: numbers and
  flags.
- `MovieSubtitle`, `MovieSubtitle500`, `MovieSubtitleVoyage`: start and end times only.
- `CutsceneName`, `SwitchTalk`, `SwitchTalkVariation`, `TinyCustomTalk`, `Story`, `ScenarioTree`,
  `ScenarioTreeTips`: no Chinese text in the CN dump.
- `CustomTalk`: only option labels (`MainOption` 263 rows, `SubOption` 76 rows). The lines it
  starts come from `DefaultTalk` and the talk sheets it points at.

## Column layout

The ixion raw EXH gives each sheet's fixed row size and string-column offsets.
`RawExdTranslationLoader.SheetSpecs` names the string-column slots it reads, and `SheetCatalog`
names the Lumina property for the live text. Check the property against a real row before adding a
descriptor. A wrong field compiles and silently misses every lookup.

## Future sheets

### Names

Items, actors, and places. These feed the name lookups and any new surface that shows a name.

- `Item`: `Singular` and `Description` are still missing. `Name` is indexed now. The sheet is the
  largest file (18 MB of CSV).
- `PlaceName`, `PlaceNameReplace`.
- `GatheringPointName`, `FishingSpot`, `FishParameter`.
- `Mount`, `Companion`, `Pet`, `Emote`, `Orchestrion`, `Title`, `ClassJob`, `ClassJobCategory`.
- `Action`, `ActionTransient`, `Status`, `Trait`, `TraitTransient`, `GeneralAction`, `CraftAction`,
  `PvPAction`.

### Items and shops

- `ItemUICategory`, `ItemSearchCategory`, `ItemSeries`, `ItemSpecialBonus`, `Materia`.
- `SpecialShop`, `GilShop`, `GCShop`, `FccShop`, `InclusionShop`, `CollectablesShop`,
  `DisposalShop`, `Stain`.

### Quests and journal

- `Quest` (name only), `CompleteJournal`, `JournalCategory`, `JournalGenre`, `JournalSection`.
- `Completion`, `LegacyQuest`, `LeveString`.
- `Description`, `DescriptionPage`, `DescriptionString`, `DescriptionStandAlone`.

### UI and system

- `Addon` fields beyond `Text`, `AddonTransient`, `Hud`, `MainCommand`, `MainCommandCategory`.
- `LogMessage`, `Error`, `LogKind`, `LogFilter`, `OnlineStatus`.
- `HowTo`, `HowToPage`, `Guide*`, `MultipleHelp*`, `ContentsTutorial*`, `EventTutorial*`.
- `TextCommand`, `TextCommandParam`.
- `Map`, `TerritoryType`, `Town`.

### Achievements and collection

- `Achievement`, `AchievementCategory`, `AchievementKind`.
- `TripleTriadCard`, `TripleTriadCardType`, `TripleTriadRule`.
- `SpearfishingItem`, `SpearfishingEcology`.
- `SkyIsland2Mission*`, `WKS*`, `MKD*` names.

The long tail is the GP list above. Do not try to match all 1,235 CSVs in the dump; many have no
display text at all.

## How text reaches the screen

More sheets alone will not show more text. The surface mode decides how text reaches the screen.

| Surface | Route | Status |
| --- | --- | --- |
| Story dialogue, subtitles | Native pages, native text (`AtkValue`/nodes), or overlay | Works; native page and text modes need a CJK game font |
| NPC chat bubbles | Native text: the game's own bubble, yells before layout and default balloons in place | Works, needs a CJK game font |
| Battle talk | Native text: name and text swapped before the game measures the box | Works, needs a CJK game font |
| Nameplates | Native text through the nameplate API | Works, needs a CJK game font |
| Item tooltip | Native text in the game's tooltip, or the plugin overlay | Works |
| Selection, menus, inventory, chat | Native text or overlay where implemented; native pages for story/menu sheets; otherwise the game text | Partial; the compatibility profile is later |

A CJK game font comes from a font mod (Penumbra or TexTools) or from a font pack added in
the **Game font** section.

An overlay alone cannot reach full parity with FFXIVChnTextPatch-GP. That patch rewrites the game
files, so it also changes text inside lists and strings assembled at runtime ("You obtained 3 ×
..."). Native pages can cover more sheets, but runtime-built text and a value the sheet does not
carry still stay English.

## Category filtering

The redesign implements this with the three `SurfaceCategory` groups and the per-surface modes in
the **Components** section. The old `SheetCategory` index filter is not the current design; a
surface owns its sheets through `NativeUiPolicy` and `SurfaceRegistry`.

## Size and cache

The plugin no longer builds or ships JSON translation artifacts. `NativeRawDataStore` downloads the
ixion CN/TC `0a0000` archive (about 60-64 MB per variant; both variants are downloaded by default).
`TranslationStore` builds `Sinophone.index.bin` locally from the installed source and the live
client's sheets. The native page cache is separate, in the shared `NativePagePool` under
`native/pages` in the plugin config folder.

The old artifact size analysis (1.6 MiB per variant, about 29 MiB with quests) belonged to the
removed CSV pipeline and does not apply.

## Current state

The native UI pipeline, the four component presets, and the unified CJK pack are in 0.6.0. Remaining
sheet and in-game work is tracked in #288 and the per-component issues.

## Adding a sheet

1. Add the raw field mapping to `RawExdTranslationLoader.SheetSpecs`: the field name and the
   `ExhSchema.StringColumns` slots that hold its text.
2. Add the descriptor in `SheetCatalog.Create`, using the Lumina property for the live text.
3. Add a page rule in `NativeUiPolicy.RuleList` if the sheet can be served as a native page.
4. Add a unit test that a fixture row resolves. The fixture is checked in and has no generator.
5. Run `scripts/Test.ps1`, then check the sheet in game. A sheet can index fine and still never
   reach a surface.

## References

- [ixion](https://github.com/thewakingsands/ixion) — the CN/TC raw SqPack releases the plugin reads
- [ffxiv-datamining-cn](https://github.com/thewakingsands/ffxiv-datamining-cn)
- [ffxiv-datamining-tc](https://github.com/thewakingsands/ffxiv-datamining-tc)
- [ffxiv-datamining (English, community field names)](https://github.com/xivapi/ffxiv-datamining)
- [FFXIVChnTextPatch-GP sheet list](https://github.com/GpointChen/FFXIVChnTextPatch-GP/tree/master/resource/rawexd)
