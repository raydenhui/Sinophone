# Testing

### Running tests

Run `pwsh -File scripts/Test.ps1` to build and run both test suites offline in Release mode.
By default it builds through `tests/Sinophone.Tests.slnf` (skipping unrelated tools and
`DalamudPackager` zipping).

Fast-path options for local iteration:

```sh
pwsh -File scripts/Test.ps1 -Suite Unit                                   # unit tests only
pwsh -File scripts/Test.ps1 -Suite Integration                            # integration tests only
pwsh -File scripts/Test.ps1 -Suite Unit -NoBuild -Filter "FullyQualifiedName~MacroNormalizer"
pwsh -File scripts/Test.ps1 -NoRestore                                    # skip NuGet restore
```

### Unit tests

Every function that can be tested without the game gets a unit test. Priority order:

1. `MacroNormalizer.NormalizeKey` and `CleanForDisplay`. Macro stripping, invisible characters,
   whitespace collapse, line break handling, empty input.
2. `TranslationStore` lookup: exact match, missing key, empty key, fallback ordering.
3. `Configuration` defaults and `ConfigWindow` reset behavior.

Use xUnit. Put unit tests in `tests/Sinophone.Tests/` under the matching domain subfolder
(`Data/`, `Display/`, `Handlers/`, `NativeUi/`, `Native/`, `Fonts/`, `Diagnostics/`, `UI/`,
`Localization/`, `Logging/`, `Plugin/`, `Coverage/`), with shared test builders and fakes in
`TestHelpers/`. Keep `namespace Sinophone.Tests;` flat across subfolders so `dotnet test --filter`
names stay short and stable. Name tests `Method_Behaviour_WhenCondition`.

Test projects use `Dalamud.NET.Sdk` only to resolve `DalamudLibPath`, and
`tests/Directory.Build.targets` flips the Dalamud references to `Private="true"` so they are
copied next to the test assemblies. Without that, tests fail at runtime with
`Could not load file or assembly 'Dalamud'`.

### Integration tests

These cover the parts that wire systems together. Put them in `tests/Sinophone.IntegrationTests`.
They use the checked-in fixture and run offline, so they do not need a game install.

Required coverage:

- `TranslationStore.Load` reads the fixture artifacts and resolves every fixture row.
- The artifact on disk has the shape `TranslationStore` and `SheetCatalog` expect.
- `TalkHandler.Resolve` picks the right content for a line, for both variants.

Addon events cannot be tested outside the game. Dalamud keeps the addon args constructors
internal, so do not try to fake them. Test the decision logic directly through
`TalkHandler.Resolve`, and cover the rest with the in-game checklist.

### Test data

Do not commit full translation artifacts. They are large and change every game patch.

Commit the small fixture in `tests/fixtures/` instead: eight real rows per sheet and a few script
lines, in both variants, plus the English text in `rows.json`. It is checked in, so tests are fast
and offline.

The fixture is checked in and treated as a frozen test input. The old
`scripts/Update-TestFixture.ps1` and DataPrep `--fixture` mode were removed with the CSV pipeline,
so there is no generator now. Do not hand-edit `rows.json` or the `.json.gz` files.

### Writing tests

- Do not mock what you can test directly. `MacroNormalizer` is a static class with no services;
  test it plainly.
- Each test checks one behaviour, and the name says which: `Load_FallsBackToOtherVariant_ForMissingKeys`.
- A failing test should tell you what broke. Assert on the specific value, not just "not null".
- When a test fails, decide whether the test or the code is wrong before changing either.
  `NormalizeKey_StripsLineBreakMacros` failed on first run and exposed a real bug: `<br>` was
  deleted instead of becoming a space. Fix the code, not the test.

### Property tests

A rule that says "for every line" or "for every input" is tested by generating many inputs,
not by adding one more example. `CjkLineWrapperPropertyTests` and `MacroNormalizerPropertyTests`
build a few thousand lines from a fixed seed and check the rule on all of them.

