# AGENTS.md

Guidance for coding agents working on Sinophone. Read this before changing code.

## Project

Sinophone is a Dalamud plugin for Final Fantasy XIV. It shows the official Simplified (CN) or
Traditional (TC) Chinese translation of dialogue in an overlay above the game's Talk window.

The plugin does not call a translation service. It ships a lookup table built from official
Chinese game data, then matches English text read from the game against it.

Three ideas explain the whole plugin:

1. **Data comes from `ixion`.** `NativeRawDataStore` downloads the official CN/TC `0a0000` SqPack
   archives published by `thewakingsands/ixion` (using `manifest.json` on the `data` release first
   and the GitHub API as a fallback). No offline CSV/JSON artifacts are built or embedded.
2. **English text is the key.** At load, `RawExdTranslationLoader` reads the ixion SqPack sheets
   and pairs script sheets with the live client's `GameData` script files, then `TranslationStore`
   maps the live English text to Chinese. The finished index is cached as `Sinophone.index.bin`, so
   a later start reads that file instead of indexing again.
3. **The game cannot draw Chinese.** Its fonts have no CJK glyphs, so the plugin draws the
   translation in its own ImGui window and loads a separate CJK font. A font mod (or, in a dev
   build, a pack the plugin adds itself) replaces the game's font files and makes the game itself
   draw Chinese; native text and page modes use that to write into the game's own dialogue box and
   sheet pages. Full native pages are off until a preset or a surface turns them on.

The project is in early development. Expect the config format, artifact format, and sheet list
to change.

A dev build (`PluginInterface.IsDev`) turns every component on once, so testing does not start
from a mostly-off install. Release builds keep the off defaults.

## Architecture

The plugin is a single-source `ixion` data pipeline plus a runtime lookup plus addon handlers.
`NativeRawDataStore` keeps local CN/TC SqPack archives current; `RawExdTranslationLoader` and
`SeStringTextConverter` extract `TranslationArtifact` rows; `TranslationStore` indexes them; handlers
and `NativeSurfaceLookup` feed the overlay or native text/page modes.

`TranslationStore` is a facade over four indexes: `DialogueTextIndex` for exact dialogue
text, `ScriptIndex` for script keys and shared-key candidates, `AddonIndex` for prompts and
templates, and `NameIndex` for names. Each index writes its own part of the index cache. Put
a new lookup collection in the index that owns that kind of text, not in the facade.

Read [docs/architecture.md](docs/architecture.md) for the file map, data flow, id-first
dialogue lookup, overlay behavior, native text mode, and runtime data updates.

The native UI pipeline is part of `main`. Its library is `src/Sinophone.Native`; its product
layer is `src/Sinophone/NativeUi`; its design and notes are in
[docs/native-ui-alpha.md](docs/native-ui-alpha.md) and its user-facing coverage reference is in
[docs/component-coverage.md](docs/component-coverage.md). The **Components** section owns the presets bar (`ComponentPresets`),
the game-pages controls, a link to `docs/component-coverage.md`, and 3 categories (`Story & Dialogue`, `Names & World`, `UI & Systems`)
covering 41 components (38 `NativeComponent` page owners + 3 window-scoped `SupersededByPageSurface` components: `Items` -> `OtherItemNames`, `Menus` -> `OtherMenus`, `ChatLog` -> `CombatAndLinkedChatLog`) and 10 expandable groups (`Quests & Journal`,
`Names & Entities`, `Items & Shops`, `Actions`, `Statuses & Buffs`, `Map & Voyages`,
`Menus & Guides`, `Duties & Contents`, `Chat Log`, and `Social & Lifestyle`) across 16 top-level rows with
category- and group-level bulk mode combos. `SurfaceCoverageCatalog` holds per-component coverage metadata checked by contract tests and doc-sync tests (`ComponentDocsSyncTests`). Shared EXD sheets that mix names and descriptions (such
as `Item`, `Status`, and same-sheet action and duty tables) split writable string columns by owner
through `SheetSlotGroup` rules in `NativeUiPolicy`, and unlisted future-patch sheets are routed
dynamically via `NativeUiPolicy.ClassifyDynamicSheet` / `ExpandDynamicSheets`. The developer `Replace every sheet` override
(`PageAllSheets`) lives in the Testing section (`Native page` sub-tab), and the **Data** section
owns the raw EXD source downloads and technical paths. Each surface has one
owner: `NativeUiPolicy.ModeFor` resolves Page, InGameText, Overlay, or Off (with `SupersededByPageSurface`
yielding window-scoped components when their Full native sibling serves, and `PageAllSheets`
overriding all component settings), and a handler must check `NativeUiPolicy.Claims` before
stopping. The first-run window is a 5-step wizard (language, font choice, source, preset, summary)
and applies one of four `ComponentPresets`: Plugin-safe (Hybrid: `InGameText` for all
24 supported components + `NativePage` for 12 Tier-3 safe page-only components + `Off` for 5 Tier-1/2
sensitive page-only components including `Voyages`), Story-focused (`StoryOnly`: `NativePage` for 6
story-critical components + `InGameText` for 14 core world/gameplay components + `Off` for 21), Full
Chinese, or Overlay only; Plugin-safe is the default. Game-page edits stage behind **Apply game pages** (shown only when pending changes exist). Clicking it prepares the cache on disk for the next game restart while keeping live startup routes untouched for this session (`InstallEarly` picks up the new cache at boot; never call `ExdModule::ChangeLanguage` mid-world). `ExdCacheReloader` remains for on-demand `RingBuffer` cache flushing in the dev Testing tab and `ExdCacheProbe`. With the General section's fallback variant on, `NativeRawDataStore`
downloads both primary and fallback raw EXD archives, and `NativePageService` fills empty or
non-Han cells from the fallback raw archive, converting fallback text to the selected script with
OpenCC while leaving SeString macros untouched.

