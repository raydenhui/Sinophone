# 1.0.0 checklist

The gates that make 1.0.0 a feature-complete, stable, usable release rather than a long alpha.
Every item has a way to verify it: a test, a coverage number, or a row in
[native-mode-checklist.md](native-mode-checklist.md). An item nobody can check is a wish, not a gate.

The 1.0.0 definition, in the project's own words:

- The translation is displayed correctly on every surface that shows it.
- The configuration is complete and lets a player shape the display.
- The major text that carries quest and game-story content has a translation component.

Status: in progress. Scope reviewed 2026-12-09 against v0.6.1 (`main`). The native pipeline and
one-click `SinophoneCJK` font hot-reload are shipped; the first-run default preset is
**Plugin-safe**, **Full Chinese** pages every page-capable surface, and **Story only** pages the
story surfaces. `#300`, `#184`, `#279`, `#275`, `#250`, `#231`, and `#253` are closed, and
`#283`–`#286` (addon-anchored overlays) are deferred past 1.0.0. Remaining 1.0.0 gates: `#287`
(remove legacy config flags), `#252` (`coverage-baseline.json` refresh), `#306` (`SinophoneCJK`
in-game check, closing `#298`/`#299`), `#280` (live second-plugin check), and `#288` (final
acceptance pass).

## 1. Story coverage

After #348 and #349 on the ixion pipeline, Selection reaches 98.2 % (TC, 15,362 / 15,647) and
98.0 % (CN, 16,328 / 16,655) across 22 sources (100.0 % on all 21 non-Addon selection sheets),
Talk / Battle talk / Chat bubbles / Item name / Nameplates are 100.0 %, and `Runtime text` is
7 / 9 (77.8 %).

The committed `tools/Sinophone.Coverage/coverage-baseline.json` still dates from 2026-11-30
(pre-ixion). Refreshing it against v0.6.1 (`Test-Coverage.ps1 -Baseline`) is tracked in #252.

### Required for 1.0