- Generate from a seed. A failure then names one input and always names the same one.
- Generate realistic shapes, not random characters. A line that starts with two speaker aliases
  is not a shape the dumps write, so a rule that fails on it is testing something the game
  cannot produce. `CjkLineWrapperPropertyTests` found exactly this: the mark rules hold on
  Chinese text, not on arbitrary mixes of marks.
- Assert the rule the code promises, not a stronger one. `CjkLineWrapper` can leave a line
  starting with a closing mark when the run of marks is longer than the line. The test says so
  instead of failing on a case the code never claimed to handle.
- Check the test can fail. Break the rule in the source, watch the property test go red, then
  put it back. A property test that passes over input it never rejects proves nothing.

The suite now holds the template matcher, the three gender and time neutralizers, conditional text
and SeString branches, the display normalizer, the store's fail-open lookup and shared-line refusal,
name and kana matching, bubble geometry, the CSV / Addon-macro / conversion pipeline, the cache key,
the yield identity, the coverage gate, and the harness settle rule.

### Hook callbacks fail open

Every handler callback is called by the game inside a frame, so a throw there can reach the
game. `HookGuard.Run` catches it, logs a warning, and leaves the English text. A new handler
routes its callback through it; `HookGuardTests` checks the guard, so the rule is tested once
instead of once per handler. The older handlers keep their own `try/catch`.

### Coverage suite

`tools/Sinophone.Coverage` verifies and measures component coverage across **both** Full native
(`NativePage`) and Compatible native (`InGameText`) modes. Run it offline for static contract
verification or against installed ixion raw data after a data update or before a release:

```sh
pwsh -File scripts/Test-Coverage.ps1 -AuditStatic      # offline static audit (zero data needed; works on Linux/Windows)
pwsh -File scripts/Test-Coverage.ps1                   # both modes (tc), using the installed ixion raw source
pwsh -File scripts/Test-Coverage.ps1 -Mode page        # Full native EXD/EXH evaluation only
pwsh -File scripts/Test-Coverage.ps1 -Mode in-game     # Compatible native lookup/handler evaluation only
pwsh -File scripts/Test-Coverage.ps1 -Variant cn       # simplified data
pwsh -File scripts/Test-Coverage.ps1 -Language ja      # measure the sheet text a JP client shows
pwsh -File scripts/Test-Coverage.ps1 -Gate tools/Sinophone.Coverage/coverage-baseline.json
pwsh -File scripts/Test-Coverage.ps1 -Baseline tools/Sinophone.Coverage/coverage-baseline.json
pwsh -File scripts/Test-Coverage.ps1 -Gaps -Variant tc
```

What it checks:

- **Offline static audit (`-AuditStatic` / `--audit-static`)**: Needs no ixion archive and no EN
  CSVs. Inspects `SurfaceRegistry`, `ComponentPresets`, `NativeUiPolicy`, `NativeProtection.Default`,
  `RawExdTranslationLoader.SheetSpecs`, and `SurfaceCoverageCatalog` to catch dead or blocked rules,
  broken `SupersededByPageSurface` links, invalid `SlotGroups` or `BilingualStringSlots`, and
  mismatches between `InGameText` and `NativePage` sheet ownership. Exits non-zero on any error.
- **Full native (`NativePage`) evaluator**: Evaluates all 38 page-capable components (static rules,
  scripts, and `ClassifyDynamicSheet`) against live EXH schemas from `NativeRawPageSource`, checking
  slot bounds, `NativeProtection.Default.AllowedStringSlotsFor`, bilingual slot intersections, and
  CJK-vs-ASCII slot sanity (catching inverted column slots like `ConfigKey` slot 0 vs slot 1).
- **Compatible native (`InGameText`) evaluator**: Probes all 24 Compatible native components through
  the real `TranslationStore`, `NativeSurfaceLookup`, `QuestLookup`, `DutyLookup`, `ShopLookup`,
  `MapLookup`, `MenuLookup`, `CollectibleLookup`, `ChatLogLookup`, and handler policy pipelines.
  Tracks `ResolvedShowEnglish` separately from `ResolvedById`. Pass `--game-sqpack <dir>` to pair
  script sheets with a local game SqPack instead of skipping scripts.
