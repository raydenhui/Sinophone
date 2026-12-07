# EXD metadata research

Date: 2026-12-01. Scope: the proposal to put translation metadata inside a replaced EXD page,
then use text matching to restore the original text for other readers.

> **Historical.** This research predates the ixion single-source pipeline. The native pack it
> describes as a sidecar is not the current data path; the plugin now reads the ixion raw EXD
> archive directly. The conclusion about not putting metadata in EXD cells still applies.

## Short answer

Do not put translation metadata into EXD pages.

The current split already gives the useful part of the idea:

- The native pack is a sidecar keyed by sheet, row id, and column.
- The page builder has the row id while it writes a page.
- Text matching can use a row id when the surface exposes one.
- The raw page can stay the official text when the sidecar has no value.

Injecting metadata into the page adds a compatibility risk without adding a new lookup path.

## The three options

### 1. Hidden metadata in an unused string column

Idea: keep the visible text original and put a small payload, such as `{"id":123}`, into a column
the game does not display. The plugin reads the payload by row id.

Why it does not work as a general rule:

- EXH defines a fixed row size and a fixed list of string columns. Adding a column means changing the
  schema, which the game, Lumina, and every sheet reader must accept.
- A string column is not automatically unused. Columns that look unused in the CSV can be script
  instructions, flags, or data the game reads. Sinophone already protects script columns for this
  reason.
- A displayed column is read by other plugins and by the game itself. A hidden column can still be
  read by another plugin that knows the schema.
- There is no universal column that is both unused by the game and safe for every sheet.
- The payload must still be a valid SeString. A JSON-looking string is not more robust than the
  native pack's existing row key.

A per-sheet audit could find a column that is truly unused, but the set would be small and fragile.
It would not cover the sheets that need the most help.

### 2. Visible payload, then restore original text

Idea: replace the displayed cell with a payload, hook the display path, and put the original English
or Japanese back for other readers.

Why it fails:

- The game reads the sheet before the plugin's addon hook runs. The payload is the value the game
  measured and drew unless the hook replaces it first.
- A direct Lumina reader does not run the hook. It sees the payload.
- Other plugins that compare sheet text to addon text see the payload and the restored text as two
  different values.
- A hook can cover one addon, not every reader. There is no global "give other plugins the original"
  layer in the current design.
- A malformed or oversized payload is a page the game cannot read.

This option has the lowest compatibility and the highest risk. It is not a candidate.

### 3. Sidecar JSON

Idea: leave EXD untouched and keep translations in a separate file, keyed by `(sheet, row id,
column, variant)`.

This is already the native pack. It gives:

- exact row identity without changing the sheet
- no payload in the game's data
- an easy fallback to the official text
- a cache key and download format the project already has
- a clean boundary for the page builder and the text presenter

The sidecar does not solve a line whose surface exposes no row id. That is an identity problem, not an
EXD problem. The fix is a probe or a row-id path on the surface, not a payload in the sheet.

## Comparison

| Option | Compatibility | Coverage gain | Complexity | Data size | Verdict |
| --- | --- | --- | --- | --- | --- |
| Hidden metadata column | Unknown; no universal safe column | None over sidecar | High | Adds bytes to pages | No |
| Visible payload + restore | Low; direct readers see payload | None over sidecar | Very high | Adds bytes to pages | No |
| Sidecar JSON | High; sheet stays original | Exact by row id | Low; already exists | Current native pack | Recommend |

## What the idea is good for

The useful part is the **id-first** direction, not the metadata injection:

- Use the native pack to map `(sheet, row id, column)` to Chinese.
- Read the row id from the game where it exists: event yield, addon `TextId`, `AtkValues`,
  `InstanceContentTextClip`, item row, nameplate row.
- Keep the English text as the fallback when no id exists.
- Use the overlay and text presenter where the sheet cannot be replaced without breaking another
  plugin.

That is also the recommended path for the new display pipeline.

## Open questions if the decision changes

If the project later wants to revisit option 1, answer these first:

1. Which exact column is unused by the game for the chosen sheet, and what evidence proves it?
2. Does the game read that column in any path that is not visible in the CSV?
3. Does the payload fit the SeString rules and the page size?
4. Which other plugins read the same column?
5. What happens when the sidecar and the payload disagree?
6. Does the payload survive a game patch that changes the EXH?

Until those answers exist, the sidecar is the only safe choice.
