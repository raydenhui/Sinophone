# Native page review and coverage

Date: 2026-12-01. Branch: `probe/native-ui`.

> **Historical.** This review covers the pre-ixion native pack path. The pack, DataPrep tool, and
> embedded JSON artifacts were removed in 0.6.0. The current pipeline reads the ixion raw EXD
> archive directly; see [architecture.md](architecture.md) and
> [translation-workflow.md](translation-workflow.md). The DataPrep command below no longer runs.

This review covers the native page path only: the pack builder, page builder, page service,
file redirect, component rules, and the data workflow. It does not re-review the English-keyed
dialogue store.

Status update 2026-12-02: the raw source update/fallback work (#273) and the display-pipeline
settings/configuration work (#290) are merged. The raw route is used for story pages and the
sensitive-sheet profile is documented in [sheet-compatibility.md](sheet-compatibility.md).

## What changed in this review

- Added the separate selection and menu sheets that were missing:
  `Warp`, `CustomTalk`, `GimmickBill`, `SpecialShop`, `TopicSelect`,
  `InclusionShopCategory`, `Treasure`, `MainCommand`, `ContentFinderCondition`, `Aetheryte`,
  `Quest`, and `CompleteJournal`.
- `CustomTalk` now keeps its `Name` column and protects its script-instruction columns. Before,
  the whole sheet was blocked, so the "Ask about..." topics could not be served.
- Script pages now follow the component that owns them. `custom/`, `shop/`, and `system/` pages
  belong to Talk, Selection, and Menus. `transport/` and `warp/` also belong to Map. A user who
  turns Talk off but leaves Selection or Menus on still gets those script options.
- The page cache key now carries a marker for every component with script pages. Before, the key
  did not change when the script component set changed, so a cache could be reused with the wrong
  pages.
- Added tests for the CustomTalk protection, the new selection/menu rules, script ownership, and
  the script pack build.

The page cache format is now 4. Rebuild the page cache after this update.

## Remaining risks and bugs

### Raw EXD source now covers the macro cells

The plugin downloads ixion's `sdo`/`userjoy` raw Excel archive. On start it checks the latest asset
for the selected variant and starts a background update when it is newer than the installed source.
The plugin never downgrades to the target patch; a newer source is kept and checked per sheet.
`NativeRawPageSource` serves the exact CN/TC
page bytes, including every macro the text converter skips. Raw pages are used for Talk, Selection,
Menus, Battle talk, and Chat bubbles; Names, Items, Actions, and Map stay on the text page builder
for bilingual names.

The source is checked against the target EXH layout per sheet. A missing page, a layout mismatch,
or a source without the same major/minor version falls back to the text page. When the General
tab's **Use fallback variant** setting is on, that text page fills empty cells and missing rows from
the other variant and converts those cells with OpenCC. A raw page that is present keeps its bytes,
except a cell whose visible text has no Han characters; that cell is filled from the merged pack.
The version gate is less strict than Gubal's exact manifest gate; the UI reports a minor mismatch.

With a matching raw source, the 494 macro misses below become covered. The table remains the
text-pack baseline for installs without the raw source.

### Preparation runs on a worker task

`NativePageService.Prepare` calls `IDataManager.GameData.GetFile` from `Task.Run`. The rest of the
plugin treats Lumina sheet reads as game-thread work. Raw file reads may be safe, but this is not
proven. If preparation throws or produces invalid pages, the service reports the error and leaves
the old handler path working. This needs an in-game check before relying on it.

### There is no target-version gate

Gubal refuses a pack whose manifest `gameVersion` does not match the running client. Sinophone's
cache key includes the current game data version, but the pack itself is not checked against the
target version. A pack built for another patch can be prepared against the current EXH and show the
wrong row if the sheet structure changed. The builder checks that a pack column exists in the
target EXH; that is not a full version check.

### The talk preset prepares every script page

The CN talk pack has 6,728 script sheets and 793,414 rows. Preparing every page from the target
game data is much larger than the static-only pack. Measure preparation time, cache size, and
memory in game. If this is too slow, the next step is to prepare only pages the game actually
asks for, which needs a game-thread/lazy design.

### Macro coverage is not complete

494 CN cells and 396 TC cells are skipped by the macro converter. The largest cases are:

- `Addon`: 99 CN / 70 TC
- `QuickChatTransient`: 39 CN / 30 TC, all of that sheet
- `MassivePcContentTextData`: 97 CN
- `PublicContentTextData`: 34 CN
- `GuildleveAssignmentTalk`: 27 CN
- `NpcYell` and `InstanceContentTextData`: battle/bubble lines

`QuickChatTransient` uses numeric and colour tags that the datamining-to-Lumina converter does not
know. Extending the converter is the fix; leaving those cells English is the current safe fallback.

### Missing Gubal surfaces

Compared with Gubal's parts table, these are still not native-page rules:

- VVD: `VVDVoteRouteLabel`, `VVDNotebookContents`, `VVDNotebookSeries`
- Deep Dungeon and Occult Crescent: `DeepDungeonItem`, `DeepDungeonEquipment`,
  `DeepDungeonFloorEffectUI`, `DeepDungeonDemiclone`, `EurekaAetherItem`, `MKDSupportJob`,
  `MKDTrait`, `MKDLore`
- Finder and help: `ContentFinderConditionTransient`, `ContentRoulette`, `HowTo`, `HowToPage`,
  `HowToCategory`, `EventTutorial*`, `ContentsTutorial*`, `MultipleHelp*`, `Description*`
- Main menu: `MainCommandCategory`, `RetainerTaskRandom`, `GoldSaucerTextData`, `Lobby`
- Chat and errors: `LogMessage`, `Error`
- Item details: `Item.Description`, `BaseParam`, `ItemSpecialBonus`

Some of these are not Talk dialogue. The list is kept because "native UI" should decide which
parts to include explicitly rather than leave them out by accident.

### Gubal features not copied

- **Lumina shadow.** Gubal points Dalamud's Excel at the translated archive so other plugins see
  the translation too. Sinophone deliberately keeps Lumina on the original English, because the
  existing store is keyed by English and requirement 3 asks other plugins to read the original.
- **Pack manifest.** Gubal has `gubal-manifest.json` with language, author, update URL, issues URL,
  translation version, game version, and coverage. Sinophone has a pack JSON and cache manifest,
  but no user-facing manifest or version gate.
- **Per-part sheet switches.** Gubal switches individual sheets and parts. Sinophone switches
  component groups.
- **Raw page pack.** Both now have a raw page route. Gubal's whole pack is prebuilt pages; Sinophone
  uses ixion raw pages for Chinese-only components and keeps the text builder for bilingual short
  names and as the fallback.
- **Fonts in the pack.** Gubal can ship fonts in its pack. Sinophone keeps fonts in its separate
  font service.
- **Coverage in the manifest.** Gubal publishes coverage with the pack. Sinophone currently counts
  coverage in the build output only.

## Coverage method

I built a full CN and TC talk pack from the datamining checkouts:

```sh
dotnet run --project tools/Sinophone.DataPrep -c Release -- \
  --native --source /tmp/datamining-cn --script-source /tmp/datamining-cn \
  --language CN --native-preset talk \
  --output /tmp/native-full/Sinophone.native.cn2.json.gz --game-version coverage
```

The same command was run for TC. Source commits: CN `ae29be8`, TC `8adc04c`.

The analysis reads the pack and the source CSVs and applies the same column rules the page service
uses:

- static rules from `NativeUiPolicy`;
- script pages from `NativeSheetCatalog.ScriptRoots`;
- script key column `Column0` is excluded;
- protected columns, empty source cells, and the dump's `0` marker are excluded;
- a cell counts as covered when the pack holds a non-empty value for the same sheet, row, and
  column name.

This measures **pack coverage**, not whether the game later accepts the prepared page. Target EXH
availability, page file names, font glyphs, and layout are not part of these numbers.

## Raw EXD re-run

I also compared the raw ixion pages against the global target archive for game
`2026.11.03`. The target was read from ixion's `square-enix` raw asset, so the comparison uses
the same page and EXH format the game will read.

### CN: exact target version

CN `sdo-2026.11.03` was compared against the target EXH for every raw rule:

| Component | Sheets | Pages | Missing pages | Layout mismatches |
| --- | ---: | ---: | ---: | ---: |
| Talk | 6,731 | 6,754 | 0 | 0 |
| Selection | 1,002 | 1,002 | 0 | 0 |
| Menus | 1,034 | 1,034 | 0 | 0 |
| Chat bubbles | 3 | 122 | 0 | 0 |
| Battle talk | 3 | 3 | 0 | 0 |
| Map script pages | 25 | 25 | 0 | 0 |

There are 6,763 raw rules. Fourteen script CSVs have neither a source EXH nor a target EXH. They
are test or placeholder pages with no native page to serve; they are excluded from the native
component and fall back to the text path.

**CN raw coverage is 100% of the official non-empty cells for every included component.** The 494
macro cells that the text pack skipped are present in the raw pages, and every RAW page has the
same fixed row and string-column layout as the target.

### TC: source is newer than the target

The available TC raw asset is `userjoy-2026.11.05`; the target is `2026.11.03`.

| Component | Sheets | Pages | Missing pages | Layout mismatches |
| --- | ---: | ---: | ---: | ---: |
| Talk | 6,567 | 6,590 | 1 | 0 |
| Selection | 964 | 964 | 0 | 0 |
| Menus | 994 | 996 | 0 | `Quest`, `ContentFinderCondition` |
| Chat bubbles | 3 | 122 | 7 | 0 |
| Battle talk | 3 | 3 | 0 | 0 |
| Map script pages | 25 | 25 | 0 | 0 |

Three TC script sheets have a source EXH but no target EXH. Those pages, the eight missing pages,
and the two mismatched layouts fall back to the text pack. The rest of the TC raw pages are
compatible.

**TC raw coverage is not 100% yet.** The cause is source availability, not the EXD replacement
method. The exact fix is one of:

- a `userjoy-2026.11.03` archive, if ixion publishes one; or
- convert the exact CN `2026.11.03` pages from Simplified to Traditional, preserving every SeString
  payload.

The text fallback still works for the TC gaps, but those cells keep the text converter's limits.

## Pack totals

| | CN | TC |
| --- | ---: | ---: |
| Source sheets | 6,775 | 6,600 |
| Static sheets | 47 | 47 |
| Script sheets | 6,728 | 6,553 |
| Pack rows | 806,441 | 769,277 |
| Translated cells | 1,274,138 | 1,217,494 |
| Empty source cells | 537,142 | 519,918 |
| Macro cells skipped | 494 | 396 |
| Protected columns | 82 | 82 |
| Pack size | 19.58 MiB | 18.73 MiB |

## Component coverage

The component rows overlap: `Addon`, `NpcYell`, `CustomTalk`, `GimmickYesNo`, and `GoldSaucerTalk`
belong to more than one component. Do not add the rows to get a total.

| Component | CN cells | CN covered | CN % | TC cells | TC covered | TC % |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Talk | 393,882 | 393,569 | 99.92% | 379,960 | 379,707 | 99.93% |
| Selection | 16,446 | 16,347 | 99.40% | 15,465 | 15,395 | 99.55% |
| Menus | 32,360 | 32,244 | 99.64% | 30,942 | 30,864 | 99.75% |
| Battle talk | 29,522 | 29,457 | 99.78% | 27,747 | 27,682 | 99.77% |
| Chat bubbles | 29,432 | 29,404 | 99.90% | 27,313 | 27,285 | 99.90% |
| Nameplates | 53,811 | 53,811 | 100% | 51,404 | 51,404 | 100% |
| Item name | 54,774 | 54,774 | 100% | 50,570 | 50,570 | 100% |
| Actions | 51,010 | 51,010 | 100% | 45,076 | 45,076 | 100% |
| Map | 6,435 | 6,435 | 100% | 6,077 | 6,077 | 100% |

## Script-root coverage

| Root | CN cells | CN covered | CN % | TC cells | TC covered | TC % |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| quest | 316,760 | 316,733 | 100.0% | 306,689 | 306,663 | 100.0% |
| custom | 30,563 | 30,506 | 99.8% | 29,153 | 29,098 | 99.8% |
| cut_scene | 26,888 | 26,888 | 100.0% | 25,705 | 25,705 | 100.0% |
| raid | 391 | 367 | 93.9% | 391 | 367 | 93.9% |
| content | 353 | 353 | 100.0% | 353 | 353 | 100.0% |
| transport | 252 | 252 | 100.0% | 244 | 244 | 100.0% |
| warp | 255 | 255 | 100.0% | 255 | 255 | 100.0% |
| other script roots | 319 | 319 | 100.0% | 309 | 309 | 100.0% |

## Misses by sheet

The misses are almost all macro cells the converter skipped, plus the small raid guide sheets.

| Component | Sheet | Missing CN | Reason |
| --- | --- | ---: | --- |
| Talk | MassivePcContentTextData | 97 | macros |
| Talk | QuickChatTransient | 39 | colour/numeric macros |
| Talk | PublicContentTextData | 34 | macros |
| Talk | GuildleveAssignmentTalk | 27 | macros |
| Selection/Menus | Addon | 99 | macros |
| Menus | AddonTransient | 14 | macros |
| Menus | MainCommand | 3 | macros |
| Battle talk | InstanceContentTextData | 37 | macros |
| Battle/Chat bubbles | NpcYell | 28 | macros |
| Talk | quest/custom scripts | 313 total | macros and a few source gaps |

## What to fix next

1. **Verify preparation in game.** The worker-thread game data read is the largest unproven part.
   If it fails, move the target file reads to a game-thread slice.
2. **Add a version gate.** Store the target game version in the pack or a manifest and refuse a
   pack built for another patch before preparing pages.
3. **Use the raw EXD source for the remaining macro cells.** Done for raw components (#273).
   The text converter remains the fallback for installs without the raw source and for the
   sensitive text/overlay path.
4. **Decide which Gubal parts to add.** The list above is explicit; the next pull request should
   choose quest titles, finder/help, item details, or log text, not silently add all of them.
5. **Measure the talk pack preparation.** If the script pack is too heavy, prepare only the pages
   the game requests or split the pack by component.

## Not measured

- The game accepting a served page (`DoFileJob` and target EXH).
- Font glyphs or layout.
- Other plugins reading English through Lumina.
- Preparation time, cache size, and frame time.

Those are in the in-game checklist, not in this pack-level coverage.