- **Offline xUnit drift guards** (run automatically by `scripts/Test.ps1`):
  - `ComponentCoverageContractTests` and `NativeUiPolicyInvariantTests` verify every component's
    declared modes, sheet rules, slot splits, `NativeProtection` compatibility, and `SurfaceCoverageCatalog`
    bindings.
  - `ComponentDocsSyncTests` verifies [component-coverage.md](component-coverage.md) stays in exact
    sync with `SurfaceRegistry`, `ComponentPresets`, `EnglishStrings`, and `SurfaceCoverageCatalog`.

It writes `coverage.md` and `coverage.json` next to the raw source (and `static-audit.md`/`.json`
when `-AuditStatic` is run with `-Out`). Additional legacy details for the text-store probes:

- Loads the text side of each sheet from the xivapi/ffxiv-datamining CSVs, downloaded once and
  cached, so the store can be built without the game. `tools/Sinophone.Coverage/Coverage/Sources.cs`
  says which sheet feeds which component; a sheet that gains a handler has to gain a line there.
  A sheet with no component is listed under "indexed but not measured" and must give a reason, or
  the report treats it as a forgotten surface.
- Measures one client language at a time. `-Language` defaults to `en`; `ja`, `de`, and `fr` measure
  the sheet text that client shows. Script lines stay keyed on the English dump, so a run in
  another language covers the sheet surfaces only, and the report names the language it measured.
- Enumerates every English string a component can show: every row, slot, and conditional branch,
  plus every script-dump key.
- Runs each one through that component's own `Resolve`, not a copy of it. The display half is not
  measured: no node, overlay, or font is involved.
- Reports four numbers per component. **Text** is the lookup as a miss sees it, with the line alone.
  **Id** adds the row id the game sometimes passes, which is what separates two lines that share one
  English string. **Exact** checks the returned Chinese against the row's own Chinese; **Exact by
  id** repeats it on the id path. For a `VOICEMAN` key the id column also carries the scene number
  from the key, because that is what the game reads out of the cutscene path when the line plays in
  one.
- Divides `Text %` and `Id %` by translatable cases (`cases - no Chinese`). A row the CN/TC data
  never localised is a data gap, not a matcher miss. The report lists those rows apart.
- Lists every indexed sheet with no component, with the reason it stays English. A missing reason
  is a gap, not a decision.
- Writes `gaps.md` and `gaps.json` with `-Gaps`: every English row with no CN/TC text, named by
  sheet, row, and slot. This is the data-gap report for #253, and it runs offline.
- Writes a per-source table, so a miss can be traced to a sheet rather than to a component total.
  The JSON carries the differences for both paths, classified as `runtime value or macro` or
  `different line`.
- Counts labels the game builds itself (`8:00 a.m.`, `Lv. UNKNOWN`) as **Skipped**, not as misses:
  no dictionary can key them, so counting them would understate the number.
- Builds the Addon match template from the dump text, both shapes the game fills a value into: the
  literal word `UNKNOWN`, and a run of two spaces such as the armoire prompt's item name. The gap
  shape is also probed with a value in it, so a prompt like `Placing Copper Ore in the armoire…`
  is measured. Rows whose English is only
  placeholders are still counted apart, because the client builds those labels itself.
- Splits script misses by why the line was not answered: `ambiguous: no speaker`, `one speaker`,
  `several speakers`, `cutscene`, or `not indexed`. The first needs an id the game does not have;
  the last three are what the speaker and cutscene narrowing recover in game.
- Builds the runtime-built cases from real rows: a line that writes the `Player Player`
  placeholder gets a fixed test name, a line with a double-space gap gets a fixed value, and the
  result is looked up exactly as the game does. The labels the client formats itself (clock, date,
  level) are listed as expected to stay English instead of being counted as misses.
- Reads the speaker alias out of the dump line (`(-Retainer-)`, `(-???-)`) and uses it as the
  speaker, because the game draws that name in the name node and not in the text. A key suffix with
  a digit (`HELP5`, `TYPE5`) is not a speaker and is not used to narrow a line.