Built-in font packs must stay within FFXIV's atlas texture limits (`FontPackFiles.MaxAtlasTextures
= 7` for in-game `font1..7.tex`, and `FontPackFiles.MaxLobbyAtlasTextures = 6` for title/lobby
`font_lobby1..6.tex`) and include the `*_lobby` font mappings so title and lobby text render
properly. Packs without explicit `*_lobby` files automatically alias to lobby when their in-game
set fits within 6 textures.

Before researching a new game surface, read [docs/clientstructs.md](docs/clientstructs.md). It
records the hooks already in use, the addon fields and node ids, the Lua text map, the dead ends,
and the protocol for probing an addon in the Testing section.

The rule to keep in mind when changing the matcher: try ids before text, and let every
id layer fail open. `DefaultTalk` row ids are packed, so use `EventId.Id`, not `EntryId`.

Chinese `Addon` rows write runtime values as `<Format(IntegerParameter(n),...)/>` and
`<Time(...)/>`. Lumina parses both as value macros. Substitute the whole `Format` tag with the
value the English line showed. Replacing only the inner expression lets the macro strip remove
the number. A `Time` tag draws nothing: it fills the date and clock registers the row reads with
`TopLevelParameter(n)`. Fill those from the date and clock the English line shows, and drop the
`Time` tag.

Several `Addon` templates can match one English line. A row that draws a word with a conditional
macro matches almost any text in that place, so templates are ordered by literal text and the
most specific one is tried first. The English client draws a name from another sheet with
`EnNoun`; treat it as a wildcard like `Sheet`.

The English line is the only source for a date. A SetTime prompt is built from the rendered
English text, so a missing value stays English. The English client writes the date month first,
and a number above 12 marks the day-first form.

## Commands

The plugin targets `net10.0-windows7.0` and `win-x64`. It needs a local Dalamud install to
resolve the `Dalamud.NET.SDK/15.0.0` SDK. Set `DALAMUD_HOME` to that folder, or let the SDK
find XIVLauncher's copy.

Use the scripts. They check their inputs and give a clear error instead of failing halfway.

```sh
# Build everything
pwsh -File scripts/Build.ps1

# Build and link the plugin into a Dalamud dev plugin folder for in-game testing
pwsh -File scripts/Deploy-DevPlugin.ps1 -DevPluginPath <dev-plugin-folder>

# Run all tests
pwsh -File scripts/Test.ps1

# Run a subset
pwsh -File scripts/Test.ps1 -Filter "FullyQualifiedName~MacroNormalizer"

# Offline static audit of component policy, protection, and coverage catalog (zero data needed)
pwsh -File scripts/Test-Coverage.ps1 -AuditStatic

# Measure how much of each component's text translates (evaluation, not a gate)
pwsh -File scripts/Test-Coverage.ps1

# Download Dalamud libraries if you do not have a game install
pwsh -File scripts/Get-DalamudLib.ps1

# Build a CJK font pack locally (needs FontEditor and Source Han Sans)
pwsh -File tools/fontpack/Build-FontPack.ps1 -FontEditor <FontEditor.exe> -Preset tools/fontpack/SinophoneCJK.json -Output <dir>/SinophoneCJK.ttmp2

# Check a built CJK font pack (needs DALAMUD_HOME)
pwsh -File scripts/Test-FontPack.ps1 -Path <dir>/SinophoneCJK.ttmp2

