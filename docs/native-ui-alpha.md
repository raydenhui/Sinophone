# Native UI alpha

Status: design for the alpha. The work lives on `probe/native-ui`, which only accepts pull
requests. Nothing here ships on `main` until the alpha gates pass.

This feature moves translation from the Sinophone overlay into the game's own UI. The game draws
Chinese because it reads a patched sheet page, not because a handler wrote over a node. Overlays
stay for the surfaces where the layout must stay under our control, such as Talk.

## Decisions

- The feature is part of the existing plugin, in an internal `Sinophone.Native` library. It is not
  a second plugin.
- Talk uses native text by default. Most lines do not need both languages. The overlay stays an
  option for users who want to keep the game's own prompt text and the translation above it.
- A short name shows Chinese first and English in brackets on one line: `中文 (English)`. Item
  tooltips use the same string on the line the tooltip already draws. This matches what the
  current handlers show.
- Other plugins read the original English by default. The game UI can be Chinese; Lumina is not
  shadowed.
- Story surfaces come first. Journal, quest text, Talk, subtitles, selection, and battle talk are
  the alpha targets.
- Text-only first. Replacing ULD layouts is a later phase.
- Both CN and TC packs are built from the start.
- The native pack is a separate download. It is prepared before a restart.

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
        +--> NativeSheetIndex (sheet, row, offset -> Chinese)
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
  "FormatVersion": 1,
  "Language": "CN",
  "GeneratedAt": "2026-11-30T00:00:00Z",
  "GameVersion": "7.5",
  "Source": "ffxiv-datamining-cn",
  "Sheets": {
    "DefaultTalk": {
      "Columns": [
        { "Offset": 20, "Name": "Text[0]" },
        { "Offset": 21, "Name": "Text[1]" },
        { "Offset": 22, "Name": "Text[2]" }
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

The column offsets come from the first row of the datamining CSV, the `key,offset,...` row. The
fourth row gives each column type, so the tool takes only `str` and `string` columns. The `#` row
gives the name used in logs and in the coverage report. A column is protected when the sheet is on
the protection list; protected columns are not written.

A cell is the CSV text as it stands. `0` and an empty field mean "no translation here", so the
page keeps the original text. A cell with `<hex:...>` is decoded to bytes at build time. Phase A
does not encode textual macros such as `<If(...)>`; it skips those cells and counts them. Most
dialogue is plain text. The macro encoder is a Phase B item, because a wrong encoding is worse
than English.

Subrows (`123.1`) are skipped in Phase A and counted. They need a different row model.

## Page format and patch rule

An EXH file describes a sheet: fixed row size, string-column offsets, page table, and language
table. An EXD file holds the rows. A row is a fixed part plus a string pool. Each string column has
a pointer into the pool.

The builder copies the fixed part byte for byte. For each string column it finds the original
string, and if the pack has a translation, it encodes the translation and writes a new pointer and
pool entry. Every other byte stays. It then rebuilds the EXD row table and body.

Rules:

- Only string columns named in the pack are touched.
- A protected column is never touched.
- A macro or malformed row is left original and counted.
- If the source EXH and target EXH disagree on a string offset, the sheet is skipped.
- A page that does not parse is served original.
- A page with no changed cell is served as it was.

The pack is built against a game version. A game patch changes the EXH signature; the builder
detects the mismatch and skips the sheet until the pack is rebuilt.

## Cache and restart

Native pages must be ready before the game asks for them. The plugin prepares the cache while the
game is running, then asks for a restart. Startup only reads prepared files.

The cache key covers the game data version, variant, pack hash, pack format, and the enabled
component set. A changed key is a rebuild, not a trusted cache.

Phase A does not wire the product cache into the plugin. The development probe uses a separate
directory under `native/probe`, so a test never changes a user's display.

## Phase A scope

This phase proves the data path and one real sheet.

Deliverables:

- `Sinophone.Native` library with the pack model, pack reader, row-id index, EXH/EXD reader and
  builder, text encoder, page builder, and page cache.
- `Sinophone.DataPrep --native` and `--native-sheets <list>` to build a pack from the CN/TC CSV
  folders. Both variants use the same code.
- Tests for every parser, builder, encoder, cache rule, and fail-open path.
- A development probe in the Testing tab. It builds pages for one chosen sheet from the live
  target data and pack, can log `.exd` reads, and can serve the built pages from the probe folder
  while the toggle is on.
- One real sheet built and checked in game, starting with `DefaultTalk`.
- This document.

Not in Phase A:

- Product settings, component modes, and the native pack download.
- Handlers reading the row-id index.
- Textual macro encoding.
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

## Phase A gate

- Every test passes.
- A pack built from the fixture CSV has the expected sheet, columns, rows, and gap counts.
- A synthetic EXD page round-trips unchanged when no cell changes.
- A patched page keeps every non-string byte and every protected cell.
- A malformed page, a bad pack, and a wrong sheet all leave the original page.
- In game, the probe builds the `DefaultTalk` pages from the live target EXH/EXD, the read log
  shows the game reading `.exd` files, and the served page draws Chinese after a restart. If the
  file hook cannot serve a page, the result is recorded and Phase B stops at the probe; the
  row-id handler path is still useful.

## Phase B outline

- Add the row-id index to the translation store and let Talk, selection, battle talk, and short
  names read it by id.
- Add the textual macro encoder.
- Add the product cache, the prepare-and-restart flow, and the component settings.
- Build story sheets and measure coverage per component.

## File map

```
src/Sinophone.Native/
  NativeArtifact.cs          pack model
  NativeArtifactBuilder.cs   CSV records -> sheet
  NativeProtection.cs        sheets and columns the builder never writes
  NativeTextEncoder.cs       CSV text -> SeString bytes
  NativeSeString.cs          payload length validation
  NativeSheetIndex.cs        (sheet, row, offset) -> text
  NativePack.cs              load/save/hash
  ExhSchema.cs               EXH reader
  ExdFile.cs                 EXD reader/builder
  ExdPageBuilder.cs          patch one page
  NativePageSetBuilder.cs    every page of one sheet, named for the game
  NativePageCache.cs         cache key, read, write, clear
src/Sinophone/Diagnostics/NativePageProbe.cs   dev-only build and serve probe
tools/Sinophone.DataPrep/NativePackCommand.cs  --native command
tests/Sinophone.Tests/Native*.cs               tests
```
