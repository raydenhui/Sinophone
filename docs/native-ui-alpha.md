# Native UI

Status: merged into `main`. The default Native story profile pages story content and keeps
sensitive UI, name, item, action, and map sheets on text or overlay; users can also switch any
surface individually or turn on **Replace every sheet** (`PageAllSheets`) in the **Components** tab.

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
  first release uses `StoryPages = All`.
- Text-only first. Replacing ULD layouts is a later phase.
- Both CN and TC packs are built from the start.
- The native pack is a separate download. It is prepared before a restart.
- First run opens a setup window with Native story, Native text, and Overlay profiles, and a font
  check. `/sinophone setup` and the General-tab button reopen it.

## Why an internal library, not a second plugin

A second plugin would install twice, update twice, and need a second copy of the data, font, and
settings code. It would also fight the existing plugin for the same file-reader hook. The native
layer is the same product with a different data path.

`src/Sinophone.Native` is a plain `net10.0` library. It holds no Dalamud types, so every parser and
builder is tested in the normal test project. The plugin references it. A development flag, then
an alpha setting, turns the feature on. If the alpha fails, the plugin ships without it.

## The pack is keyed by sheet row, not English text

The current store is keyed by English text. One English line shared by several rows is the source
of the recurring lookup fixes.

The native pack is keyed by `sheet + row id + string column`. That id is what the game uses, and
what the page builder and the handlers both read. One English line can belong to a hundred rows;
each row keeps its own Chinese. No text match is involved on this path.

The pack feeds two consumers:

1. The page builder, which patches the sheet page the game reads.
2. A row-id index, which handlers use later for bilingual names and for Talk.
   Phase A builds the index and tests it; handlers start using it in Phase B.

## Architecture

```
CN/TC datamining CSV
        |
        v
Sinophone.DataPrep --native
        |
        v
Sinophone.native.<variant>.json.gz
        |
        +--> NativeSheetIndex (sheet, row, column index -> Chinese)
        |
        +--> NativePageBuilder (target EXH + original EXD page + pack)
                    |
                    v
             prepared page cache
                    |
                    v
             game file reader -> game Excel sheet -> native UI

Lumina / other plugins -> original English
```

Every surface has one owner. A sheet is either patched by the page service or written by a
handler, never both.

## Native pack

The pack is one gzipped JSON file per variant.

```json
{
  "FormatVersion": 2,
  "Language": "CN",
  "GeneratedAt": "2026-11-30T00:00:00Z",
  "GameVersion": "7.5",
  "Source": "ffxiv-datamining-cn",
  "Sheets": {
    "DefaultTalk": {
      "Columns": [
        { "Index": 20, "Name": "Text[0]" },
        { "Index": 21, "Name": "Text[1]" },
        { "Index": 22, "Name": "Text[2]" }
      ],
      "Rows": {
        "589840": ["……喂，你知道吗？", "", ""]
      },
      "Stats": {
        "RowsRead": 1,
        "CellsRead": 1,
        "EmptyCells": 2,
        "ProtectedColumns": 0,
        "SkippedMacroCells": 0,
        "SkippedInvalidCells": 0,
        "SkippedRows": 0
      }
    }
  }
}
```

The column indices come from the first row of the datamining CSV, the `key,0,1,...` row. That
number is the column's position in the sheet, not its byte offset; only the live EXH knows the
byte offset, which is a different number as soon as a column before it is wider than one byte.
The page builder matches each pack column to the live EXH string column by index and writes at the
EXH offset.

The third row gives each column type, so the tool takes only `str` and `string` columns. The `#`
row gives the name used in logs and in the coverage report. A column is protected when the sheet
is on the protection list; protected columns are not written.

A cell is the CSV text as it stands. `0` and an empty field mean "no translation here", so the
page keeps the original text. A cell with `<hex:...>` is decoded to bytes at build time. Textual
macros such as `<If(...)>` are converted to Lumina macro strings by `NativeMacroText` and encoded
with Lumina's `SeStringBuilder` at page-build time. A macro the converter does not know leaves the
cell English and is counted, because a wrong payload is worse than English.

Subrows (`123.1`) are skipped in Phase A and counted. They need a different row model.

## Page format and patch rule

An EXH file describes a sheet: fixed row size, string-column offsets, page table, and language
table. An EXD file holds the rows. A row is a fixed part plus a string pool. Each string column has
a pointer into the pool.