# Regenerate the simplified/traditional conversion tables from OpenCC
pwsh -File scripts/New-ConversionData.ps1
```

The font pack build and check are local only. No workflow builds or tests the pack; upload the
zips to the `font` release by hand. See [tools/fontpack/README.md](tools/fontpack/README.md).

The underlying commands, if you need to run one step by hand:

```sh
dotnet build Sinophone.sln -c Release
dotnet test Sinophone.sln -c Release
```

`Deploy-DevPlugin.ps1` runs the build itself. Do not run `Build.ps1 -Configuration Debug` before
it: that writes the linked DLL twice and the game reloads the dev plugin twice. Deploy once when
the code is finished, not after every edit. `Test.ps1` builds Release, so it does not touch the
linked Debug DLL.

Dalamud reloads a dev plugin by itself: `LocalDevPlugin` watches the DLL named in the dev plugin
location with a 500 ms debounce and calls `ReloadAsync` on a write, so there is nothing to click.
Every write of that DLL costs one unload and load. Build only when a step is finished, verify with
`Test.ps1` (Release output, no reload), and do not deploy at all for a docs-only change.

### Scripts

Any step you run more than once belongs in `scripts/` as a PowerShell 7 script. Do not leave
multi-step work as prose in a PR description.

Rules for scripts:

- Target PowerShell 7 (`pwsh`). It runs on Windows, Linux, and macOS, so one file covers all.
- Start with `Set-StrictMode -Version Latest` and `$ErrorActionPreference = 'Stop'`.
- Accept paths as parameters. Never hardcode a user path, drive letter, or Dalamud location.
- Check inputs before acting and print what the script will do.
- A script must be safe to run twice. Creating a directory or regenerating an artifact is fine.
  Deleting or overwriting user files is not.
- Add `-WhatIf` support for anything that writes or deletes.
- Keep the script under about 100 lines. If it grows past that, it is probably two scripts.

## Git workflow

`main` is the only long-lived branch and must always build.

1. **Branch per feature.** Create the branch from an up-to-date `main` before the first edit.
   Use a prefix: `feat/`, `fix/`, `docs/`, `chore/`, `test/`, `refactor/`.
2. **Commit at milestones.** One commit per working stage, not per file and not one giant commit
   at the end. A stage is something you can describe in one sentence, such as "add the sheet
   descriptor" or "wire the handler to the overlay".
3. **Push when a stage is done.** Do not sit on unpushed work across sessions.
4. **Open one pull request when the feature is complete.** Not per stage. The PR body says what
   changed, why, and how it was tested.
5. **Squash merge, then delete the branch.** The squash commit message follows the same rules as
   a normal commit.

Commit messages use Conventional Commits, matching the existing history:

```
<type>(<scope>): <short summary>