- Writes a small baseline with `-Baseline`, which `-Gate` compares. The gate checks text, id,
  exact, and exact-by-id; a wrong-line regression fails even when the resolved count is flat. A
  data update or a source-map change changes the totals, so refresh the baseline in the same pull
  request.
- Feeds dynamic values with game data: `IntegerParameter` gets several vectors, `Player` gets a
  real name, a conditional is measured once per branch, and an empty or letterless label is skipped
  because it carries no text to translate. The report breaks the numbers down by those categories,
  so a miss class shows up as a batch rather than a line.

Two limits are deliberate. Runtime-built text ("You obtained 3 × …") has no source row to
enumerate; `Runner.RuntimeCases` is the empty hook for it. And the run pairs the installed ixion
source with the English dump, so it measures the matcher, not the live client's version skew: the
report prints the source game version, and a dump newer than the source will show up as misses.

### C# code coverage

Code coverage is separate from the translation coverage suite. It measures the plugin assemblies,
not how much game text has a translation.

Current measured scope:

- `Sinophone` + `Sinophone.Native`: **81.3% line / 72.7% branch**.
- `Sinophone` alone: **80.6% line / 73.5% branch**.
- `Sinophone.Native` alone: **86.3% line / 69.6% branch**.
- The new display model: **99.0% line / 95.4% branch**.

Run it with the .NET coverage collector:

```sh
dotnet test Sinophone.sln -c Release --no-build --collect:"Code Coverage"
dotnet-coverage collect -f cobertura -o coverage.xml   "dotnet test Sinophone.sln -c Release --no-build"
```

Classes marked `[ExcludeFromCodeCoverage]` are outside the gate. They are the ImGui windows, the
Dalamud plugin entrypoint, the game file hook, the raw source reader/downloader, and the live
addon writers. Those paths need a game client and are covered by the in-game checklist.

The coverage gate is 70% line coverage for the measured core. Do not lower it to make a change pass.
Prefer extracting a pure decision method and testing it.

### Dev session log

A dev build writes every Sinophone log line to a separate file:

```text
<plugin config>/logs/sinophone-YYYYMMDD-HHMMSS.log
```

No other plugin writes this file. The startup log prints the exact path. The file includes Debug,
Info, Warning, and Error lines from every log group, even groups turned off in the Logs tab, so a
manual test can be replayed from one file.

For a manual test:

1. Start the game with the dev plugin loaded.
2. Reproduce the case.
3. Read the newest file under the plugin `logs` folder.
4. Attach the relevant section or the whole file to the issue or pull request.

First-run choices, font checks, data/raw-source updates, page preparation, surface-mode changes,
restart-pending decisions, lookup misses, and handler fallbacks all appear in this file. Release
builds do not write it and use the normal Dalamud log.

### Coverage of the release

[docs/release-1.0-checklist.md](release-1.0-checklist.md) holds the gates 1.0.0 has to pass, and
each item names how to verify it. The coverage run and the in-game checklist are the two objective
measures the release is judged against.

### The Testing section

The settings window has a **Testing** section, shown only when the build defines
`SINOPHONE_TESTING` and Dalamud loaded the plugin as a dev plugin. It replaces the two debug probes
with one section of sub-tabs: **Runs**, **Talk**, **Chat bubbles**, **Native text**, **Talk probe**,
**Identity probe**, **Native page**, and **Results**.

The **Identity probe** logs a selection prompt or a battle talk line with the raw
`TextId`/`SheetType` offsets, the addon's `AtkValues`, the Addon rows whose English template
matches, and the active content director's text rows. The raw director read is behind its own
checkbox because the field is not exposed by the installed ClientStructs. See #250 and #251.

The **Talk probe** logs the event ids, scene data, Lua text keys, and the last event yields while a
Talk addon is open. For each yield it marks whether `LuaTexts[yieldId]` is the line on screen. That
is the Phase 0 check for #249: it proves the yield id names the displayed script line before the
lookup uses it.