- [x] **Quest journal and objective text.** The **Quests & Journal** component covers
      `Description`, `Quest`, and journal sheets in Full native mode (#184 closed). Compatible
      native Journal presenters are deferred past 1.0.0 since few plugins read these sheets.
- [x] **Quest accept and complete dialogs.** Covered by **Quests & Journal** in Full native mode
      (#184 closed); Compatible native presenters are deferred past 1.0.0.
- [ ] **`TalkSubtitle` in-game check.** The band takes the line from its `AtkValues`; the overlay is
      the fallback. Implemented by #200. Verify on a voiced cutscene with a font mod and with no
      font, and note whether a long line scales or runs past the band. Close #199 after.
- [ ] **Duty story text.** `ContentTalk`, `InstanceContentTextData`, and battle talk in all three
      styles (plain, image, sound) are implemented. The remaining check is a queued line and a line
      that arrives while another is on screen.
- [x] **Every sheet in `Sources.cs` that is shown by nobody** has a written reason to stay English:
      `CSBonusTextData`, `GoldSaucerTextData`, and `MKDLore.Name`. `Warp` is now measured as a
      selection source, and `GimmickBill` as a Talk source.
- [x] **`EventItem` names in the item tooltip.** `ItemNameHandler.ParseHoveredItem` sends ids at
      or above 2,000,000 to `EventItem`, and `Resolve`/`GetEnglishName` read that sheet for both
      languages. `ItemNameHandlerTests` covers the split and the lookup.
- [ ] **One representative story and duty sample** played with Debug logs, and every miss in that
      log triaged into fixed, `ambiguous: no speaker`, or `client label`. Two to three hours of
      story and duty content replaces a full expansion run.
- [ ] **Coverage gate.** Refresh `tools/Sinophone.Coverage/coverage-baseline.json` against the
      ixion pipeline (#252), keep script lines at least 97 % and Talk / Selection at least 98 %,
      and pass `Test-Coverage.ps1 -Gate` cleanly (covering both resolved and exact counts).

### Gate

- No story surface in the list above left undecided.
- `Test-Coverage.ps1 -Gate` passes after the data changes.

## 2. Display correctness

- [ ] Every row in [native-mode-checklist.md](native-mode-checklist.md) ticked.
- [ ] Two font configurations cover the resource sets: a font mod and no font. One Penumbra
      spot-check confirms a TexTools font or no font does not fight it. The built-in replacement
      can serve the same font in either run.
- [ ] No line draws outside its box, wraps into a fragment, or shows a macro (`<Sheet(`,
      `<StringParameter(`, `<Unknown60>`).
- [ ] Selection dialogs: a two-line Chinese prompt in a one-line dialog, a long option list, and an
      icon prompt.
- [ ] Item tooltip and nameplates: a long name, the two-language form, and a masked `???`.
- [ ] Chat bubbles: yells and default balloons, short and long lines, several at once, and a bubble
      whose line has no translation.
- [ ] Native "what other readers see" written per surface in
      [translation-workflow.md](translation-workflow.md). Page mode changes the sheet for every
      reader; text and overlay modes restore or leave the original. The Compatibility profile is a
      later release, not a silent fallback.

## 3. Configuration

- [x] Every surface has an Off/Full native/Compatible native/Overlay choice where the mode exists,
      in one Components table, plus a **Replace every sheet** override in the Testing section.
- [x] First-run setup: a 5-step wizard (language, font choice, source, preset, summary) with four
      presets; the user picks one. The wizard shows a live font preview but does not run an
      automatic font probe.
- [x] Game-page edits stage behind **Apply game pages** (shown only when pending changes exist),
      flushing lazy-loaded `RingBuffer` sheets live while keeping the restart notice for
      startup-loaded `HashTable` sheets; text and overlay changes apply without it.
- [ ] Overlay: position, lock, click-through, width, font size, custom font path, per-component
      appearance overrides.
- [ ] Game font: download the unified Sinophone CJK pack, add a `.ttmp2`, list/select/remove packs,
      select the game's original font, and apply live with **Apply & reload font** (no restart
      required; button hides when the selection matches the active font, and removing a served pack
      defers disk cleanup until unload). The downloaded pack carries its SIL OFL license and is
      designed to cover window titles and tabs; #306 records the in-game check. With the original
      font selected and applied, active routes clear without unhooking `FileThread` readers mid-session.
- [ ] Data: variant, fallback, conversion, auto-update, manual update, and a status readout.
- [ ] Logs: one group per component, plus diagnostics; hidden groups cost nothing.
- [ ] Fresh-install audit: what a new player sees with no Chinese font, and with one. The defaults
      are part of the product, not an afterthought.
- [ ] Config version and migrations documented: selection dialogs, the dev build's all-on switch,
      the surface preferences and story policy (version 5), the font pack list and selection plus
      the old single-path migration, and every field that **Reset All** resets or preserves. Reset
      leaves a working install.

## 4. Stability and performance

- [ ] Frame time measured with every component on, in a city and in an eight-player duty: no visible
      hitch on a bubble stream, a battle talk line, or a data reload.
- [ ] Per-frame paths allocate nothing (Talk reapply, bubble sync, tooltip, nameplates), reviewed
      against [logging-and-performance.md](logging-and-performance.md).
- [ ] Every hook fails open and logs; a failed hook leaves English and never throws into the game.
      The nameplate update runs through `HookGuard` like the other callbacks.
- [ ] Data: background download, cache rebuild, fallback raw archive, offline start, corrupted raw
      source.
- [ ] A two-hour session with everything on: no growth in the buffered state, no hitch on reload.
- [ ] Failure modes: no data, half-downloaded data, wrong variant, plugin reload mid-dialogue.

## 5. Release hygiene

- [ ] [architecture.md](architecture.md), [translation-workflow.md](translation-workflow.md),
      [testing.md](testing.md), [text-coverage.md](text-coverage.md), and `AGENTS.md` match the code.
- [ ] The three readmes agree, including the font wording.
- [ ] Manifest fields reviewed; the release notes list every pull request since the previous tag.
- [ ] CI builds and tests a clean checkout; the release workflow verified on a tag.
- [ ] The `data` release holds the ixion manifest and stays separate from the plugin `latest`
      release.
- [ ] The font pack is built and checked locally, then `SinophoneCJK.zip` and its license are
      uploaded to the `font` release; no workflow builds it.
- [ ] Non-goals written down, so 1.0 can be reached (see below).

## Non-goals for 1.0

Stated here so they do not creep back into the gates:

- **New addon-anchored overlays (`#283`–`#286`).** Selection, Battle talk, and Target info
  overlays are deferred past 1.0.0. One-click hot-reloaded `SinophoneCJK` plus **Plugin-safe**
  Compatible native mode already covers these surfaces while preserving English for other plugins.
- **Compatible native Quest Journal presenters.** Full native covers **Quests & Journal**
  (`Description` and quest/journal pages); Compatible native presenters are deferred past 1.0.0.
- **Runtime-built text** beyond the classes the coverage tool measures (player name, blank gap,
  client labels). Text with no source row stays English by design.
- **Native menus, lists, and shops in the compatibility profile.** The first release can page
  story and menus, but sensitive UI stations stay on text or overlay. Whole-UI replacement is not
  the compatibility goal.
- **Shipping font data.** The plugin can replace the game font from a pack the user already has;
  the pack is copied into the plugin config folder when it is added, and the plugin ships no font
  files. A pack built for the Chinese client is refused, because the global client never loads
  those files.
- **Windows that draw no story text.** `CSBonusTextData`, `GoldSaucerTextData`, and `MKDLore.Name`
  stay English unless a later review finds one of them carries story text. (`Warp` is covered as a
  Selection source.)
- **Script dialogue on a non-English client.** Sheet surfaces are keyed by row id and work in any
  language the global client offers. A script line with no row id is keyed on the English dump, so
  it can stay English. This is a known limit, not a 1.0 gate.