<optional body: what changed and why>
```

Types in use: `feat`, `fix`, `docs`, `test`, `refactor`, `chore`, `perf`. Scope is the area, such
as `data`, `ui`, `handler`, `tooling`.

Never force-push to `main`. Never commit to `main` directly.

### Releases

Push a `vX.Y.Z` tag to release. `.github/workflows/release.yml` builds `latest.zip` with the
Dalamud packager, attaches it to the release, and updates `pluginmaster.json` on `main` with the
assembly version and a new `LastUpdate`.

**List the changes from the last tag before you write the release.** Read the history, do not
remember it: work merged since the last release may have been done in an earlier session.

```sh
git log --oneline "$(git describe --tags --abbrev=0)..main"
```

The bump pull request body must name every change users get, not only the ones from this session.
0.2.5 shipped seven pull requests but the body named two, because the list came from memory.

`pluginmaster.json` is the custom repository manifest users add in Dalamud. It must stay a
JSON array, even when it has one plugin, or Dalamud cannot load the repository. Its download
links point at `releases/latest/download/latest.zip`, so they do not change per release. Keep the
`data` and `font` releases separate and out of "latest": they hold translation data and font
packs, not plugin builds. The `font` release is uploaded by hand from a local pack build.

## Testing

Run `pwsh -File scripts/Test.ps1` before opening a pull request. Add a unit test for
anything that can be tested without the game, and an integration test for wiring that
uses the checked-in fixture. The chat bubble background fit has no game dependency: its rule
is in `BubbleGeometry` and the node writes run against allocated ATK nodes in `BubbleLayoutTests`,
so the display is tested without a live addon.

`scripts/Test-Coverage.ps1` is the evaluation run: it enumerates every English string each
component can show against the real artifacts and reports coverage per component, with the misses
split by reason. Run it when the numbers matter, not on every change, and refresh
`tools/Sinophone.Coverage/coverage-baseline.json` with `-Baseline` when a data update changes the
totals; `-Gate` then catches a drop. Read [docs/testing.md](docs/testing.md) for its sections.

Read [docs/testing.md](docs/testing.md) for test layout, fixture rules, naming, and the
in-game checklist format. Native text changes also need
[docs/native-mode-checklist.md](docs/native-mode-checklist.md).

The **Testing** tab (`Diagnostics/`) drives the live game from a developer build. Its harness core
is always compiled, so test it in `tests/Sinophone.Tests`; its engine half is behind
`SINOPHONE_TESTING`, which a Debug build sets and a release build does not. Put every rule a run
follows in the core, never in the ImGui draw code, or it ships untested. A new surface is one
`IHarnessDriver` plus a sub-tab.

Every handler callback runs inside the game's frame, so a throw there can reach the game. A new
handler routes its callback through `HookGuard.Run`, which logs a warning and leaves the English
text; `HookGuardTests` checks that rule once. Older handlers keep their own `try/catch`, and that
is fine, so do not refactor them just to use the guard.

A dev build also records each lookup that missed or used a loose path, one JSON file per case under
`pluginConfigs/Sinophone/failures/`. Read the cases with `scripts/Get-Failures.ps1` instead of
copying the log. A new handler or store layer takes an optional `FailureTrace?` and records what it
tried; a null trace must stay free in a release build.

## Logging and performance

Use structured logs at the right level, and never log inside `Draw` or `PreDraw`. Keep
per-frame paths allocation-free and do not re-index game sheets per frame.

Keep startup load off the frame. Sheet reads run in slices from `Plugin.OnTick`, indexing runs on a
worker task, and the font atlas builds asynchronously. The store is not swapped in until both are
ready. A second start reads the index cache instead of parsing and indexing, and a data download
runs in the background while the current store keeps serving. The cache key covers every input the
index depends on (variant, fallback, conversion, game data version, artifact content, and
`TranslationStore.IndexFormatVersion`), so a stale cache is rebuilt rather than trusted. Bump
`IndexFormatVersion` when the indexed entries change; the assembly identity is deliberately not in
the key, because it changes on every build and would force a full reindex after every update.

Write through the component's `PluginLog`, not `IPluginLog`. It filters `Debug` and `Info`
by the group the user picks in the settings **Logs** tab. Warnings and errors always show. A
new group needs an entry in `LogCategory`, `Configuration`, and the tab.

Read [docs/logging-and-performance.md](docs/logging-and-performance.md) for the rules.

## Writing

Write plain text. Use short sentences and common words.

- Say "use" not "utilize". Say "start" not "initialize". Say "check" not "ascertain".
- Say "we do not have data for this line" not "the lookup exhibits a miss condition".
- One idea per sentence. If a sentence has three commas, split it.
- Explain what the reader needs to know. Do not pad.

This applies to commit messages, PR bodies, code comments, log messages, and documentation.

Comments explain why, not what. The code already says what it does.

The readme comes in three files. `README.en.md` is the source: change it first, then update the
translations. `README.md` is Traditional Chinese and is what GitHub shows by default;
`README.zh-CN.md` is Simplified Chinese. Keep the links and section order the same in all three.

Two docs own the behaviour description, and both move with the code:

- `docs/architecture.md` holds the file map, the data flow, the id-first lookup, and native mode.
- `docs/translation-workflow.md` holds the load and lookup order, every fallback, and the
  per-surface hook workflow.

Update them in the same pull request as the change. A new fallback goes in the lookup order, a new
handler goes in the per-component section, and a changed rule updates the sentence that states it.

## Boundaries

**Always**

- Run the build and the tests before opening a pull request.
- Add a test when you add a function that can be tested.
- Add a debug log at a new decision point.
- Add every new settings-window string to all four `InterfaceStrings` tables. The members are
  `required`, so a missing translation fails the build.
- Change both sheet lists together.
- Update `docs/architecture.md` and `docs/translation-workflow.md` when the change touches what they
  describe, in the same pull request.
- Update this file when you learn something a future agent needs.

**Never**

- Add a prompt-specific rule. Prefer a general rule that applies to all text, including
  conditionals, item names, and text effects. If a prompt-specific rule is the only solution,
  ask the developer before working on it.
- Commit full translation artifacts or other large generated files.
- Hand-edit a generated file. Change the generator instead.
- Rewrite a whole file to make a small change. See the next section.
- Add a NuGet package without asking.
- Commit to `main` or force-push.
- Log inside a per-frame path.

## Small changes

Make the smallest change that reaches the goal. A large rewrite is a last resort, not a shortcut.

Before you rewrite a file, ask: can I change the one function that is wrong? If yes, do that.
If a rewrite is truly needed, explain in the PR why the small change would not work.

Do not rename things, reformat files, or move code that the task did not ask about. A diff that
touches unrelated lines makes review harder and hides real changes.

Do not add abstractions for a problem you do not have yet. Three similar lines are better than a
premature interface.

## Known limitations

- **Client language.** Lookup is keyed on the text the client displays. The artifact stores
  Chinese by row id, so sheet surfaces work on any language the global client offers (English,
  Japanese, German, French). A script line resolves without a text comparison when the live
  `LuaTexts` row id matches the artifact. Without a row id, the dump's English line is still the
  key, so a non-English client falls back to text and can miss. A cutscene subtitle matches the
  live cutscene sheet row. Chinese is not in the global client; the artifact supplies it.
- **Exact match.** After normalization, a line must match exactly. A script key from the live Lua
  text map is used only when the dump paired it with the same English line; the live map can reuse
  a key for another menu line. A long shared prefix or suffix is accepted, because a race or other
  player word can differ between the dump and the live line. One different character means
  a miss. Dialogue with a runtime id is tried by id first; when the game exposes no id, lookup
  falls back to this text match. Names are the exception: `ENpcResident` stores generic NPC names in lower case
  (`skywatcher`) and the game shows them capitalised (`Skywatcher`), so the name lookup ignores
  case. Dialogue lookup stays case-sensitive. When several script lines share one English line, the
  speaker name picks the right one through the speaker token in the dump key (`..._JULLUS`, and
  `..._GRAHATIA` for a two-part name, so the whole name without punctuation is matched too), and a
  cutscene picks it through the number in a `VOICEMAN` key (`TEXT_VOICEMAN_06005_...` is scene
  6005, read from the number in `PlayCutSceneTask.CutscenePath` such as
  `cut_scene/060/VoiceMan_06005`). The task id is not the scene number, so a cutscene id alone
  never matches a `VOICEMAN` key, and a path with no number leaves the scene at 0. A selection
  dialog has no speaker and can outlive the cutscene task; every option in it comes from one
  scene, so an option whose dump key names exactly one scene gives the scene for an ambiguous
  sibling. If no option names one, the line stays English. A dialog option can also be reused by
  many event scripts; the selection handler passes the active Lua handler's `LuaKey` and the script
  keys the dialog exposes, and the store keeps candidates from the same script family. The tracked
  quest ids from `UIState.QuestTodoList` and a fallback scan of every Lua handler also feed those
  hints, because the active handler filter can miss the quest that opened the menu. A `Talk`
  line can also outlive the cutscene task; the handler remembers the scene of an earlier line that
  names one and uses it for a later shared line. The memory is cleared when the addon opens or
  closes. Two cutscene branches can also reuse one English line with the same speaker; both belong
  to the playing scene and the addon exposes no branch flag, so the store uses the first (default)
  branch instead of leaving the line English. A chocobokeep's greeting is the same English line
  for a stand that just became usable and for every later visit, so `UIState.IsChocoboTaxiStandUnlocked`
  on the `ChocoboTaxiStand` handler's row picks the `_UNLOCK` variant only for a locked stand. The
  four stand scripts (chocobo `00000`, falcon `00100`, amaro `00200`, alpaca `00300`) share generic
  help lines, so the speaker title (`Chocobokeep`, `Falcon Porter`, `Amarokeep`, `alpaca handler`)
  picks the service and a chocobo stand does not show the falcon's wording. The branch-collapsed
  index keeps one display per service for the same reason, so a shared line with a gender branch
  ("milord" against "milady") still resolves by the title. A
  sheet row and script lines can share one English line; the sheet text stays as the text fallback,
  while the script identity steps pick the script line when they can. An
  unnamed or unclear speaker leaves the line English instead of showing another scene's text.
  The English script dumps mark italics with one asterisk and bold with two; the game draws that emphasis with a SeString macro, so
  `NormalizeKey` strips the asterisks and a leading `(-Alias-)` speaker prefix, and
  `TalkHandler.ExtractPlainText` drops the macro. The alias is also the speaker name: battle
  talk can put the player's name in the name field, so the alias replaces it before the name
  lookup. A generic alias such as `All` is shared by several groups, so the alias is stored with
  the English line and that line's own Chinese label wins over the global name lookup.
  from the text node before lookup. The dumps write client macros the datamining tool cannot
  name as `<Unknown60>0262</Unknown60>`. The payload is binary data, not text, so
  `CleanForDisplay` drops the whole pair instead of leaving `0262` in the line.
  The dumps write a sound a character makes as a lowercase description in angle brackets, such as
  `<squeal>` or `<moist noises>`, and the game draws it as it stands. `NormalizeKey` keeps those,
  because stripping them left a line that holds only sounds with an empty key, so a balloon that
  says `<squeal> <squeal>` never matched. Spaces and hyphens are part of a description, and a
  capital is allowed once the tag holds a space, because a description can name a creature
  (`<Laladile smile>`); a single capitalised word or a slash still means a macro. A key that holds
  only sound markers and
  punctuation is answered even when several script lines share it, because every candidate says
  the same thing.
- **Conditionals.** A sheet row with an `If` macro gets one key per branch, so the line the game
  shows matches. Script-dump keys come from the English dump, which resolves conditionals to one
  branch. A live script key also carries the template of the game's own Lua value, so the dump's
  wording matches when the game marks the difference as a conditional span. That covers a branch
  word no list knows. The template has to keep some fixed text to count: a value that sits entirely
  inside one conditional is a single wildcard, which matches every other line and would show the
  wrong NPC's text, so it is not used. `TranslationStore` also keeps a second script index with the branch words
  collapsed: pronouns (`GenderedPronouns`), player nouns (`GenderedNouns`: lad/lass, sir/madam,
  prince/princess, man/woman), and the time of day (`TimeOfDayWords`: morning/day/evening/night). A line written
  for the other gender or another time of day still matches without the key. Exact keys win, and
  the collapsed key is only
  tried after a miss. When two lines collapse to the same key with different Chinese, the key is
  dropped instead of guessing.
  For display, `PlayerParameter(4)` (gender) is resolved from `IPlayerState`; every other condition
  shows the first branch.
- **Player name.** The dumps write `Player Player` where a line names the player, and the game
  writes the real name. A sheet row's `PcName` macro is indexed as the single `Player` placeholder,
  because Lumina's `ExtractText` drops macros and the key would otherwise lose the name. The lookup
  puts the name back before the dictionary hit, and the display
  fills `<Highlight>ObjectParameter(1)</Highlight>` from `IPlayerState.CharacterName`. The other
  parameter indices (55 is a chocobo, 56 one other object) are dropped, so the sentence can read
  with a gap. Text holding an `ObjectParameter` is resolved on each lookup, not at load, because
  the name changes with the logged-in character.
- **Coverage.** Dialogue comes from the indexed sheets and the script dumps, including quest
  dialogue. Quest journal and objective text is skipped because no overlay shows it. Text built at
  runtime is not covered, and text that exists in no dump stays untranslated. Check the datamining
  CSVs before assuming a lookup bug.
- **Conversion is not exact.** The optional simplified/traditional layer uses OpenCC tables with
  one candidate per key, mapped through OpenCC's Taiwan variant table because the TC game data
  uses those forms: 為, 裡, 才, not 爲, 裏, 纔. The converter skips text that is mostly already in
  the target script, so a traditional line is not converted again. That test counts characters, so
  a traditional name that uses a character the simplified side also rewrites, such as 艾默里, can
  still be converted. OpenCC's phrase choices also differ from the localisation: 别只 converts to
  別隻, where the TC data writes 別只. Converting back can pick a different variant, for example
  髮 becomes 发 and then 發. It is a reading aid, not a replacement for the official text of that
  variant.
- **Event items.** The item name surface reads `Item` first. Ids at or above 2,000,000 are
  `EventItem` rows, so the handler reads that sheet for both the Chinese and the English name.
  Event and key item names are translated.
- **Windows only.** The plugin targets `win-x64` and looks for fonts in the Windows font folder.
- **Native text mode needs a Chinese game font.** The game draws Chinese once its font files are
  replaced. The font comes from the plugin's built-in Sinophone CJK font pack (recommended) or an
  optional custom `.ttmp2` pack / font mod (Penumbra or TexTools). The plugin's own
  replacement (`FontReplacementService`) is a normal setting. The settings are in the
  **Game font** section, because the game font is shared by every surface. The settings window
  uses sidebar sections: **General**, **Components**, **Game font**, **Appearance**, **Data**,
  **Logs**, and **Status**. Full native pages are off until a preset or a surface turns them on;
  the Plugin-safe preset uses compatible native text where a surface supports it. With the game's original
  font selected it installs no hooks, so it costs nothing until the user adds a pack. The user adds
  a `.ttmp2` once, like a mod; the plugin copies its 25 required font files (plus any lobby files the
  pack has) into `<plugin config>/fontPacks/<id>` and keeps that copy, so the downloaded pack can be
  deleted. The settings list the added packs and select one, or the game's original font, and
  redirect the game's resource reads to the selected pack. A replaced `.tex` also needs the game's
  own local texture loader (`CheckFileState` + `LoadTexFileLocal`), because
  since Dawntrail a texture from disk fails the game's resource state check; a missing signature
  refuses the pack. The manifest loads the plugin at Dalamud's earliest stage
  (`LoadRequiredState: 2`, `LoadSync: true`) so the hooks exist before the client reads its fonts.
  Selecting a pack (or **Use the game's original font**) records `ActiveFontPack` and shows **Apply
  & reload font** in **Game font** (and in the setup wizard) only when the selection differs from
  the active font (`FontReloadPolicy.HasPendingChange`). Clicking apply installs the five
  file/texture hooks persistently if needed, registers the pack in the append-only session
  `FontRedirectRegistry`, swaps active routes atomically, and dispatches `AtkModule` vtable slot
  `43` on `IFramework.RunOnFrameworkThread` once `AtkModule.IsUIReady()` holds and Penumbra is
  absent. Deleting a served pack defers disk cleanup until plugin unload, and a dev reload in the
  world skips auto-reloading the live atlas until the user clicks **Apply & reload font**. The old single-path
  setting is migrated into a pack folder once. It ships no font data in the DLL. The optional
  Sinophone CJK pack is built from Source Han Sans (SIL Open Font License) by `tools/fontpack`
  locally, not in CI, and published to the `font` release as `SinophoneCJK.zip`.
  **Game font → Download Sinophone CJK font** downloads the
  unified pack (covering both Simplified and Traditional Chinese) and imports it; the license travels in the zip and in the pack folder. When built locally with FontEditor, the preset combines the local game install's official fonts (for Latin letters, numbers, UI metrics, and FFXIV PUA icons `U+E000–U+E0FF`) with Source Han Sans for CJK glyphs. The repository and plugin DLL ship no font files. A pack missing any of the 25
  files is refused, because a left-out `.fdt` would point into a re-laid-out atlas. A
  pack for the Chinese client replaces `chnaxis_*` and `font_chn_*` and is refused with a hint to
  use a global-client pack or the built-in Sinophone CJK font;
  the global client loads none of those files. When Penumbra already resolves a font path, the
  plugin leaves the font to Penumbra; the early load can run that IPC check before Penumbra
  registers, so it can miss. Without a font, native mode shows the missing-glyph
  character. `GlyphProbe` is release-safe and the Testing section can name the missing characters.
  The first-run setup shows a live native font preview and lets the user choose a font path and a
  preset; it does not run an automatic probe or override the choice. A chat bubble run uses the
  `_MiniTalk` text node's own font type. See [README](README.en.md#font-setup). The redirection follows the MIT VFXEditor code at commit
  `8be61a5`; see `THIRD-PARTY-NOTICES.md`. The Chinese goes into the addon's `AtkValue` strings before
  the game lays the box out, so the game sizes the box for the translation, and the caller's own
  values are put back right after the refresh returns, so other readers of those values see English.
  The chat log can still get a line the game builds from the addon's copy, so `ChatLogRestorer`
  watches `IChatGui.ChatMessage` and puts the English line **and the speaker name** back for the last
  sixty-four laid-out lines. The window is that large because the game can write a whole conversation
  to the Story tab at once; a repeated line takes one slot. A story message that matches nothing is
  logged with its kind and first line, so a missed line can be traced.
  Do not remove either step: together they keep the display Chinese and every log line English.
  Compatible native mode always restores the original English text for other plugins and the chat
  log (including `BattleTalkHandler`, `ItemNameHandler`, and `SelectionDialogHandler`); the UI no
  longer exposes a share-translation toggle, and `TalkHandler.SharesTranslation` always returns
  false. The line is wrapped to
  the box width with `CjkLineWrapper` first, because the CJK glyphs are wider than the Chinese
  client's and the game would otherwise start a rendered line with a full stop or another closing
  mark. A node written after
  layout is the fallback and is shrunk to the room the game gave it; a translation that cannot fit
  stays English instead of drawing outside the box.
  `TalkSubtitle` uses the same value swap, with two differences: it has no speaker name, and no
  text node is written or reapplied, because the band draws the line from the values the game
  already measured. The overlay stays hidden only when the hook laid that same English line out;
  with no hook, no data, or a line it left English, the overlay is the surface. The line is not
  wrapped for a subtitle: the band's own width and scale decide the fit, and the native text log
  prints both once per line so an in-game run can see what a long line does.
- **Display language.** The Talk overlay shows Chinese only. When a line has no translation and
  `HideWhenNoTranslation` is off, it shows the English line instead. It never shows both languages
  at once. The Nameplates surface has Show English and the Items surface has Show English; both put
  the English name with the Chinese name, in brackets on one line. Selection dialogs have their own
  Selection mode, independent of Talk.
  The native Talk name field shows the Chinese name with the English name in brackets, the same
  string the overlay uses. A masked name such as `???` stays masked.
- **Selection dialog layout.** A selection dialog is laid out for the line count of the English
  text. When the Chinese prompt has more lines, `SelectionDialogHandler` joins them into one line
  and writes it only when the joined line measures no wider or taller than the node the game sized
  for the English text. Otherwise the extra line can reach over whatever sits below the prompt,
  such as the item icon in an exchange dialog.
- **Native item names.** The Items surface mode `InGameText` writes the Chinese name into the game's own item
  tooltip (`ItemDetail`, field `ItemNameText`) instead of drawing the overlay. It needs a CJK game
  font.
  The name is written on `HoveredItemChanged` and again on the tooltip addon's `PostSetup` and
  `PostRefresh`, because the hover can change before the addon has its new text. A tooltip that
  has no name node falls back to the overlay, so native mode never shows nothing. The tooltip
  writes its own name again while it is open, so the handler also reapplies on every `PreDraw`,
  the same guarded per-frame write the Talk window uses. The tooltip sizes the name node to the
  English name, so the handler clears `WordWrap` and grows the width to the text; do not drop that
  step or a Chinese name wraps into lines of a few characters. The height goes back to the size
  the game gave the English name and stays there, also for a two-line name: the tooltip draws the
  line at the bottom of the node, so an extra line stacks upward, and growing the height pushes
  the English line down over the item description. When both languages are wider than the tooltip
  window, the English name moves to a second line. A write also saves the node's width and height,
  and the restore puts them back, so the English name returns to the exact place it was drawn
  before. The saved English name goes back when the setting is turned off; `PostHide` and
  `PreFinalize` drop it instead, because the node may already belong to another addon.
- **Chat bubbles.** The Chat bubbles surface mode `InGameText` puts Chinese into the game's own bubbles above NPCs. It needs
  a CJK game font and is off by default while the bubble layout is checked in game. A yell bubble
  (`NpcYell` with the balloon flag) is translated before the game measures it, by hooking
  `NpcYellBalloon.OpenBalloon`, so the game sizes the bubble; `RecentBubbleTexts` lets the
  per-frame sync recognise that Chinese and leave the size alone. A default balloon
  (`ENpcBase.Balloon`) has no such call, so its text node is changed in place. The addon fills that
  text after the bubble is set up, so the handler checks the nodes on each draw with a hash compare
  and only looks up a text it has not seen; a line with no translation is remembered so it is not
  retried every frame. Sizing is `BubbleLayout.FitTo`, which never touches the text node: the
  node's width and flags are what the game wraps at, and changing them makes the game rewrite the
  line with hard breaks so later lookups see fragments. The background keeps the margin the game
  drew around the English line, but only when that margin is a real inset: larger than zero and no
  wider than the nine-grid's fixed corners. A background that does not hold such a margin is
  holding another line or has not been laid out, so the corners are the padding. The target is
  `chinese + padding`; the corners are a fallback, not a floor on every line, so a line that
  already fits does not grow. A new line keeps the layout the game gave it; do not restore the
  previous line's sizes before capturing, or the capture is the old line's background. Width grows
  to both sides so the tail stays centred and shrinks from the right so the left-aligned text keeps
  its left edge. Height keeps the bottom edge the text and the tail hang from. The nine-grid and
  the bubble's own res node follow the same size, so they never disagree. The sizes and the
  position come back when the setting is turned off and on unload. Do not restore on `PostHide`: the addon hides and shows between lines, and each
  restore plus the rewrite that follows rebuilds the node's font cache, which hitches every time a
  bubble appears or vanishes. Bubbles have no speaker name, so nothing here uses the name lookup. A yell with only the battle talk flag is left alone,
  so the bubble and battle talk surfaces never both write one line.
- **Battle talk.** The Battle talk surface mode `InGameText` puts Chinese into the game's own battle talk box: boss shouts
  from `NpcYell` with the battle talk flag, dungeon narration from `InstanceContentTextData`, and duty
  NPC lines from `ContentTalk`. It needs a CJK game font and is off by default. The three `UIModule` show
  functions are hooked through the virtual table (indices 198, 199, 201) and the name and text pointers
  are swapped before the game sizes the box, so nothing is written into a node and nothing is restored;
  a line with no translation is passed through untouched. Keep the last few UTF-8 buffers alive: the
  game copies the strings, but a late copy must not read freed memory. A yell with both the balloon and
  the battle talk flag is written by both handlers, once per surface, so keep the two flag checks apart.
  Turning the switch off mid-line leaves that line Chinese until its box hides.
- **Native nameplates.** The Nameplates surface mode `InGameText` puts Chinese names into the game's own nameplates above
  every visible NPC or object, such as a summoning bell, company chest, or door, not only the
  target. It needs a CJK game font and nameplates visible in the game settings. The names change
  through Dalamud's nameplate API
  (`INamePlateGui.OnNamePlateUpdate`), which runs before the game lays the plate out, so the game
  measures and bakes the Chinese text itself. Do not write the text node after the addon update,
  and do not change `NamePlateObject.TextW` or `TextH`: both cut the sides off a wider name and
  damaged the shared bake atlas. A plate shows one line, so the English name follows the Chinese
  name in brackets. A plate slot carries no object id, so the translation follows the name text;
  two visible objects with the same name both get the Chinese name. `RequestRedraw` applies and
  removes the names at once. Player characters are skipped.
- **Data lag.** The CN and TC dumps trail the live game, so new lines may have no translation. A
  few rows were never localised and still hold Japanese, such as `BNpcName` 10416-10418
  (`ステラ・ドラゴン`); rows 10426 and up hold the Chinese name for the same English. The store
  prefers a row without kana when two rows share one English name. A release build carries no data
  files, so the first load downloads about 60 MB from the `data` release. Later loads fetch the manifest, download only when the version changed, and reindex in
  the background; the old translation stays in use until the new index is ready. The data workflow
  checks the three dumps once a day at 00:00 UTC+8 and rebuilds only when one of them changed.

## References

- [Dalamud plugin docs](https://dalamud.dev/)
- [Dalamud API reference](https://dalamud.dev/api/)
- [Dalamud source](https://github.com/goatcorp/Dalamud)
- [ffxiv-datamining-cn](https://github.com/thewakingsands/ffxiv-datamining-cn)
- [ffxiv-datamining-tc](https://github.com/thewakingsands/ffxiv-datamining-tc)
- [xivapi/ffxiv-datamining](https://github.com/xivapi/ffxiv-datamining) — English CSVs and script
  dumps under `csv/en`
- [ixion](https://github.com/thewakingsands/ixion) — automatic CN/TC/global raw SqPack releases.
  The native page source uses its `sdo`/`userjoy` `0a0000` Excel archive for exact page bytes.
- [AGENTS.md format](https://agents.md/)
- [docs/architecture.md](docs/architecture.md) — file map, data flow, id matching, native mode.
- [docs/clientstructs.md](docs/clientstructs.md) — hooks, addon fields, Lua text keys, ATK rules,
  font redirection, dev probes, and the methods that already failed.
- [docs/translation-workflow.md](docs/translation-workflow.md) — data loading, lookup order, fallbacks, and per-surface hook workflows with diagrams.
- [docs/release-1.0-checklist.md](docs/release-1.0-checklist.md) — the gates 1.0.0 has to pass.
- [docs/testing.md](docs/testing.md) — unit, integration, fixture, and in-game testing.
- [docs/logging-and-performance.md](docs/logging-and-performance.md) — log levels and per-frame rules.
- [docs/text-coverage.md](docs/text-coverage.md) — which game sheets carry text, which are indexed,
  and the order to add the rest.
- [docs/sheet-compatibility.md](docs/sheet-compatibility.md) — which plugins read which sheets, and
  which sheets are safe for native page replacement.
- [docs/exd-metadata-research.md](docs/exd-metadata-research.md) — why translation metadata stays in
  the sidecar pack, not in EXD cells.
- [docs/font-detection-research.md](docs/font-detection-research.md) — release-safe CJK glyph
  checks and the native sample.

When you find a source that explains something this file does not, add it here with one line
saying what it covers.