The **Native page** probe builds one sheet's pages from the live target EXH/EXD and the installed
ixion raw source under `native/` in the plugin config folder. It writes them under `native/probe`,
can log the game's `.exd` reads, and can serve the built pages while the toggle is on. It is a
development path; see [native-ui-alpha.md](native-ui-alpha.md).

The **Components** section owns the game-pages bar (master switch, Prepare/Clear buttons, status)
and the per-surface mode and **Show English** table. The **Testing** section owns the
`Replace every sheet` override. The **Data** section holds the raw EXD source downloads and
technical paths. The page service prepares on a worker task, keeps any already-serving hook live
until the new cache swaps in, and sets `NativeUiRuntime.Serving` only after a complete cache is
ready. The in-game checklist is on issue #288.

A run sends a list of English lines through one surface and records what the game drew. A run is
frame-driven, so the game keeps drawing between cases. Each case waits for the text to stop
changing, then checks it:

| Check | What it proves |
| --- | --- |
| Translated | A translation reached the surface, not the English line |
| No macro | No `<Sheet(`, `<StringParameter(`, or other tag is drawn as text |
| Fits | The text is no larger than the room the game gave it |
| No leading closing mark | No rendered line starts with `。` or another closing mark |
| Glyphs | Every character has a glyph in the surface's own game font; a bubble reads its text node's font type |
| No revert | The game did not put the English back after the translation appeared |
| PostDraw restored | Original English text returned between frames after `PostDraw` on armed selection and compatible-native probes |

The section also has a **Game font** check (this is the Testing section's check, not the settings
**Game font** section). **Check the Chinese font** asks the game's font manager for
each character in a fixed sample and names the ones it cannot draw; **Check every font** does the
same for all six game fonts. Use it before a run when the question is whether the font is loaded,
not whether the translation is right.

A run writes `harness-YYYYMMDD-HHMMSS.json` next to the plugin config, under `harness/`. The
Results sub-tab draws the last run as a table; hover a detail cell to see every check.

**What is compiled where.** The harness core is always compiled, so `Test.ps1` covers it: the
case model, the settle rule, the checks, the run schedule, the session, the report, the revert
tracker, and the tab's own state. `GlyphProbe` is also always compiled, but only the tab and the harnesses call it.
The engine half — the drivers (`Talk`, `ChatBubble`, `BattleTalk`, `Selection`, `CompatibleNative`),
the bubble and Talk surfaces, and the screenshot capture — is behind
`SINOPHONE_TESTING`. A Debug build defines it
and a release build does not, so a released DLL holds none of that code. A release build can opt
in with `dotnet build -c Release -p:IncludeTesting=true`. CI runs that build after the tests, so
the engine half is at least compiled on every pull request even though a run needs the game.

Add a surface by writing one `IHarnessDriver` and a sub-tab; the checks, the settle rule, and the
report come with it. `docs/proposals/testing-tab-surfaces.md` lists the surfaces and their drive
paths.

`HarnessBuild.IsTesting` says which half this assembly has. `HarnessBuildTests` checks it against
the types the build should contain, so a change that moves a game type into the core, or drops the
switch, fails a test instead of shipping developer code in a release.

**Implemented harness surfaces.**
- **Talk**: injected or armed single-line run against the native Talk node.
- **Chat bubbles**: yell bubbles above a picked character via the `NpcYellBalloon.OpenBalloon` string overload.
- **Battle talk**: calls typed `UIModule.ShowBattleTalk`, `ShowBattleTalkImage`, or `ShowBattleTalkSound` and includes a two-line queued sequence for the release checklist.
- **Selection**: armed run over the six selection dialogs that compares `PreDraw` text against between-frame text to check fit, glyphs, macro leaks, and `PostDraw` English restoration.
- **Compatible native**: armed probe for any `DrawNodeSwapper`-backed addon that checks visible translated node ratio, macro leaks, glyphs, and optional `PostDraw` restoration.