A page table entry holds the page's first row id and its row count. The game names the page file
after the first row id, `exd/<sheet>_<start id>_<language>.exd`, so that id is also the number the
reader asks for. The second field is only the row count and never a file number.

A sheet whose language table holds only `none` (for example `Map` and `TerritoryType`) has no
language variants. Its page file drops the language part: `exd/<sheet>_<start id>.exd`. The cache
must use the same name the game asks for, or the redirect never matches.

The builder copies the fixed part byte for byte. For each string column it finds the original
string, and if the pack has a translation, it encodes the translation and writes a new pointer and
pool entry. Every other byte stays. It then rebuilds the EXD row table and body.

Rules:

- Only string columns named in the pack are touched.
- A protected column is never touched.
- A macro the converter cannot encode, or a malformed row, is left original and counted.
- A pack column that is not a string column in the target EXH is refused, and the sheet is skipped.
  A game patch that adds a column therefore drops the sheet instead of writing the wrong cell.
- A page that does not parse is served original.
- A page with no changed cell is served as it was.

The pack is built against a game version. A game patch changes the EXH signature; the builder
detects the mismatch and skips the sheet until the pack is rebuilt.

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

## Building the native pack

The native pack is built by the Data workflow's `--native-preset talk` steps using `Sinophone.DataPrep`
and `NativeSheetCatalog`. On `main`, the scheduled and manual runs publish both the dialogue
artifacts and the native packs. Dispatch the workflow by hand after adding a sheet to the catalog:

```sh
gh workflow run data.yml
```

A sheet the catalog gained after the last published build is missing from the pack, and the
**Components** tab status reports it as *not in pack*. The schedule alone never fixes that, because
it only rebuilds when an upstream dump changes.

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
game is running, then asks for a restart. Startup only reads prepared files.

The cache key covers the game data version, variant, pack hash, pack format, and the enabled
component set. Prepared `.exd` files live in a shared per-environment pool (`NativePagePool` under
`native/pages/p_<hash>/z` and `.../b`, indexed by `pool.json`), with lightweight route manifests in
`configs/`. Switching components or toggling **Use native pages** reuses already-built sheets from
the pool and builds only newly enabled sheets instead of rebuilding everything from scratch. Pressing
**Prepare pages** explicitly clears and rebuilds the active environment pool.

The product cache is in `NativePageService` under `native/pages`. The development probe uses a
separate directory under `native/probe`, so a probe never changes a user's display.

## Phase A scope

This phase proves the data path and one real sheet.

Deliverables:

- `Sinophone.Native` library with the pack model, pack reader, row-id index, EXH/EXD reader and
  builder, text encoder, page builder, and page cache.
- `Sinophone.DataPrep --native` with `--native-sheets <list>` or `--native-preset talk` to build a
  pack from the CN/TC CSV folders. Both variants use the same code.
- Tests for every parser, builder, encoder, cache rule, and fail-open path.
- A development probe in the Testing tab. It builds pages for one chosen sheet from the live
  target data and pack, can log `.exd` reads, and can serve the built pages from the probe folder
  while the toggle is on.
- One real sheet built and checked in game, starting with `DefaultTalk`.
- This document.

Not in Phase A (some of this was added in the later phases below):

- The native pack download.
- Handlers reading the row-id index.
- ULD or layout changes.
- Merging any of this to `main`.

## Phase A implementation

The code for the library, the command, and the probe is on the feature branch. The exact
commands:

```sh
# Build one sheet for one variant.
dotnet run --project tools/Sinophone.DataPrep -- \
  --native --source <cn-csv-dir> --language CN \
  --native-sheets DefaultTalk --game-version <patch> \
  --output <plugin-config>/native/Sinophone.native.cn.json.gz
```

Put the pack at `<plugin-config>/native/Sinophone.native.<cn|tc>.json.gz`. In the Testing tab,
open **Native page**, enter `DefaultTalk`, and press **Build pages**. The probe reads the live
target `exd/DefaultTalk.exh` and each page through Lumina, patches the pages, and writes them
under `<plugin-config>/native/probe`. Turn on **Serve the built pages** and restart the game.
The read log shows the `.exd` paths the game asks for.

The probe is a development path. It does not touch the product settings, and it serves only
files under its own folder. Turning the plugin off drops the hook; the probe cache stays until
**Clear probe pages** is pressed.

## Product alpha: phases B to E

The probe path grew into the product path on the same branch:

