# Coverage investigation

What the coverage run measures today, what still stays English, why the same dialogue bugs keep
coming back, and the identity-first plan that replaces text matching with the game's own line ids.

This file is a snapshot of the investigation run on 2026-11-30 against `origin/main` at `0170de6`,
the then-published TC artifact (`Sinophone.tc.json.gz`, game version `TC 8adc04cbe4eb`, 297,642
text entries), and the English datamining dump. The artifact pipeline was replaced by the ixion raw
EXD source in 0.6.0. Re-run the numbers after a data update; see
[How to reproduce](#how-to-reproduce).

Historical status: the identity issues from this investigation were closed as the native page path
replaced the text match for story. The current display design is in
[architecture.md](architecture.md) and [native-ui-alpha.md](native-ui-alpha.md). The diagnosis
below is kept as evidence for the text fallback and compatibility profile.

## 1. What "100%" means

Some lines cannot be translated from the official data:

- 195 `DefaultTalk` and `GuildleveAssignmentTalk` slots in the TC artifact have English text but no
  Chinese. The CN artifact has 198. They differ by four slots that are empty only in CN and one that
  is empty only in TC; three CN rows are not in the TC artifact at all. The localisation either
  merged the English lines into the first slot or left `0`.
- 3,041 labels are built by the client itself: clocks, dates, levels, and `UNKNOWN`. The Chinese
  client builds those in its own UI. A dictionary cannot key them.
- Text the game assembles at runtime (`You obtained 3 × …`) has no source row.

The target for 1.0 is **100% of the lines the data can translate**. Data gaps are counted and
listed in their own section, not mixed into the matcher score. The coverage gate should divide by
translatable cases, not by every enumerated case:

```
coverage = resolved / (total - noChinese - skipped)
```

Battle talk, chat bubbles, item names, and nameplates already meet that target. Talk and selection
do not. The remaining work is mostly identity, not more word lists.

## 2. Headline numbers

TC artifact, English client, all components on.

| Component | Cases | Text | Exact | Skipped |
| --- | ---: | ---: | ---: | ---: |
| Battle talk | 27,610 | 100.0% | 90.8% | 22 |
| Chat bubbles | 27,185 | 100.0% | 90.9% | 12 |
| Item name | 50,569 | 100.0% | 99.7% | 0 |
| Nameplates | 51,325 | 100.0% | 96.7% | 0 |
| Runtime text | 934 | 98.8% | — | 5 |
| Selection | 12,347 | 99.1% | 83.4% | 1,374 |
| Talk | 28,380 | 99.3% | 91.3% | 1,381 |
| Talk (scripts) | 267,115 | 97.2% | 95.3% | 247 |
| **All** | **465,465** | **98.3%** | **94.9%** | **3,041** |

Two corrections when reading this table:

- **`Addon.Text` is counted twice.** It is 11,909 cases under `Talk` and the same 11,909 under
  `Selection`. Excluding it, Talk is 16,471 cases, 98.8% text, 97.4% exact.
- **`Exact` is not a correctness score.** It compares the returned Chinese with the row's own
  Chinese after stripping digits and macros. It flags a wrong row, but also a runtime value the
  harness chose and a different valid translation of the same line. For scripts, 8,183 of the
  12,099 differences contain a macro in the expected text.

### Per-sheet exact coverage

| Surface | Cases | Exact | Note |
| --- | ---: | ---: | --- |
| Talk, `DefaultTalk` | 13,677 | 97.4% | Alternative official wording, not wrong lines |
| Talk, `Addon` | 11,906 | 82.8% | Short labels collide with other Addon rows |
| Selection, `Addon` | 11,801 | 82.9% | Same collision |
| Selection, buttons/choices | 438 | 95.2% | `GimmickYesNo`, `GoldSaucerTalk` |
| Battle talk, `NpcYell` | 17,934 | 88.1% text | In game the row id is passed; the text number does not apply |
| Battle talk, `InstanceContentTextData` | 9,357 | 96.0% | Text-only surface |
| Battle talk, `ContentTalk` | 319 | 90.9% | Text-only surface |
| Chat bubbles, `Balloon` | 9,251 | 96.3% | Text-only surface |
| Nameplates, `EObjName` | 7,840 | 91.8% | Generic object names repeat |
| Item name, `Item` | 47,070 | 100% | — |
| Item name, `EventItem` | 3,499 | 95.6% | The in-game handler skips event items |

## 3. What still stays English

### 3.1 Talk dialogue

| Kind | Count | Cause |
| --- | ---: | --- |
| Empty CN/TC slot | 195 TC / 198 CN | `DefaultTalk` plus one `GuildleveAssignmentTalk` slot; slot 0 has Chinese, slot 1/2 does not |
| Partial Addon node | 3 | `"\n <Standing: >"`, `"The "`; not a dialogue line |

Talk text coverage is 98.8% excluding the double-counted Addon sheet.

### 3.2 Talk scripts

7,454 of 267,115 cases do not resolve on the text path.

| Reason | Cases | What it is |
| --- | ---: | --- |
| ambiguous: no speaker | 5,892 | No candidate key has a speaker token. Deep Dungeon menus, Halloween menus, retainer calls, storage systems, `Floor one.`, `Proceed to the next floor…` |
| ambiguous: one speaker | 838 | Candidates share one token (`TYPE1`, `HELP5`) that is not a real speaker |
| ambiguous: several speakers | 531 | Different speaker-like tokens; includes test lines (`Deleted`, `Cut line, report if visible in game.`) |
| ambiguous: cutscene | 187 | All candidates are `VOICEMAN`; the text path has no scene |
| not indexed | 6 | Residual key mismatch |

These numbers are a **worst-case upper bound**, not the in-game result. The run already passes a
speaker derived from the dump alias or the key suffix, but it never passes the live speaker name,
the live scene, the script family, the tracked quest, a sibling option, or the chocobo title. The
id column recovers 239 lines by using the key's own scene; the live path recovers more. The 5,892
"no speaker" bucket is the hard core: no key token can ever narrow it.

### 3.3 Selection

108 of 12,347 cases do not resolve. Classified against the Addon sheet:

| Category | Count | Reality |
| --- | ---: | --- |
| Date/time label | 35 | English dump shows a sample date; Chinese has `<Time>` macros. The live Addon text has the macros, so the game may translate this. The coverage tool cannot see it. |
| Literal `?` name gap | 22 | English shows `?` where a name goes; Chinese has `<Sheet(PlaceName…)>`. Likely works in game. |
| Double-space gap | 20 | More than one runtime value; the harness fills only one |
| Chinese needs a number the English does not show | 30 | `One materia affixed` → `鑲有<IntegerParameter(1)>顆魔晶石`. The handler reads text, not `AtkValue` integers. **Real limitation.** |
| Empty Chinese row | 1 | `Addon` 205 `gil` |

The 1,374 skipped cases are client-built labels.

### 3.4 Battle talk

Nothing is untranslated offline: 27,610 / 27,610. The remaining defect is **wrong variant** on
text-only lines: 4.0% of `InstanceContentTextData` and 9.1% of `ContentTalk` can show another
official translation of the same English line. `NpcYell` is exact in game because the row id is
passed.

### 3.5 Other surfaces

- **Chat bubbles**: 100% text; 3.7% of default balloons can show another row's Chinese.
- **Nameplates**: 100% text; 3.3% differ, mostly because several rows share one English name.
  Some differences replace untranslated kana with the localized duplicate and are improvements.
- **Item name**: 100% on the real `Item` surface. `EventItem` is measured although the handler
  skips ids ≥ 2,000,000.
- **Runtime text**: 923 / 934. The 7 player-name misses are mostly ambiguous lines the live name
  node resolves, or a Chinese line that is only a player-name macro. The 5 addon-gap misses are a
  mix of harness values and prompts the current template cannot fill.

## 4. The problem that keeps coming back

The matcher keeps gaining rules. The fixes fall into four groups.

### 4.1 Shared and ambiguous dialogue lines: 14 PRs

`#150`, `#163`, `#178`, `#179`, `#180`, `#190`, `#191`, `#192`, `#193`, `#194`, `#195`, `#224`,
`#233`, `#246`.

Each report adds one discriminator: speaker, cutscene scene, punctuation, gender, time of day,
the game's conditional template, the chocobo service, the stand's unlock state. #191 says it
plainly:

> Every report after that added another shared line the current signals could not separate.

This is structural. The lookup is keyed on English text. Many surfaces expose no stable id. The
official CN/TC translation differs per context while English repeats: `Floor one.`, `Ha!`,
`Are you sure…?`, retainer lines, chocobo help lines. A word list can never finish this.

### 4.2 Selection prompts and templates: 14 PRs

`#89`, `#107`, `#121`, `#122`, `#171`, `#172`, `#173`, `#174`, `#175`, `#176`, `#196`, `#220`,
`#236`, `#237`.

Recurring causes: runtime values, a missing dump row, template specificity, rereading the
plugin's own Chinese, the index not being ready, a prompt that does not fit, and other plugins
reading the node.

### 4.3 Player name and branches: 9 PRs

`#50`, `#73`, `#83`, `#85`, `#165`, `#177`, `#180`, `#194`, `#224`.

The dumps write `Player`, `Player Player`, `Mistress`, `lad`, `milady`; the client shows the real
name and the other branch. The word lists never covered every case, which is why #224 switched to
the game's own conditional template.

### 4.4 Native display: 20+ PRs

Bubbles, wrapping, subtitles, chat-log restore, font replacement, restoring English after the
draw. This is the largest raw count, but it is display work, not matching work.

The lesson: **stop adding a rule per reported line.** Use the id the game already has. The old
heuristics stay as fallbacks for surfaces that expose no id.

## 5. The general fix: identity first

The game usually knows which line it is drawing. The plugin should ask for that identity and use
text only when no identity exists.

### 5.1 Identity sources per surface

| Surface | Identity | Status |
| --- | --- | --- |
| Sheet dialogue (`DefaultTalk`, `GimmickTalk`, …) | `EventHandler.Info.EventId` → sheet row | Used |
| Quest, CustomTalk, GuildLeve dialogue | `LuaEventHandler.LuaTexts` map key = EXD row id | Used, but selected by value match |
| Same, exact line | `HandleEventYieldPacket` yield id → `LuaTexts[yieldId]` | **Proposed, first fix** |
| Cutscene subtitle | Cutscene sheet row from `PlayCutSceneTask.CutscenePath` | Used |
| Instanced subtitle, battle talk | `InstanceContentTextClip.TypedData.RowId` / `ResolvedRowId` | Available, not used |
| Selection prompt from the `Addon` sheet | `AtkTextNode.TextId` + `SheetType`, or the addon's `AtkValue` row id | **Research, version check** |
| Selection prompt values | `AtkUnitBase.AtkValues` / `AtkValuesSpan` | Available, not used |
| NpcYell battle talk / bubble | `NpcYell` row id | Used |
| Nameplate / item | sheet row ids | Used |

### 5.2 Event yields

`PacketDispatcher.HandleEventYieldPacket` receives the line's identity before the addon draws it:

```csharp
void HandleEventYieldPacket(EventId eventId, short scene, byte yieldId,
                            int* intParams, byte intParamCount);
```

`LuaEventHandler.LuaTexts` is `StdMap<uint, LuaEventHandlerLuaText>` and each value holds `Key`
and `Value`. The map key is the EXD row id; #206 verified that for CustomTalk. #206 already keeps
the map key and trusts the key when the live row id equals the artifact row id.

What it does not do is ask *which* map entry is on screen. It walks every entry and keeps the
values whose SeString template matches the live text. When several entries share one value, it
keeps all of them and the store has to guess. The yield id should name the entry directly. If
`LuaTexts[yieldId]` holds the displayed line, the guess disappears.

This is the first fix. It is general: it applies to every event dialogue and menu line, not to a
particular prompt. It works on every client language because the key and row id are
language-independent.

### 5.3 Selection prompts

`AtkTextNode` in current FFXIVClientStructs has `TextId` at `0xC0` and `SheetType` at `0x166`.
`AtkUldManager.SetupText` fills a node from `TextId` + `SheetType`. If the selection prompt node
is filled from the `Addon` sheet, `TextId` is the Addon row id. That would remove the 17% short
label collision and the 57 dump-shape misses.

The installed `FFXIVClientStructs` 7.57.0.9414 does **not** expose `TextId`. `SheetType` exists as
a name, but the field on `AtkTextNode` is not confirmed. Read the offsets only after a dev probe
confirms them for the installed game build. The fallback probe is `AtkUnitBase.AtkValues`:
`SelectYesno.StandardAtkValues` slot 0 is the prompt string, and the remaining slots vary per
addon. Log every value for a set of known prompts and compare an integer slot with the Addon row
id. Do not use an index until it is confirmed.

The same probe should read `AtkValues` for the 31 parameter-only prompts. The handler currently
recovers values from the English words. Reading the addon's own integers would fill prompts whose
English does not show the number.

### 5.4 Battle talk

`InstanceContentTextClip` is the scheduler entity behind both `ShowBattleTalkImage` and
`TalkSubtitle`. It exposes:

- `TypedData.RowId` — the `InstanceContentTextData` row.
- `ResolvedRowId` — the row after `ResolveText()`.
- `ResolvedBNpcNameRowId` — the speaker row.
- `DisplayMode` — `BattleTalkImage` or `TalkSubtitle`.

If the active clip is readable when the battle talk box opens, the `InstanceContentTextData` line
resolves by row id instead of by text. `ContentTalk` needs its own research: the duty NPC line may
come from a different clip or from the content director.

## 6. First fix: event-yield identity

**Goal.** Every line delivered by an event yield resolves through the exact key the game used,
without comparing English text. The text path stays as the fallback.

### Phase 0 — probe, before any product code

Add a dev-only probe (behind `SINOPHONE_TESTING`) that:

1. Hooks `PacketDispatcher.Addresses.HandleEventYieldPacket` with
   `IGameInteropProvider.HookFromAddress`, using the signature above. The callback only copies its
   arguments; it does nothing else.
2. Keeps the last few yields: `eventId`, `scene`, `yieldId`, integer parameters, and a timestamp.
3. On a `Talk` line, logs the displayed `AtkValue[0]`, the active handler's `EventId`, `LuaKey`,
   and every `LuaTexts` entry `(map key, Key, Value)`.
4. Prints whether `LuaTexts[yieldId]` exists and whether its `Value` equals the displayed line.

Run it on at least three shapes:

- a quest line,
- a CustomTalk menu line from the list of `ambiguous: no speaker` cases,
- a chocobo `HELP5` line, where two keys share the English text.

**Acceptance for Phase 0.** The log names the exact map entry for each sample, or it documents the
real mapping (for example `yieldId + 1`, or a different field). If the yield id does not index the
map, stop and update this plan before writing product code.

### Phase 1 — product path

1. Add an `EventYieldReader` that owns the hook and the short history. Clear the history on
   `Talk` open, close, and after a few seconds without a new yield.
2. In `TalkEventReader.ReadContext`, take the newest yield that matches the active handler's
   `EventId` (and scene when both are known).
3. Read `LuaTexts[yieldId]`. Add its `Key` and `RowId` to `DialogueContext` as the first script key.
   The existing `ScriptRowIds` trust path then resolves the line by row id, with no English
   compare, on every client language.
4. If the yield is missing, stale, belongs to another event, or the handler is not a Lua handler,
   use today's value-match path. Never fail the line because the hook missed.
5. Wrap the callback in the hook guard. Record a `FailureTrace` step, for example
   `script.yield`, when the exact key is used or the fallback runs.
6. Log at Debug once per line: the event id, scene, yield id, key, and whether the text fallback
   ran. Do not log in a per-frame path.

### Tests

- The yield history keeps the newest entry per event id and drops stale entries.
- A yield with a matching event id and scene selects `LuaTexts[yieldId]`.
- A yield for another event id is ignored.
- A missing `LuaTexts` entry falls back to the value match.
- The exact key wins over a text candidate that would have been ambiguous.
- The two `TEXT_CHOCOBOTAXISTAND_*_HELP5` keys resolve to their own Chinese.
- `Floor one.` resolves through a synthetic `LuaTexts` entry with the right yield id.
- The hook callback never throws into the game.
- Integration: the store resolves a live key + row id where the displayed value differs (the
  existing #206 test can be reused).
- The release build contains none of the probe code (`HarnessBuildTests` style check).

### Acceptance

- A dev build logs the exact key for every Phase 0 sample and does not use the text path for them.
- The failure recorder shows `outcome=resolved` with the `script.yield` step.
- Lines with no yield still translate as they do today.
- No per-frame work and no new allocation on the lookup path.
- The change is documented in `docs/clientstructs.md`, `docs/architecture.md`, and
  `docs/translation-workflow.md` in the same pull request.

### Risks

| Risk | Mitigation |
| --- | --- |
| The yield id does not index `LuaTexts` | Phase 0 proves or disproves it before product code |
| The packet arrives before the handler is ready | Keep the last few yields; match by event id and a short time window |
| Several yields arrive for one line | Keep the newest; clear on addon open/close |
| The handler's `LuaTexts` is already cleared | Fall back to the value match; keep the text path |
| A game patch moves the packet address | Use the Dalamud address; fail open if the hook cannot install |

## 7. Roadmap to 100%

1. **Event-yield identity** (this document's first fix). Removes the largest script ambiguity.
2. **Selection prompt identity.** Probe `AtkTextNode.TextId`/`SheetType`, then use the Addon row id.
   Read `AtkValues` for the 31 parameter-only prompts. Add `Warp` to the selection sources.
3. **Battle talk identity.** Read `InstanceContentTextClip` row ids for
   `InstanceContentTextData` and research `ContentTalk`. Use the cutscene row for `TalkSubtitle`.
4. **Coverage tool.** Measure the identity paths, count data gaps apart, add per-source tables,
   print exact differences, and gate on exact coverage.
5. **Data.** Verify which of the empty English slots are reachable in game (195 in TC, 198 in CN).
   Keep the reachable ones as a documented data gap. Resolve `EventItem` for the tooltip: try
   `Item` first, then `EventItem`, and use `EventItem` for the English bracket.
6. **Keep the heuristics.** Speaker, scene, punctuation, chocobo, and template rules stay as
   fallbacks for lines with no yield. Do not remove them until the identity path covers their
   cases.

## 8. Coverage tool defects found by this investigation

1. `Addon.Text` is counted under both Talk and Selection. Move it to Selection, or give it its own
   component.
2. `EventItem` is counted as an item surface although the handler skips event ids.
3. Exact uses the text-only path even when the game passes a row id. NpcYell's 11.9% text
   difference is not the in-game result.
4. `Runner.Run` sets `scripts.ResolvedById = scripts.Resolved`, discarding the cutscene-scene
   narrowing. Counting it adds 239 lines and contradicts `docs/testing.md`.
5. No live context is modelled: speaker name, scene, script hints, tracked quests, unlock state,
   speaker title. The ambiguity buckets are worst-case.
6. `SpeakerOf(key)` invents speakers from suffixes (`HELP5` → "Help5", `TYPE5` → "Type5").
7. Selection enumerates only Addon rows, not script options from `CutSceneSelectString` or quest
   menus. The selection-script fixes are not measured.
8. `Warp` (507 prompts), `GimmickBill` (96), `GoldSaucerTextData` (89), `CSBonusTextData` (6), and
   `MKDLore.Name` (30) are indexed but mapped to "shown by nobody". `Warp` is clearly a selection
   source.
9. Exact differences are only printed when a component has misses, and they are not in the JSON.
   Battle talk, bubbles, nameplates, and item have zero misses, so their 3–9% differences are
   hidden.
10. The gate ignores exact coverage. A change that resolves the same number of lines but picks the
    wrong ones passes.
11. Runtime cases have no speaker and a null display resolver. Ambiguous player-name lines count
    as misses, and a Chinese line that is only a player-name macro can return empty.
12. Addon templates are built only from `UNKNOWN` and double-space shapes. The dump's `?` and
    sample-date forms are not recognized, producing 57 false selection misses.

## 9. How to reproduce

```sh
# From a checkout with the published artifacts and the English dump:
pwsh -File scripts/Test-Coverage.ps1 -Variant tc -Language en
pwsh -File scripts/Test-Coverage.ps1 -Variant cn -Language en

# Gate against the baseline:
pwsh -File scripts/Test-Coverage.ps1 -Gate tools/Sinophone.Coverage/coverage-baseline.json
```

The investigation also ran an instrumented copy of the tool to dump every exact difference and
per-sheet totals. The numbers in this file come from that run; the shipped report caps the lists.

The TC and CN artifacts were compared slot by slot for `DefaultTalk`. They do not agree: TC has
195 gaps and CN has 198, with four slots empty only in CN and one only in TC; three CN rows are
absent from the TC artifact. Cross-variant fallback closes neither the CN-only slots nor the rows
the TC dump lacks. `scripts/Test-Coverage.ps1 -Gaps -Variant tc` (or `cn`) writes the exact list as
`gaps.md` and `gaps.json`.

## 10. Tracking

- Epic: #248
- First fix, event-yield identity: #249
- Selection prompt identity and `AtkValues`: #250
- Battle talk row id: #251
- Coverage tool measurement: #252
- Data-gap triage: #253

## 11. References

- [FFXIVClientStructs `LuaEventHandler`](https://ffxiv.wildwolf.dev/api/FFXIVClientStructs.FFXIV.Client.Game.Event.LuaEventHandler.html)
- [`LuaEventHandler` source](https://github.com/aers/FFXIVClientStructs/blob/main/FFXIVClientStructs/FFXIV/Client/Game/Event/LuaEventHandler.cs)
- [`PacketDispatcher` source](https://github.com/aers/FFXIVClientStructs/blob/main/FFXIVClientStructs/FFXIV/Client/Network/PacketDispatcher.cs)
- [Dalamud `NetworkHandlers` yield hook](https://github.com/goatcorp/Dalamud/blob/master/Dalamud/Game/Network/Internal/NetworkHandlers.cs)
- [`InstanceContentTextClip`](https://ffxiv.wildwolf.dev/api/FFXIVClientStructs.FFXIV.Client.Game.Event.InstanceContentTextClip.html)
- [`AtkTextNode`](https://ffxiv.wildwolf.dev/api/FFXIVClientStructs.FFXIV.Component.GUI.AtkTextNode.html)
- [`AddonSelectYesno`](https://ffxiv.wildwolf.dev/api/FFXIVClientStructs.FFXIV.Client.UI.AddonSelectYesno.html)
- [Dalamud `ISeStringEvaluator.EvaluateFromAddon`](https://github.com/goatcorp/Dalamud/blob/master/Dalamud/Plugin/Services/ISeStringEvaluator.cs)
- [ClientStructs and hook research](clientstructs.md)
- [Translation workflow](translation-workflow.md)
- [Text coverage](text-coverage.md)
- [Testing](testing.md)