**What a run cannot do.** An injected line has no live event handler behind it, so the id-first
lookup is not exercised. Only an armed Talk run, where the harness measures the line on screen,
covers it; start that run while the line is visible, and it measures one line per run. It gets the
English for the shown Chinese from the line the plugin logged when it laid it out, so a line the
plugin did not translate is skipped rather than passed. A Talk run reads the addon's own text node,
so it needs native text mode: with the overlay, the node keeps the English line and every case
fails. A bubble run needs chat bubble translation on. A run also needs the game, so it is not part
of CI.

### Failure cases

A dev build records each lookup that missed or used a loose path, so a report of a missing line
does not need the log copied by hand. The recorder is created only when the plugin is loaded as a
dev plugin, and a release build never creates one.

Each case is one JSON file under `pluginConfigs/Sinophone/failures/session-<time>/cases/`, named by
its id. It holds the input, the build and data versions, the outcome (`miss`, `fallback`,
`partial`, or `error`), and the steps the lookup took: every id layer, the exact text hit, the
script and sheet comparisons, and the handler's own decision. A line shown many times keeps one
file with a repeat count.

- `index.jsonl` is one line per case, for a quick grep.
- `summary.json` counts the cases by surface, outcome, and reason.
- `latest.json` points at the newest session.

`scripts/Get-Failures.ps1` reads them. `-Stats` prints the counts. `-Surface`, `-Reason`,
`-Outcome`, and `-Text` narrow the list, and `-Trace` prints the steps of each case.

The folder defaults to the plugin config folder. Set `SINOPHONE_FAILURE_DIR` in the game's
environment to write somewhere else, such as a gitignored folder inside the checkout.
`SINOPHONE_FAILURE_LEVEL` sets what is kept: `miss`, `fallback` (the default), or `all`. The
**Testing** tab has a checkbox that logs each written file's path, so the folder is easy to find.

Writing is guarded: a broken folder turns recording off with one warning and leaves the
translation alone. The trace is built from values a handler already has; nothing new is read from
game memory.

### Font pack check

A built CJK font pack is checked by hand, on the machine that builds it:

```sh
pwsh -File scripts/Test-FontPack.ps1 -Path <pack>.ttmp2
```

The script runs `tools/Sinophone.FontPackCheck`, which uses the plugin's own extractor and
`FontPackCoverage`. It skips the five digit-only tables (`jupiter_45`, `jupiter_90`,
`meidinger_16/20/40`) unless they are empty, flags any text table below 100 KB, and prints the
families left Latin-only. This check is local only; no workflow builds or checks a pack. See
[tools/fontpack/README.md](../tools/fontpack/README.md).

### In-game testing

Some behavior can only be checked in the game: overlay position, font rendering, and how the
overlay behaves during cutscenes. Unit tests cannot cover these. The Testing section automates part
of this; the checklist below still covers the parts a run cannot drive.

Build and link the plugin into Dalamud's dev plugin folder with
`scripts/Deploy-DevPlugin.ps1`. Add that folder under **Experimental** → **Dev Plugin Locations**
once; the script creates the plugin folder inside it and links it to the build output.

On a machine with the game installed, run that script after every code change, not only before
in-game testing. The game loads the plugin from the linked build output, so a change that is built
but not relinked leaves the game running old code. A plain `dotnet build` is not enough.

When a change needs in-game testing, put a checklist in the pull request body:

```markdown
### In-game test

**Setup**
- Plugin loaded, `/sinophone` opens the settings window.
- Variant: Traditional. Fallback: on.

**Steps**
1. Talk to an NPC with dialogue.
2. Wait for the text to appear.

**Expected**
- Overlay appears above the Talk window, centered.
- Chinese line only. If the line has no translation and HideWhenNoTranslation is off, the
  English line shows instead. The overlay never shows both languages at once.
- Speaker name in yellow above the Chinese line.

**If it fails**
- No overlay: check the Status section for "No translation data loaded".
- Chinese shows as boxes: font not found, check the Status section.
- Wrong position: check "Distance from screen bottom".
```

Fill in the real steps and expected result. Do not write "test in game" and stop.

Native text mode has a longer list that covers wrapping, stale text, and the font. Run
[native-mode-checklist.md](native-mode-checklist.md) for every change to that path.