- `NativePageService` prepares the enabled sheets from the pack and the live target EXH/EXD, writes
  a cache keyed by game version, variant, pack hash, conversion, client language, and the enabled
  rules, then serves the pages through the game file reader.
- `NativeUiPolicy` maps each settings group to sheets. Talk, selection, battle talk, chat
  bubbles, names, items, actions, place names, and menus can be enabled separately.
- Short names use `NativePageTextMode.Bilingual`, which writes `中文 (English)` with the game's own
  original bytes. A masked name stays masked.
- Selection and menu rules include the separate sheets, not only `Addon`: `Warp`, `CustomTalk`,
  `SpecialShop`, `TopicSelect`, `InclusionShopCategory`, `Treasure`, `GimmickBill`, `MainCommand`,
  `ContentFinderCondition`, and `Aetheryte`. `CustomTalk` keeps its `Name` and protects its
  script-opcode columns.
- Existing handlers check `NativeUiPolicy.Claims`. When the native page is serving, the handler
  stops, so one line is never written twice. A missing pack or a failed preparation leaves
  `NativeUiRuntime.Serving` false and the old handler keeps working.
- The **Components** tab has the game-pages bar (master switch, Prepare/Clear buttons, status),
  the `Replace every sheet` override, and the per-surface mode and **Show English** table; the
  **Data** tab holds the raw EXD source downloads and technical paths.
- Textual macros are converted through `NativeMacroText` and Lumina. The checked-in CN samples and
  real `DefaultTalk` macro rows encode and validate.
- The Talk preset now includes every script page under `content/`, `custom/`, `cut_scene/`,
  `dungeon/`, `guild_order/`, `leve/`, `opening/`, `quest/`, `raid/`, `shop/`, `story/`, `system/`,
  `transport/`, and `warp/`. The first string column of those pages is the text key; only the
  remaining text columns are written. This covers side quest and extra-content dialogue as well as
  the static Talk sheets.
- Gubal is detected and native pages stay off, so two `.exd` redirects do not fight.

The alpha still has deliberate gaps:

- Quest script pages are included with the Talk preset. They also carry journal and objective
  text in some rows; that text is written wherever the game reads the same page. A static sheet
  page with no script page, such as the quest journal view itself, remains out.
- The data workflow builds and publishes `Sinophone.native.cn.json.gz` and
  `Sinophone.native.tc.json.gz` next to the dialogue artifacts. The updater downloads them into
  `native/` when the master switch is on; the **Components** and **Data** tabs also offer a
  download button. A local
  pack built with `--native-preset talk` can be copied in by hand.
- The page cache is prepared ahead of time; a page the game already read needs a restart.
- ULD/layout work is not done. A long Chinese line can overflow a window laid out for English.
- A sheet absent from the CN/TC dump or a macro the converter does not know stays English.

The exact pack command:

```sh
dotnet run --project tools/Sinophone.DataPrep -- \
  --native --source <cn-csv-dir> --language CN \
  --native-preset talk --game-version <patch> \
  --output <plugin-config>/native/Sinophone.native.cn.json.gz
```

Run it again with the TC source and `Sinophone.native.tc.json.gz`. The PowerShell script wraps both.

## Raw EXD source

The text pack cannot encode every macro. The plugin downloads the exact CN/TC Excel page bytes
from ixion's per-server releases (`sdo` for CN, `userjoy` for TC). The archive is the raw `0a0000`
SqPack data, not GP `rawexd` and not `export.py`.

The raw pages are used for the Chinese-only components: Talk, Selection, Menus, Battle talk, and
Chat bubbles. Names, items, actions, and map stay on the text page builder, because they need the
target English cell for `中文 (English)`.

Rules:

- Raw pages are used only when the target and source EXH have the same fixed row, string-column
  layout, and page table.
- The source version must match the target, or share the same major/minor version. A minor
  mismatch is reported in the status; every sheet is still checked before use.
- A missing raw page or an incompatible sheet falls back to the text page.
- On start, the plugin checks the latest ixion asset for the selected variant. A newer asset
  starts a background download. A source that is already the latest is kept; the plugin never
  downgrades to the target patch, because the TC source can be newer than the global client and
  still be behind CN in content. The target patch is not a ceiling: a source ahead of the target
  is used while each sheet's layout matches. The text pack serves until the download is loaded.
- CN `sdo-2026.11.03` matches the target and reaches 100% for the included components. TC's
  available raw asset is `userjoy-2026.11.05` against a `2026.11.03` target; a few sheets and
  pages still fall back until an exact TC archive or a CN-to-TC page conversion is added.
- The download is large. It runs in the background; the **Data** tab shows its status and can
  start or clear it by hand.

With a matching raw source, the 494 macro cells that the text pack skips are served exactly.

## Variant fallback

The General tab's **Use fallback variant** setting also applies to native pages. When it is on:

1. `NativeRawDataStore` downloads both the selected variant's and the other variant's ixion raw EXD
   archives, and `NativePackStore` loads both native packs.
2. On the raw route, `NativePageService` merges in three tiers: primary raw page first, then the
   fallback raw page (converted to the selected script with `NativeTextScript.ConvertLiterals` so
   SeString macros stay intact), and then the fallback native pack for any remaining empty or
   non-Han cell. When a sheet is missing or layout-incompatible in the primary raw archive, the
   converted fallback raw archive can serve it directly.
3. On the text page route (script pages, short names, and sheets without a compatible raw page),
   `NativeSheetFallback` fills empty cells and missing rows from the fallback native pack and
   converts only those fallback cells with OpenCC.

The selected variant's own text always wins, and a cell that already holds Han text is left alone.
The page cache key includes the fallback setting, the fallback raw version, and the fallback pack
hash, so changing any of them rebuilds the cache.

## Display profiles

The **Components** tab provides 4 quick presets (**Full Chinese**, **Plugin-safe (Story & Names)**,
**Story only (Minimal)**, **Overlay only (No font mod)**) and groups all 15 surfaces into three
classes (**Story & Dialogue**, **Names & World**, **UI & Systems**) with per-class bulk mode
combos and per-surface mode selectors (`Off`, `Full native (replaces data)`,
`Compatible native (plugin-safe)`, `Overlay`), plus a **Show English** checkbox on the four name
surfaces (nameplates, item names, actions, and place names). **Replace every sheet** (`PageAllSheets`)
is available in the developer **Testing → Native page** sub-tab. Legacy `Auto`, `StoryPages`, and
`PageSensitiveSheets` fields remain in `Configuration` for version-5 migration compatibility.

`NativeUiPolicy.ModeFor` is the runtime decision, and the page service asks `PageRequested` before
preparing a rule. When `PageAllSheets` is on, it overrides every per-surface mode. The restart
notice appears only when settings switch a surface into or out of game pages. The first-run window
applies Native story, Native text, or Overlay; `/sinophone setup` and the General tab button reopen
it.

## Phase A gate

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
  NativeArtifact.cs          pack model
  NativeArtifactBuilder.cs   CSV records -> sheet
  NativeProtection.cs        sheets and columns the builder never writes
  NativeTextEncoder.cs       CSV text -> SeString bytes
  NativeSeString.cs          payload length validation
  NativeSheetIndex.cs        (sheet, row, column index) -> text
  NativePack.cs              load/save/hash
  ExhSchema.cs               EXH reader
  ExdFile.cs                 EXD reader/builder
  ExdPageBuilder.cs          patch one page
  NativePageSetBuilder.cs    every page of one sheet, named for the game
  NativePageCache.cs         cache key, read, write, clear
  NativeMacroText.cs         datamining macro notation -> Lumina macro string
src/Sinophone/NativeUi/
  NativeUiPolicy.cs          component groups, sheet rules, runtime claim
  NativeSheetFilter.cs       keep only the name columns a rule owns
  NativePackStore.cs         load the pack for the selected variant
  NativePageService.cs       prepare, cache, serve, status
  GameFileRedirectHook.cs    the game file reader redirect
src/Sinophone/Data/LuminaMacroEncoder.cs       macro string -> SeString bytes
src/Sinophone/UI/ConfigWindow.NativeUi.cs      game-pages bar and Data-tab raw section
src/Sinophone/Diagnostics/NativePageProbe.cs   dev-only build and serve probe
tools/Sinophone.DataPrep/NativePackCommand.cs  --native command
tests/Sinophone.Tests/Native*.cs               tests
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
`PrepareEverySheet` and `PrepareRawRule` pass each raw page through `ExdPageBuilder.FillEmptyCells`,
which iterates the live game's rows: it keeps every non-empty Chinese cell byte for byte, fills
empty cells and missing rows from the live page, and drops rows absent from the live page. The
output therefore matches the live game's exact row set, including sparse sheets. Both paths log the
rows and cells taken from the live page, per sheet. The configuration sharing window came out blank
this way before the fill.
