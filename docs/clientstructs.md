# ClientStructs, hooks, and Lua research

What this project has learned about the game's UI structures. Read this before researching a new
surface, so you do not repeat a dead end or pick a method that already failed.

**Last checked:** 2026-12-17, against FFXIVClientStructs 7.58.1.9524, as shipped with the Dalamud
distribution pulled by `Dalamud.NET.SDK/15.0.0`. A game patch moves fields and vtable slots. When a
claim here does not match the installed assembly, the assembly wins; update this file.

## How to read the labels

- **Used** means the repo calls it today. The file is named.
- **Available** means the type or member exists in the installed FFXIVClientStructs or Dalamud, but
  the repo does not call it yet. Check the member before using it.
- **Unverified** means it was seen once, or comes from another plugin, and needs a live check.

## 1. Use the highest layer that answers the question

| Need | Use | Not |
| --- | --- | --- |
| Addon opened, refreshed, closed, drawn | Dalamud `IAddonLifecycle` | A hook on the addon's draw |
| Draw a plate name | Dalamud `INamePlateGui.OnNamePlateUpdate` | The nameplate addon's text node |
| Change a chat log line | Dalamud `IChatGui.ChatMessage` | The chat log node |
| Read a sheet | `IDataManager` | Screen text |
| Run a SeString macro | `ISeStringEvaluator` | A hand-written macro parser |
| Pre-layout text | The addon's own `VirtualTable->OnSetup` / `OnRefresh` | A hook on the UI module's draw |
| Text the game measures before it draws | `AtkValue` strings before layout | A text node write after layout |
| State the addon does not expose | `UIState`, `EventFramework` | Screen scraping |

The default for a new surface is `IAddonLifecycle` plus a text node write, or an `AtkValue` swap if
the addon exposes its line as values. Reach for a raw detour only when the Dalamud event cannot run
at the right moment.

## 2. Raw hooks in use

| Surface | Hook | Address or slot | Callback shape | File |
| --- | --- | --- | --- | --- |
| `Talk`, `TalkSubtitle` pre-layout | `AtkUnitBase.VirtualTable->OnSetup` and `->OnRefresh` | Per addon class; the pointer is read from the live addon | `void(AtkUnitBase*, uint count, AtkValue*)`, refresh returns `bool` | `Handlers/TalkHandler.cs:155` |
| Battle talk | `UIModule.VirtualTable` | typed `ShowBattleTalk`, `ShowBattleTalkImage`, `ShowBattleTalkSound` | see below | `Handlers/BattleTalkHandler.cs` |
| Yell chat bubble | `NpcYellBalloon.MemberFunctionPointers.OpenBalloon` | named function pointer | see below | `Handlers/ChatBubbleHandler.cs:105` |
| Game font | `ResourceManager.GetResourceSync` / `GetResourceAsync` | `MemberFunctionPointers` in `FFXIVClientStructs` | swaps path & CRC32 hash before handle creation | `Fonts/FontReplacementService.cs` |
| Game font | `ReadSqPack` | signature `40 56 41 56 48 83 EC ?? 0F BE 02` | `byte(nint, SeFileDescriptor*, int, bool)` | `Fonts/FontReplacementService.cs:36` |
| Game font | `ReadFile` | signature in `FontReplacementService.cs:37` | same shape; called, not hooked | same |
| Game font | `CheckFileState` | signature `E8 ?? ?? ?? ?? 48 85 C0 74 ?? 4C 8B C8 44 0F B6 C5` | `nint(nint, ulong crc64)`; answers absent for a replaced texture | same |
| Game font | `TextureResourceHandle.OnLoad` | signature `40 53 55 41 54 41 55 41 56 41 57 48 81 EC ?? ?? ?? ?? 48 8B D9` | `byte(TextureResourceHandle*, SeFileDescriptor*, byte)` | same |
| Game font | `LoadTexFileLocal` | signature in `FontReplacementService.cs` | `byte(TextureResourceHandle*, int lod, SeFileDescriptor*, byte)`; called, not hooked | same |
| Game font | `TextureResourceHandle.UpdateCategory` | signature `0F B7 41 ?? FF C8` | `void(TextureResourceHandle*)`; called, not hooked | same |

Battle talk delegate signatures, copied from the code:

```csharp
void ShowBattleTalk(UIModule*, CStringPointer name, CStringPointer text, float duration, byte style);
void ShowBattleTalkImage(UIModule*, CStringPointer name, CStringPointer text, float duration,
                         uint image, byte style, int sound, uint entityId);
void ShowBattleTalkSound(UIModule*, CStringPointer name, CStringPointer text, float duration,
                         int sound, byte style);
```

Yell balloon:

```csharp
void OpenBalloon(NpcYellBalloon* balloon, CStringPointer text, float playTime, bool softOpen,
                 float openDelay, bool printToLog, bool reducedCloseChecks, bool ignoreRangeCheck,
                 byte parentBone);
```

Notes:

- Battle talk hooks read typed function pointers directly from `UIModule.Instance()->VirtualTable`
  (`ShowBattleTalk`, `ShowBattleTalkImage`, `ShowBattleTalkSound`) instead of hardcoded vtable
  indices, so ClientStructs updates catch moved slots at build time.
- `Talk` and `TalkSubtitle` have **separate** vtable entries. A hook placed for one does not serve
  the other, so the handler installs a pair per addon. The callback closes over the addon name,
  because the vtable entry is shared by every instance of that addon class.
- Do not read `addon->VirtualTable` after the addon closed. The handler installs only on
  `PostSetup`, `PostRefresh`, `PostUpdate`, and `PreDraw`.
- `ReadSqPack` runs on the game's file thread. Never throw through it; fall back to
  `hook.Original`.

## 3. Dalamud events in use

| Event | Used for | File |
| --- | --- | --- |
| `IAddonLifecycle` `PostSetup`, `PostRefresh`, `PostUpdate`, `PreDraw`, `PostHide`, `PostClose`, `PreFinalize` | Every addon surface | `Handlers/` |
| `INamePlateGui.OnNamePlateUpdate` | Native nameplates, before the plate is baked | `Handlers/NamePlateNameWriter.cs` |
| `INamePlateGui.RequestRedraw` | Apply or drop names at once | same |
| `IChatGui.ChatMessage` | Put English back into the Story tab (`ChatLogRestorer`) and read-only system-channel observation for display-side chat translation (`ChatLogPanelHandler`) | `Handlers/ChatLogRestorer.cs`, `Handlers/ChatLogPanelHandler.cs` |
| `IChatGui.LogMessage` | Read-only `ILogMessage.LogMessageId` observation to correlate parameterized `LogMessage` lines without mutating chat data | `Handlers/ChatLogPanelHandler.cs` |
| `IGameGui.HoveredItemChanged` | Item tooltip name and description (`ItemDetail`) | `Handlers/ItemNameHandler.cs` |
| `IGameGui.HoveredActionChanged` | Action/Trait/MainCommand tooltip (`ActionDetail`) | `Handlers/ActionStatusHandler.cs` |
| `IAddonLifecycle` (`ItemDetail`, `MiragePrismPrismItemDetail`, `Shop`, `InclusionShop`, `ShopExchangeCurrency`, `ShopExchangeItem`, `MiragePrismPrismBoxCrystallize`, `ActionDetail`, `Tooltip`, `ActionMenu`, `AreaMap`, `_NaviMap`, `_LocationTitle*`, `_DTR`, `Teleport`, `TelepotTown`, `_ToDoList`, `Journal`, `JournalDetail`, `JournalAccept`, `JournalResult`, `ContentsFinder`, `ContentsFinderConfirm`, `ContentsInfo`, `LookingForGroup`, `LookingForGroupDetail`, `_TargetInfo`, `_TargetInfoMainTarget`, `_TargetInfoTargetOfTarget`, `_FocusTargetInfo`, `_EnemyList`, `MinionNoteBook`, `MountNoteBook`, `OrnamentNoteBook`, `TitleList`, `CharacterTitle`, `AkatsukiNote`, `WeeklyBingo`, `MYCWarResultNotebook`, `VVDNotebook`, `MKDLoreBook`, `QuestRedo`, `RelicNoteBook`, `Character`, `CharacterStatus`, `CharacterClass`, `CharacterRepute`, `ConfigSystem`, `ConfigCharacter`, `ChatLogPanel_0..3`) | Plugin-safe compatible native draw swaps (`PostDraw` restore on `JournalAccept`, `JournalResult`, `LookingForGroup`, `LookingForGroupDetail`, `TelepotTown`, `Teleport`, `Shop`, `InclusionShop`, `ShopExchangeCurrency`, `ShopExchangeItem`, `MiragePrismPrismBoxCrystallize`; hash-gated persistent line-buffer swap without `PostDraw` on `ChatLogPanel_0..3`) | `Handlers/DrawNodeSwapper.cs`, `ItemNameHandler.cs`, `ShopHandler.cs`, `ActionStatusHandler.cs`, `PlaceNameHandler.cs`, `QuestHandler.cs`, `DutyHandler.cs`, `TargetHudHandler.cs`, `CollectibleHandler.cs`, `CodexHandler.cs`, `MenuChromeHandler.cs`, `ChatLogPanelHandler.cs` |
| `ITargetManager.Target`, `FocusTarget`, `IObjectTable.SearchByEntityId` | Link Talk lines to the NPC's event handler and resolve target/focus/enemy-list HUD names by entity identity | `Handlers/TalkEventReader.cs`, `Handlers/TargetHudHandler.cs` |
| `IGameGui.GetAddonByName<AtkUnitBase>(name, 1)` | Reach an addon outside a lifecycle event | several |
| `RaptureAtkModule.Instance()->ShowTextGimmickHint` | Live native FFXIV Chinese font check window (`_TextGimmickHint`) during setup and settings | `UI/NativeFontCheckPreview.cs` |
| `AtkModule` vtable slot `43` (`ReloadFonts`) | Hot-reload game font atlases on the framework thread | `Fonts/FontReplacementService.cs` |
| `ResourceManager` `ResourceGraph`, `ExdModule.GetSheetByName`, `AtkStage.AtkFontManager` | Read-only live EXD & font cache inspection | `Diagnostics/ExdCacheProbe.cs` |
| `RingBufferExcelPageRowResolver.Clear` (`vfunc 5`) | Clear unpinned lazy-loaded EXD row caches (`RowCapacity > 0`) on demand in the dev Testing tab and `ExdCacheProbe` | `NativeUi/ExdCacheReloader.cs` |
| `AddonArgs.GetAddonPointer<AtkUnitBase>()` | Reach the addon inside a lifecycle event | several |

`IChatGui.ChatMessage` hands `IHandleableChatMessage`; cast to `IMutableChatMessage` to replace
`Message` and `Sender`. Check `LogKind` (`NPCDialogue`, `NPCDialogueAnnouncements`,
`SystemMessage` for the Story tab).

## 4. Addon reference

Type names below were found in the installed `FFXIVClientStructs.dll`. A type existing does not
mean its fields are named or stable; check the assembly before relying on a field.

### 4.1 `Talk` — the dialogue window

- Addon name: `Talk`. Struct: `AddonTalk` (Used).
- Text source: `AtkValue[0]` is the line, `AtkValue[1]` is the speaker name (Used).
- Text nodes: node **2** is the speaker name, node **3** is the dialogue (Used; confirmed from a
  live scan). `NativeTextWriter.TalkNameNodeId` and `TalkTextNodeId`.
- Other text nodes: fields `AtkTextNode220`, `AtkTextNode228`, `AtkTextNode238`, `AtkTextNode240`,
  `AtkTextNode248` (Used for the segment retry). The width of `AtkTextNode228` is the wrap target.
- Pre-layout write: swap `AtkValue[0]` and `[1]` before calling the original, then put the caller's
  values back after. The game measures and sizes the box for the Chinese. `SwappedValues` in
  `TalkHandler.cs:259`.
- Node write is the fallback: `NativeTextWriter.WriteFitted`, then reapply on every `PreDraw`
  because the game rewrites the node while the text stream runs. `NativeTextWriter` records the
  first template width, height, flags, font size, and leading per node so empty/short clears do not
  leave node 3 (`AtkTextNode228`) shrunk to zero width with `WordWrap` stuck on across lines.
- On `PreFinalize`, `TalkHandler` disposes its vtable hooks and clears `_gameDefaults` so a recreated
  addon gets fresh hooks instead of keeping stale hook addresses; `RepairNarrowTalkTextNode` widens
  a `< 120px` dialogue text node from its container width before wrapping or fitting.
- The line is wrapped with `CjkLineWrapper` to the width of node 228 minus one glyph, because the
  CJK glyphs are wider than the Chinese client's and the game would start a new line with a closing
  mark (`TalkHandler.WrapForTalkBox`).
- `WindowNode` and `RootNode` give the panel size for the layout log. Both may be null.

### 4.2 `TalkSubtitle` — the cutscene subtitle band

- Addon name: `TalkSubtitle`. Struct: `AddonTalkSubtitle` (Used).
- Text source: `AtkValue[0]` only. There is no name value (Used).
- Text nodes: ids **2, 3, 4**; the band carries three (Used for measurement and the layout log).
  `SubtitleFirstTextNodeId = 2`.
- Fields `SubtitleMaxWidth` and `SubtitleScale` are read for the layout log (Used). They suggest the
  band fits one line by scaling, not by growing. Do not write the nodes: the band draws the line it
  was measured with, so the `AtkValue` swap is the whole surface.
- A subtitle is not wrapped before the write. The band's own width and scale decide the fit.
- A subtitle has no speaker, so name lookup and the Chinese-name bracket do not apply.

### 4.3 `_MiniTalk` — chat bubbles

- Addon name: `_MiniTalk`. Struct: `AddonMiniTalk` (Used).
- Entries in `AddonMiniTalk.TalkBubbles`, each with `BubbleTextNode`, `BubbleNineGridNode`, and
  `BubbleResNode` (Used).
- A yell bubble is started by `NpcYellBalloon.OpenBalloon`, so the hook can translate before the
  game measures it (Used). A default `ENpcBase.Balloon` has no such call; its text node is written
  in place on every draw, guarded by a hash of the text (Used).
- Fit the background, not the text node. The node's width and flags are what the game wraps at, and
  changing them makes it write hard breaks into the line. `BubbleLayout.FitTo` changes the nine-grid
  and the bubble res node only.
- Padding rule: keep the margin the game drew for the English line only when it is a real inset
  (larger than zero and no wider than the nine-grid corners). Otherwise use the corners. This rule
  is `BubbleGeometry.Padding` and is fully tested without the game.
- Do not restore the previous line's sizes before capturing a new one. The capture is then the old
  line's background, which produced a tall empty bubble. Do not restore on `PostHide` either: the
  addon hides and shows between lines and each restore plus rewrite rebuilds the font cache.
- Do not write a text node for a line with no translation; remember it so it is not retried every
  frame.

### 4.4 `ItemDetail` and `MiragePrismPrismItemDetail` — item tooltips

- Addon name: `ItemDetail`. Struct: `AddonItemDetail` (Used).
- Typed fields used (no magic ULD node ids):
  - `AddonItemDetail.ItemNameText` (`0x3B8`) — item name (falls back to overlay if missing).
  - `AddonItemDetail.DescriptionGroup` (`0x428`) and `AddonItemDetail.DescriptionText` (`0x430`) —
    item description container and text node. Never touch `ShopSellingPriceText` or nodes appended
    by third-party tooltip plugins.
  - Vertical reflow uses shared `TooltipVerticalReflow` (backed by `ActionDetailLayoutPolicy`) to
    grow/shrink `DescriptionGroup`, shift inner siblings (such as `CrafterNameText`) and lower root
    groups (`ShopSellingPriceGroup`, `EffectsGroup`, `BonusesGroup`, `CraftingAndRepairsGroup`,
    `MateriaGroup`, `ControlHints`), resize full-height frames (`Node 102` `Comp 1001` NineGrid and
    `Node 104`), and clamp `addon->Y` inside screen bounds. `ItemDetail` keeps `RootNode->Height`
    at its ULD default (`320`) even when live `Node 102` / `Node 104` frames are shorter, so
    `ActionDetailLayoutPolicy` matches visible `Y <= 1` frame nodes that span down past the
    description/content rather than requiring `Height >= RootNode->Height`.
- Glamour Dresser tooltip: addon name `MiragePrismPrismItemDetail`. There is **no**
  `AddonMiragePrismPrismItemDetail` struct in FFXIVClientStructs 7.58.1.9524; never cast it to
  `AddonItemDetail*`. Read the item id from `AgentMiragePrismPrismItemDetail.Instance()->ItemId`
  (`0x54`) and locate the title and description nodes dynamically via `DrawNodeSwapper.CollectTextNodes`
  matched against English `Item.Name` (preserving HQ `\uE03C` / collectible `\uE03D` suffixes) and
  `Item.Description`.
- Hovered item id: `IGameGui.HoveredItemChanged`. Raw id offsets (Used):
  - `>= 2,000,000` is an event item (`EventItem` for name, `EventItemHelp` col 0 for description).
  - `>= 1,000,000` is a high-quality item; subtract the offset (`Item` col 2 for description).
  - `>= 500,000` is a collectible item; subtract the offset (`Item` col 2 for description).
- The tooltip sizes the name node to the English name. Clear `WordWrap` and `Ellipsis`, grow the
  width to the measured text, and put the height back to the size the game gave the English name.
  The header draws at the bottom of the node, so an extra line stacks upward; growing the height
  pushes the English line down over the description.
- `GetTextDrawSize` measures with the node's own font. `AtkTextMeasure` supplies a null-terminated
  UTF-8 buffer; a buffer without the terminator makes the game read past the text.
- The tooltip rewrites its own name while open, so reapply on `PreDraw`, the same guarded per-frame
  write as `Talk`.
- On hide and finalize, drop the saved text; the node may already belong to another addon.
- **`ActionDetail` ULD node ids (Used):** `ui/uld/ActionDetail.uld` stores the title in node `5` (`MultiLine | WordWrap`), the category/subtitle in node `6` (single-line), and the action description in node `19` (`MultiLine | WordWrap`, `FontSize = 12`, `LineSpacing = 14`, inside container node `17` `y = 106`, `w = 374`, `h = 24`). Footer rows sit below it (`21` Acquired `y = 134`, `27` Affinity `y = 151`), and full-height frame/background nodes (`30` component `2001`, `32` NineGrid) match `RootNode.Height` (`180` in ULD). Live `AtkResNode.ChildNode` starts at the highest-id child (`32` in `ActionDetail`, `104` in `ItemDetail`) with siblings linked via `PrevSiblingNode` (`NextSiblingNode == null`), so `TooltipVerticalReflow` walks both sibling directions plus `UldManager.NodeList` and sets `DrawFlags |= 1` after modifying `Y`/`Height`. `ActionStatusHandler` targets node `19` directly instead of the longest string so short descriptions are not beaten by category/affinity labels or IDs appended by other plugins, and `ActionDetailLayoutPolicy` reflows `17`, footer siblings (`21`, `27`), `RootNode`, `30`, and `32` when Chinese descriptions are taller or shorter than English. Node `5` must not be resized by `ResizeNodeForCurrentText()` while `WordWrap` is set, because shrinking its width below `306px` makes FFXIV hard-wrap titles with embedded line breaks; `GrowSingleLine` clears `WordWrap` and `Ellipsis` first, and `TryRepairNarrowActionDetailTitleSize` restores an already-narrowed node `5` back to `306x30`.

### 4.5 Selection dialogs

Addon names: `SelectYesno`, `DifficultySelectYesNo`, `SelectString`, `SelectIconString`, `SelectOk`, `CutSceneSelectString`
(Used). Text lives in text nodes, not values.

| Addon | Typed fields used |
| --- | --- |
| `SelectYesno` | `PromptText`, `AtkTextNode298`, `YesButton`, `NoButton`, `AtkComponentButton238`, `AtkComponentButton260`, `AtkComponentButton268`, `AtkComponentButton270`, `ConfirmCheckBox`, `AtkComponentHoldButton278`, `AtkComponentHoldButton280`, `AtkComponentHoldButton288` |
| `DifficultySelectYesNo` | `PromptText`, `ProceedButton`, `LeaveButton` (follows `SelectionYesNo`; radio buttons and other text nodes come from the `RootNode` + `UldManager.NodeList` walk, where `ComponentType.RadioButton` components receive `SelectionNodeRole.Button`) |
| `SelectOk` | `PromptText`, `OkButton` |
| `SelectString` / `SelectIconString` | `PopupMenu.PopupMenu.List` item renderers, `PopupMenu.EntryNames` paired with `EventHandlerSelector.Instance()` |
| `CutSceneSelectString` | `TextLabel->AtkTextNode`, `OptionList` |

- Node discovery walks `RootNode`, `UldManager.NodeList`, and the typed fields (Used). The cutscene
  addon can keep its nodes only in `UldManager`.
- **Event selector identity (Used).** `EventHandlerSelector.Instance()` exposes `AddonId`,
  `OptionsCount`, and `Options[i].Handler` for open `SelectString` / `SelectIconString` menus.
  When `AddonId == addon->Id`, `TalkEventReader.ReadSelectionSelectorOptions` maps each option's
  `EventHandler` through `SelectionEventSurfaces.TryGetRow` (`CustomTalk`, `Warp`, `TopicSelect`,
  `SpecialShop`, `GilShop`, `CollectablesShop`, `FccShop`, `DisposalShop`, `ChocoboTaxiStand`,
  `Quest`) and extracts `LuaKey` for all seven verified `LuaEventHandler` subclasses (`Quest`,
  `CustomTalk`, `GuildLeveAssignment`, `Aetheryte`, `Warp`, `CraftLeveClient`, `ExitRange`).
- **Prompt row id (Used, fail-open).** `FFXIVClientStructs 7.58.1` exposes typed `AtkTextNode.TextId`
  and `AtkTextNode.SheetType`. When `context.Row` is empty and `TextId > 0 && SheetType == 0`
  (`Addon`), `SelectionDialogHandler` builds `DialogueRowId("Addon", TextId, "Text")` and uses it
  only when `TranslationStore.VerifyRowText` returns `RowTextMatch.Matched` (including parameterized
  `AddonParameterTemplate` matching). `AtkUnitBase.AtkValues` / `AtkValuesSpan` and
  `SelectYesno.StandardAtkValues` are available; slot 0 is the prompt text and the other slots vary
  per addon, so raw `SelectYesno` integer flags are not guessed as macro parameters.
  See `coverage-investigation.md` §5.3.
- The game lays the dialog out for the English line count. If the Chinese needs more lines,
  `FitPromptLines` joins them into one line and writes it only when it fits the node the game sized.
  Otherwise the extra line reaches over what sits below the prompt. `SelectionLayoutPolicy` keeps
  button and list-item minimum width/height so centered labels stay aligned.
- `PreDraw` runs `SyncBeforeDraw` (comparing addon address, store, and per-node FNV-1a byte hashes)
  so late option population and list scrolling re-translate immediately with zero steady-state
  string allocations, then swaps Chinese in and restores English on `PostDraw`. Restoring already-wrapped
  `OriginalUtf8` into a `WordWrap`/`Ellipsis` `AtkTextNode` must temporarily clear
  `TextFlags.WordWrap | TextFlags.Ellipsis` during `SetText` and restore the original flags right
  after (`DrawNodeSwapper.RestoreOriginalTextWithoutRewrap`) so FFXIV does not re-wrap tight lines
  and insert extra `\r` breaks on each restore. Clear on `PreFinalize`, not on the earlier
  hide/close, because nodes are reused.

### 4.6 Quest & Journal family (`QuestHandler`)

Verified against `FFXIVClientStructs 7.58.1.9524` (Used in `Handlers/QuestHandler.cs`):

- **`_ToDoList` (`AddonToDoList`, Used)**: `RightAligned` (`0x4D7`) controls safe fitting (`FitColumnEllipsis` when right-aligned so HUD lines do not clip past the right edge). Tracked quests come from `UIState.Instance()->QuestTodoList.Todo.TrackedQuests` (`QuestId` is `ushort`, normalize via `65536 + QuestId`; `LeveDataId`, `Name`).
- **`Journal` (plain `AtkUnitBase*`, Used)**: There is no `AddonJournal` struct in ClientStructs. `QuestHandler` walks `DrawNodeSwapper.CollectTextNodes(addon)` dynamically with no magic node ids.
- **`JournalDetail` (`AddonJournalDetail`, Used by both `QuestHandler` and `DutyHandler`)**: Shared child addon embedded via `AtkAddonControl` inside `Journal`, `GuildLeve`, `ContentsFinder`, and `RaidFinder` (owned per instance via `JournalDetailHost.ResolveOwner`, matching `AtkAddonControl.ChildAddons`, `HostId`/`ParentId`, and visible-host fallback so simultaneous `Journal` and Duty Finder windows never collide). Typed `DutyNameTextNode` (`0x258`) holds the quest/leve or duty/roulette title; `JournalCanvasNode` (`AtkComponentJournalCanvas*`, `0x2E8`) holds active-quest description/objective/summary nodes and Duty/Raid Finder's description node (`NodeId = 8`, stub `372x22` under `"Description"`), and `AtkTextNode2A8` (`0x2C0`, ULD node `46` inside `AtkResNode298` node `44`) holds the concatenated multi-paragraph completed-quest body (`_SEQ_01` + `\r\r` + `_SEQ_02` + ...). When hosted by `Journal` or `GuildLeve`, `QuestHandler` reads `AgentQuestJournal.Instance()` (`SelectedQuestId` `0xA0`, `SelectedCompletedQuestId` `0xA8`, `IsDisplayingCompletedQuests` `0x8A`), with fallback across all quest IDs sharing a duplicate English title (such as the 8 `Close to Home` quests) when no selected ID matches the displayed title. `AtkTextNode::SetText` with `TextFlags.WordWrap` mutates `NodeText` by inserting `\r` at every wrapped line break (and `-\r` for soft-hyphenated wraps), so `QuestLookup.NormalizeKey` collapses `\r`/`\n` to spaces (keeping intra-word `-`/`─` joins intact), `QuestScriptTable` retries with `-\r`/`-\n` stripped, and `QuestTextPolicy.TryTranslateMultiLine` splits concatenated blocks on blank lines (`\r\r` / `\n\n`, joining adjacent paragraphs when one `_SEQ_` row contains internal `\n\n` breaks) before single-line fallback. Quest script EXDs load asynchronously off the game thread and bump `QuestLookup.ScriptLoadVersion` so `HandlePreDraw` marks affected addons dirty on completion. Detail swaps keep `maxWrapExtraHeight = 0` so canvas/scrollbar geometry stays unchanged. When hosted by `ContentsFinder` or `RaidFinder`, `QuestHandler` yields immediately and `DutyHandler` owns that `JournalDetail` instance.
- **`JournalAccept` (`AddonJournalAccept`, Used, `PostDraw` restored)**: Typed `QuestTitleText` (`0x238`) and `JournalCanvasText` (`0x2A0`). `AgentJournalAccept` (`AgentId = 188`) exposes `RewardItems` only (no `QuestId`), so the handler resolves the quest from `QuestTitleText` and `EventFramework.EventState1`/`EventState2`.
- **`JournalResult` (`AddonJournalResult`, Used, mandatory `PostDraw` restore)**: Typed `AtkTextNode250` (`0x268`) and `AtkTextNode258` (`0x270`). `AgentJournalResult` (`AgentId = 189`) exposes `RewardItems` only (no `QuestId`). `QuestHandler` restores exact original English bytes on `PostDraw` and never alters reward item text so TextAdvance and Questionable always read English between frames.

Remaining live-probe note: `AtkComponentJournalCanvas` manages multi-paragraph canvas layout internally; keep `maxWrapExtraHeight = 0` (never resize canvas containers) unless a live `NativeTextProbe` check confirms scroll reflow is safe.

### 4.7 Duties & Party Finder family (`DutyHandler`)

Verified against `FFXIVClientStructs 7.58.1.9524` (Used in `Handlers/DutyHandler.cs`):

- **`ContentsFinder` (`AddonContentsFinder`, Used) & hosted `JournalDetail` (`AddonJournalDetail`, Used)**: `ContentsFinder` holds the left-hand duty list (`DutyList`, `AtkComponentTreeList*`, `0x358`), tabs, and queued-duty labels (`SelectedDutyTextNode`). Its right-hand pane (`NodeId = 22`, `496x670`) contains no text nodes of its own; it embeds `JournalDetail` via `AddonControl` (`0x268`, `AtkAddonControl.ChildAddons` / `HostId`). `RaidFinder` (`AddonRaidFinder`, High-end Duty toggle) embeds `JournalDetail` the same way via `AddonControl` (`0x238`). `AgentContentsFinder.Instance()` (`AgentId = 54`) supplies `ContentList`, `SelectedDuty`, `SelectedTab`, `InterfaceSub.SelectedDutyId` (`0x870`), and `InterfaceSub.Description` (`0x10`); `AgentRaidFinder.Instance()` supplies `InterfaceSub.SelectedDutyId` and `InterfaceSub.Description` (`0x38`). `DutyHandler` hooks `JournalDetail` whenever `JournalDetailHost.ResolveOwner` identifies `ContentsFinder` or `RaidFinder` as its host (using `DrawNodeSwapper.IsBoundTo` so simultaneous `Journal` and Duty Finder windows stay isolated), translates `DutyNameTextNode` (`Duties`) and the matched description node inside `JournalCanvasNode` (`DutyDescriptions`, `WrapMultiLine`, `maxWrapExtraHeight = 0`, encoding multi-line Chinese breaks as SeString `NewLine` `02 10 01 03`), normalizes runtime-evaluated `ContentRoulette` daily reset times (`resets at 11 p.m.`), substitutes CN `<SetResetTime><If>` reset-hour placeholders from the live English text, and expands `<If>` gender branches on `ContentFinderConditionTransient` rows `243` and `658`.
- **`ContentsFinderConfirm` (`AddonContentsFinderConfirm`, Used)**: Typed `AtkTextNode228..248` (`0x240..0x260`). Popped duty identity comes from `ContentsFinder.Instance()->QueueInfo.PoppedQueueEntry` (`ContentsId`, `0x7C`) and `QueuedContentRouletteId` (`0x5A`).
- **`ContentsInfo` (plain `AtkUnitBase*`, Used)**: There is no `AddonContentsInfo` or `AgentContentsInfo` struct in ClientStructs. `DutyHandler` walks `DrawNodeSwapper.CollectTextNodes(addon)` dynamically against `DutyLookup` (`ContentsNote`, `ContentFinderCondition`, `ContentRoulette`, `DeepDungeon`).
- **`LookingForGroup` (`AddonLookingForGroup`, Used, mandatory `PostDraw` restore)**: Typed `StandardViewList` (`0x6358`), `CompactViewList` (`0x6360`), and `CategoryButtons`. Scoped strictly to those subtrees and matches ONLY exact single-line `ContentFinderCondition` / `ContentRoulette` titles (and category labels on `CategoryButtons`) so player comments and leader names are never modified. Restores original English on `PostDraw`.
- **`LookingForGroupDetail` (`AddonLookingForGroupDetail`, Used, mandatory `PostDraw` restore)**: Targets ONLY typed `DutyNameTextNode` (`0x300`, resolved via `AgentLookingForGroup.Instance()->LastViewedListing.DutyId` `0x28` with English fallback) and `LocationTextNode` (`0x2F0`). Explicitly NEVER touches `DescriptionTextNode` (`0x318`, player PF comment) or `PartyLeaderTextNode` (`0x2E8`, player leader name). Restores exact original English bytes on `PostDraw` so SimpleTweaks `EchoPartyFinder` always reads English between frames.

### 4.8 Target & Enemy-List HUD (`TargetHudHandler`)

Verified against `FFXIVClientStructs 7.58.1.9524` (Used in `Handlers/TargetHudHandler.cs`):

- **`_TargetInfo`, `_TargetInfoMainTarget`, `_TargetInfoTargetOfTarget`, `_FocusTargetInfo` (plain `AtkUnitBase*`, Used)**: There are no `AddonTargetInfo*` or `AddonFocusTargetInfo` structs in ClientStructs. `TargetHudHandler` reads `ITargetManager.Target`, `Target.TargetObject` (with `Hud2NumberArray.Instance()->TargetOfTargetEntityId` fallback via `IObjectTable.SearchByEntityId`), and `ITargetManager.FocusTarget`, then matches live text nodes dynamically via `DrawNodeSwapper.CollectTextNodes` against `IGameObject.Name` (zero magic ULD node ids) while preserving leading level badges/icons and trailing duplicate-enemy letters (`" A"`..`" Z"`).
- **`_EnemyList` (`AddonEnemyList`, Used)**: Reads active enemy entity ids from `EnemyListNumberArray.Instance()->Enemies[i].EntityId` (skipping `0` and `0xE0000000`, bounded by `AddonEnemyList.MaxEnemyCount = 8`) and resolves each via `IObjectTable.SearchByEntityId`, walking `DrawNodeSwapper.CollectTextNodes(&addon->AtkUnitBase)` so nested enemy row components are discovered cleanly without relying on `EnemyOneComponent` pointer indirection.
- **Plugin safety**: Persistent `PreDraw` swap with `NodeFitMode.FitColumnEllipsis` (no `PostDraw` restore needed because combat/automation plugins read `IGameObject.Name` / `ITargetManager`, which remain untouched English). Always skips `ObjectKind.Pc` (players). Routes `ObjectKind.Companion` (summoned minions) through `TranslationSurface.MinionsAndPets` (`("Companion", BaseId)` via `CollectibleLookup`) while keeping `Companion`/`Pet` EXD pages original for PetRenamer.

### 4.9 Map, Teleport, and Map-Marker Tooltips (`PlaceNameHandler`)

Verified against `FFXIVClientStructs 7.58.1.9524` (Used in `Handlers/PlaceNameHandler.cs`):

- **`TelepotTown` (`AddonTeleportTown`, Used, mandatory `PostDraw` restore)**: Note the live game addon name is `"TelepotTown"` while the ClientStructs type is `AddonTeleportTown`. Reads `AgentTelepotTown.Instance()->Data->Entries` (`AetheryteEntry { AetheryteId, PlaceNameId, PlaceNameId2 }`) for authoritative city and housing aethernet shard identity (`MapLookup.TryResolveTelepotTownEntry`), walks `List` (`AtkComponentTreeList*`, `0x238`), `List2` (`0x268`), `Node12` (`0x288`), and `Node15` (`0x278`), swaps on `PreDraw`, and restores exact original English bytes on `PostDraw` (and skips translating in `Refresh()`) so Lifestream and GatherBuddyReborn always read English between frames.
- **`Teleport` (plain `AtkUnitBase*`, Used, mandatory `PostDraw` restore)**: `FFXIVClientStructs.AddonTeleport` only declares 12 tab radio buttons and omits Dawntrail's 13th tab (`Tural`), shifting `TeleportTreeList` (`0x2A0`) onto `GilCountText`. `PlaceNameHandler` therefore never casts `(AddonTeleport*)` and instead discovers `ComponentType.TreeList` / `ComponentType.List` and `ComponentType.RadioButton` components directly from `addon->UldManager.NodeList` (`AtkUldComponentInfo->ComponentType`), requires `AllocatedItemRendererListLength > 0` before indexing `ItemRendererList` (also enforced in `ShopHandler`), captures its pre-swap English signature before translating, and restores exact original English bytes on `PostDraw`.
- **`AreaMap` (`AddonAreaMap`, Used)**: Uses typed `AreaTextNode` (`0x2C0`), `SubAreaTextNode` (`0x2C8`), `TitleTextNode` (`0x390`), `RegionDropDownList->Checkbox->ButtonTextNode` (`0x2B0`), and `TerritoryDropDownList->Checkbox->ButtonTextNode` (`0x2B8`) with `GrowSingleLine`, `RegionDropDownList->List` and `TerritoryDropDownList->List` rows with `PreserveLayout` + `TextFitter` (`maxWidth >= 80`) so `TextFlags.Ellipsis` is never forced onto reused persistent `AreaMap` nodes, and all floating map-canvas labels (`ComponentMap`, world radio buttons) with `PreserveLayout` (keeping `MultiLine` and center/right alignment without `Ellipsis` or `OverflowHidden`). Explicitly skips `CurrentPositionTextNode` (`0x360`) and `CursorPositionTextNode` (`0x370`), includes both dropdown checkbox nodes, `AgentMap.Instance()->SelectedMapId`/`SelectedTerritoryId`/`SelectedMapMarkerRange`/`SelectedMapSub`, marker counts, dropdown open state, and layer panel visibility in its header signature, and checks a periodic `150 ms` node-text fingerprint to pick up late-populated map markers and open dropdowns. Also applies `PreserveLayout` to `TelepotTown`'s `ComponentMap->OwnerNode` descendants.
- **Map-marker `Tooltip` (`AtkUnitBase*`, Used)**: Shared with `ActionStatusHandler`. Runs only while `AreaMap`, `TelepotTown`, or `Teleport` is visible, translates `PlaceName`/`Aetheryte`/`HousingAethernet`/`Town`/`FishingSpot`/`GatheringPointName`/`Weather` lines while preserving coordinates (`( 12.3 , 14.5 )`, `X:12.3 Y:14.5`), level/rank badges, PUA glyphs, and SeString macros, and yields immediately whenever `MapTextPolicy.IsStatusTooltipText` detects a status tooltip.

### 4.10 Shops & Glamour Crystallize (`ShopHandler`)

Verified against `FFXIVClientStructs 7.58.1.9524` (Used in `Handlers/ShopHandler.cs`):

- **`Shop` (`AddonShop`, `AgentShop`, Used, mandatory `PostDraw` restore)**: Walks `BuyList` (`AtkComponentList*`, `0x238`) and `BuybackList` (`0x240`) item renderers plus root text nodes, pairing item rows with `AgentShop.Instance()` (`ItemReceiveSpan`, `ItemCostSpan`, `ShopName`). Captures its pre-swap English list/agent signature before translating so steady frames stay on `ApplyForDraw` with zero rescan and zero `ResizeNodeForCurrentText`.
- **`InclusionShop` (`AddonInclusionShop`, `AgentInclusionShop`, Used, mandatory `PostDraw` restore)**: Reads `AgentInclusionShop.Instance()->Data` (`Categories[].SubCategories[].Items[]` -> `GiveItemId`, `CostItemId`, and `Category.InclusionShopRowId`) and walks `DrawNodeSwapper.CollectTextNodes(addon)`, gating item rows on `Items` (with `ShowEnglish`) and shop/category labels on `Shops`.
- **`ShopExchangeCurrency` & `ShopExchangeItem` (plain `AtkUnitBase*`, Used, mandatory `PostDraw` restore)**: Neither addon has a ClientStructs struct; `ShopHandler` walks `DrawNodeSwapper.CollectTextNodes(addon)` dynamically against `ShopLookup` (`Item`, `EventItem`, and all 17 shop/category sheets) with pre-swap English text-tree signatures.
- **`MiragePrismPrismBoxCrystallize` (`AddonMiragePrismPrismBoxCrystallize`, `AgentMiragePrismPrismBox`, Used, mandatory `PostDraw` restore)**: Walks `ItemTreeList` (`AtkComponentTreeList*`, `0x238`) paired with `AgentMiragePrismPrismBox.Instance()->Data->CrystallizeItems[]` (`ItemId`). Gates strictly on `Items` (never translates shop labels).
- **HQ `\uE03C`, Collectible `\uE03D`, and plugin safety**: All five addons preserve `\uE03C`, `\uE03D`, and stack/count suffixes (`x99`, `×5`, `(3)`) even under narrow `FitColumnEllipsis` truncation, restore exact original English bytes on `PostDraw`, and never write Chinese during `Refresh()`, keeping ItemVendorLocation, PandorasBox (`DisableKnownGlam`), AutoRetainer, and PennyPincher compatible.

### 4.11 Collectibles & Selective Safe Menus (`CollectibleHandler` & `MenuChromeHandler`)

Verified against `FFXIVClientStructs 7.58.1.9524` (Used in `Handlers/CollectibleHandler.cs` and `Handlers/MenuChromeHandler.cs`):

- **`MinionNoteBook` & `MountNoteBook` (`AgentMinionNoteBook`, `AgentMountNoteBook`, Used)**: Both notebook agents expose `CurrentSelection->Id` (`uint` row id into `Companion` / `Mount`). `CollectibleHandler` uses `CurrentSelection->Id` for authoritative `Companion`/`CompanionTransient` and `Mount`/`MountTransient` detail overrides, and walks `DrawNodeSwapper.CollectTextNodes(addon)` dynamically for list rows, races, skill types, and descriptions (zero magic ULD node ids).
- **`OrnamentNoteBook`, `TitleList`, & `CharacterTitle` (plain `AtkUnitBase*`, Used)**: `TitleList` and `CharacterTitle` have no typed addon structs in ClientStructs; `CollectibleHandler` registers both cleanly (failing open if an addon never opens) and walks `DrawNodeSwapper.CollectTextNodes(addon)` dynamically against `CollectibleLookup` (`Ornament`/`OrnamentTransient` and masculine/feminine `Title` rows, preserving `«...»` / `<...>` brackets).
- **Curated 6-addon menu chrome allowlist (`Character`, `CharacterStatus`, `CharacterClass`, `CharacterRepute`, `ConfigSystem`, `ConfigCharacter`, Used)**: `Character` uses `AddonCharacter.TabIndex` in its rescan signature so tab switches re-scan promptly; `CharacterStatus`, `CharacterClass`, `CharacterRepute`, `ConfigSystem`, and `ConfigCharacter` walk `AtkUnitBase` dynamically via `DrawNodeSwapper`.
- **Editable input and player/FC exclusion safety**: `MenuChromeHandler` skips any `AtkComponentNode` subtree whose `((AtkUldComponentInfo*)component->UldManager.Objects)->ComponentType` is `ComponentType.TextInput` or `ComponentType.NumericInput` (reading the struct field directly with no signature dependency). `Plugin.CurrentMenuExclusions()` reads the local player name, home/current world names, and `InfoProxyFreeCompany.Instance()->NameString` so `MenuChromeTextPolicy` never translates player/FC/world names or numeric stat nodes (`CharacterPanelRefined`).

### 4.12 Display-Side Chat Log (`ChatLogPanelHandler`)

Verified against `FFXIVClientStructs 7.58.1.9524` and `Dalamud.dll` (Used in `Handlers/ChatLogPanelHandler.cs`):

- **`ChatLogPanel_0..3` (`AddonChatLogPanel`, Used)**: All visible lines of a chat tab live in one monolithic SeString `AtkTextNode*` at `AddonChatLogPanel.ChatText` (`0x270`), managed by `AddonChatLogPanel.LogViewer` (`0x280`, exposing `IsSelectingText` at `+0x121`).
- **No `PostDraw` restore & zero chat-pipeline mutation**: Chat-parsing plugins (`ACT`, `Sonar`, `ChatTwo`, `GatherBuddy`, `AutoRetainer`, `PandorasBox`, `TextAdvance`) hook `IChatGui.ChatMessage` / `RaptureLogModule.PrintMessage` rather than `ChatText->NodeText`. `ChatLogPanelHandler` keeps `RaptureLogModule.LogMessageData` and `IChatGui.ChatMessage` 100% English (read-only observers on `IChatGui.LogMessage` and `IChatGui.ChatMessage`), skips while `LogViewer.IsSelectingText` is true, leaves any line containing `MacroCode.Link` (`0x27`) completely untouched so `LogViewer.HandleLinkClick` hit-testing stays aligned, and uses an allocation-free FNV-1a byte hash on `PreDraw` so steady frames perform zero allocations and zero `SetText` calls. Original saved English bytes are restored on hide, close, disable, `NativePage` claim, or dispose through `DrawNodeSwapper.RestoreOriginalTextWithoutRewrap`, which temporarily clears `TextFlags.WordWrap | TextFlags.Ellipsis` during `SetText` so already-wrapped chat lines are not re-wrapped or truncated.

### 4.13 Codex & Notes (`CodexHandler`)

Verified against `ffxiv_dx11.exe` strings and Lumina EXH schemas (Used in `Handlers/CodexHandler.cs`):

- **Supported addons:** `AkatsukiNote` (The Unending Codex), `WeeklyBingo` (Wondrous Tails), `MYCWarResultNotebook` (Bozja Field Record), `VVDNotebook` (Variant Dungeon Survey Record), `MKDLoreBook` (Occult Crescent Field Notes), `QuestRedo` (New Game+), and `RelicNoteBook` (Trials of the Braves).
- **Dynamic node scanning:** Walks `DrawNodeSwapper.CollectTextNodes(addon, includeListRenderers: true, includeNestedListRenderers: true, skipEditableInputs: true)` with zero hardcoded ULD node ids, tracks list/tab/selection changes via `CheckPeriodicFingerprint(..., includeListRenderers: true, includeNestedListRenderers: true)`, keeps `maxWrapExtraHeight: 0` so scrollable panes preserve scrollbar geometry, and restores original English bytes on hide, close, disable, or dispose.
- **Lookup priority:** `CodexLookup` (11 EXD sheets including `MYCWarResultNotebook` raw slots `1`/`2` only, skipping protected slot `0` `NameJP`; pairs conditional Chinese branches with English branches when counts match; unique ellipsis-prefix matching for truncated list titles) -> `DutyLookup.TryResolveDutyNameByEnglish` (for `WeeklyBingo` and `RelicNoteBook`), `MapLookup.TryResolvePlaceNameByEnglish`, and `QuestLookup.TryResolveLeveNameByEnglish` (for `RelicNoteBook`) -> `MenuLookup.TryResolveMenuLabel` (static `Addon` chrome such as window title, tabs, and buttons).

### 4.14 Quick-toggle window anchors (`QuickToggleOverlay`)

Verified against `FFXIVClientStructs 7.58.1.9564` and `Dalamud.dll` (Used in `UI/QuickToggleOverlay.cs`):

- **Single-pass visibility scan:** Walks `RaptureAtkUnitManager.Instance()->DepthLayers` (`0..12`) once per frame on `UiBuilder.Draw` before `WindowSystem.Draw`. Readiness checks `IsReady`, `LoadState == AtkUnitBaseLoadState.FullyLoaded`, `VisibilityState` (`Show` set, `Hide` clear), `Alpha > 0`, and `UiFlagsHideCount == 0`.
- **Bounds and occlusion:** Reads `addon->GetWindowBounds(&bounds)` when `WindowNode != null`, else `addon->GetRootBounds(&bounds)`. Scales bounds from `AtkStage.Instance()->ScreenSize` into viewport-local coordinates (`QuickToggleAnchorLayout.ConvertGameBoundsToViewportLocal`). Higher `DepthLayer` or higher `DrawOrderIndex` on the same layer occludes lower buttons, skipping self, `HostId`, `ParentId`, and `AddonCursor`.
- **Addon-specific guards:** Skips addons with `NumBlockingAddons != 0`, skips `CharacterInspect` while `AgentInspect.Instance()->IsBuddyInspect` is true, skips `ChatLogPanel_1..3` while `((AddonChatLogPanel*)addon)->IsResizing` is true, and limits `JournalDetail` to standalone or `GuildLeve`-hosted instances.
- **Pooled `WindowSystem` pills:** Uses 16 pooled `Window` instances pinned by `addon->Id` with `InhibitAtkCollision = true` and `ForceMainWindow = true`. Because `ForceMainWindow` is true, `Window.Position` takes viewport-local coordinates only; adding `MainViewport.Pos` shifts the button twice. In controller mode, the ImGui pill is mouse-clicked and does not join gamepad D-pad focus.

### 4.15 Available but not used

These exist in the installed assembly and may answer a future need. Check each field before use;
none of them is covered by a test today.

| API | Could be used for | Caution |
| --- | --- | --- |
| `AtkUnitBase.VirtualTable->OnSetup` / `OnRefresh` on any addon | The same pre-layout swap `Talk` uses, for a new addon | The vtable entry is shared by every instance of the addon class |
| `AgentQuestJournal` (`IsAddonReady`, `ShowAddon`, `HideAddon`, `OpenForQuest`, `GetAddonStatus`, `FocusAddon`, `ShowOnMap`) | Knowing whether the journal is up, and which quest it opened | The agent may open a different addon than `JournalDetail` |
| `AgentJournalAccept`, `AgentJournalResult` | The accept/complete windows | Their own fields and callbacks are not mapped yet |
| `AtkComponentJournalCanvas268`, `AtkUldComponentDataJournalCanvas` | Journal text that is drawn in a canvas, not as ordinary child nodes | Unverified; scan the component before writing |
| `IUnlockState` | Reading unlock state through Dalamud instead of `UIState` pointers | The plugin currently reads `UIState.IsChocoboTaxiStandUnlocked` |
| `ISeStringEvaluator` | Running a SeString macro locally | Already used by the selection template path |
| `IClientState`, `IObjectTable` | Current player, target, and object identity | Do not read them per frame if a cached value is enough |
| `AddonJournalDetail.GetTextNodeById` and the other `AtkUnitBase` helpers | Node access once the journal is probed | Node ids are unknown; do not guess one |
| `NpcYellBalloon` members other than `OpenBalloon` | Bubble lifetime and close behavior | The hook covers the line; reading more state needs a live check |
| `AgentItemDetail.ItemId`, `IGameGui.HoveredItem` | The tooltip's item row id directly | The item handler still goes id -> English name -> text; a row-id lookup would skip that |
| `InstanceContentTextClip.TypedData.RowId`, `ResolvedRowId`, `ResolvedBNpcNameRowId`, `DisplayMode` | The `InstanceContentTextData` row and speaker row for battle talk and instanced subtitles | Used (fail-open) via `InstanceContentTextClipTracker` hooking `StaticVirtualTablePointer->Publish` |
| `Character.NameId` | The `BNpcName` row behind a nameplate | `BattleNpc.BaseId` is the model id, not the name id |

## 5. Event framework and Lua text

`TalkEventReader` reads `EventFramework.Instance()` when a line is resolved (Used). Everything here
is optional: if a structure moves, the lookup falls back to text and the English stays.

### 5.1 What is read

| Field | Use |
| --- | --- |
| `framework->Scene`, `SceneGameObjectId`, `SceneData` | The current scene, for the probe and the handler fallback |
| `framework->EventState1`, `EventState2` | The interaction the player is in; each holds an `EventId` and object id |
| `framework->EventHandlerModule.EventHandlerMap` | Every active handler |
| `handler->Info.EventId` | Packed `(content << 16) | entry` |
| `handler->EventGameObject`, `SceneGameObject` | Links a handler to the target the player talked to |
| `handler->Scene` | Fallback filter when no event state is active; `-1` for many handlers |
| `UIState.QuestTodoList.Todo.TrackedQuests` | Quest ids that narrow a shared script line |
| `UIState.IsChocoboTaxiStandUnlocked(id)` | Picks the `_UNLOCK` stand greeting; only read when the line has a stand variant |
| `PlayCutSceneTask.CutscenePath` under `EventSceneModule.TaskManager.Tasks` | The scene number, from the last path segment such as `VoiceMan_06005` |

Handler selection (Used):

1. If the player has a target, use the handler whose `EventGameObject` or `SceneGameObject` is that
   address. This is the only link that survives the event state being cleared when `Talk` opens.
2. Otherwise use handlers whose event id is in `EventState1` or `EventState2`.
3. If neither state holds an id, fall back to `handler->Scene == framework->Scene`.
4. A row is used only when exactly one handler maps to a known sheet row.

### 5.2 Lua handler

Sinophone does not call the game's Lua. It reads the state the Lua event handler leaves behind; the
text map is the only Lua data used. Do not look for a Lua function to call before checking whether
`LuaTexts` or the dump already has the answer.

`LuaEventHandler` is the handler type for Quest, CustomTalk, and GuildLeveAssignment events (Used).
It exposes:

- `LuaKey` — the script name, such as `REGUNI5BASEOMICRON_00760`.
- `LuaTexts` — a map of `(RowId, Key, Value)`, where `Key` is the game's own text key and `Value`
  is the line the client displays.

Rules learned:

- Cast to `LuaEventHandler` **only** for `Quest`, `CustomTalk`, and `GuildLeveAssignment`. Other
  handler kinds do not derive from it and the cast reads past the allocation. Add a content kind
  only after confirming its handler type.
- A Lua key can be reused for another menu line, so the key alone is not identity. Keep the key with
  its live `RowId` and the English line from the dump.
- The live map only exposes lines the script currently holds. When it is empty, the text fallback is
  the only path.
- `LuaTexts.Value` may contain dynamic spans the game marks. `ScriptTextTemplate` builds the
  template; do not compare raw strings.
- Fallback scan: when no active handler has the line, walk every handler in the map and collect keys
  whose text matches. This keeps the script family when the active filter misses the quest. It is
  more expensive, so it runs only when needed.
- **Yield identity (unverified).** `PacketDispatcher.HandleEventYieldPacket` receives the line before
  the addon draws it: `(EventId eventId, short scene, byte yieldId, int* intParams,
  byte intParamCount)`. `LuaTexts` is keyed by the EXD row id, and the yield id should name the
  entry that is on screen. The current code keeps the map key but selects entries by value match, so
  two keys that share one value stay ambiguous. The first fix (issue #249) probes
  `LuaTexts[yieldId]` before any product code. See `coverage-investigation.md` §5.2.

### 5.3 Key grammar in the dumps

| Pattern | Meaning |
| --- | --- |
| `TEXT_<script>_<number>_<SPEAKER>_...` | The name part of the key, such as `..._JULLUS` or `..._GRAHATIA`; a two-part name is matched as a whole, without punctuation |
| `TEXT_VOICEMAN_06005_...` | Cutscene **6005**. The number is the scene, not the task id |
| `..._UNLOCK...` | The chocobo stand variant shown when the stand is locked |
| `TEXT_<script>_...` without a speaker or scene | Must not be used to pick between different lines |

- A cutscene task id is **not** a scene number. `PlayCutSceneTask.Id` would pick the wrong line.
- A path with no number leaves the scene at 0, so a `VOICEMAN` key cannot be narrowed by it.
- A selection dialog can outlive the cutscene task. Every option comes from one scene, so an option
  whose dump key names exactly one scene gives the scene for its siblings.
- A stand greeting is the same English line for a newly unlocked stand and for every later visit.
  Only the stand's own row id and the `_UNLOCK` token separate them.

### 5.4 Content id to sheet row

`TalkEventSurfaces.TryGetRow` (Used):

| `EventHandlerContent` | Sheet | Row id |
| --- | --- | --- |
| `DefaultTalk` | `DefaultTalk` | `EventId.Id` — the packed id, **not** `EntryId` |
| `GuildLeveAssignment` | `GuildleveAssignmentTalk` | `EntryId` |
| `CraftLeveClient` | `CraftLeveTalk` | `EntryId` |
| `GimmickAccessor`, `GimmickRect` | `GimmickTalk` | `EntryId` |
| `GimmickBill` | `GimmickBill` | `EntryId` |
| `GoldSaucerTalk` | `GoldSaucerTalk` | `EntryId` |
| `ChocoboTaxiStand` | none | The stand state is used, not a row |
| `Quest`, `CustomTalk` | script text keys | No direct row |
| `ContentNpc` | `ContentTalk` links | No direct line |

`DefaultTalk` is the trap: its `EntryId` is only the low half of the row id. Use `EventId.Id`.

### 5.5 What was measured about ids (2026-10-29)

These numbers come from a research pass over the CN/TC/EN dumps. They are evidence for choosing
lookup keys, not a promise that a key is reachable at runtime.

- Script keys are `TEXT_<SCRIPT>_<5-digit>_<REST>`. The 5-digit number is the `Quest` row id minus
  65,536. The join `Quest.Id` ↔ dump file name ↔ `Quest` row is total: 5,397 of 5,397 verified.
- Exact-text lookup over the quest dumps is ambiguous for **4.28 %** of lines: 1,453 English strings
  map to more than one Chinese string, covering 9,449 of 220,728 keys. `DefaultTalk` adds only about
  50 ambiguous strings out of 14,283.
- The name segment in a script key matches an `ENpcResident` name for **61.3 %** of keys, and it
  separates the variants for 533 of the 1,453 ambiguous strings. `Talk` already supplies the speaker
  at `AtkValue[1]`, so this path needs no native read.
- `EventHandler.Info.EventId` identifies the **conversation**, not the line. One `DefaultTalk` row
  covers several `Text` slots and the addon exposes no line cursor. Per-line identity needs the yield
  id, which exists only as a parameter of `ProcessEventYield` /
  `PacketDispatcher.HandleEventYieldPacket` (`EventYieldReader` hooks the latter via `HookGuard`
  and fails open to value matching; live verification of quest, `CustomTalk`, and Chocobo `HELP5`
  shapes remains a pre-1.0 smoke check).
- Instanced-content subtitles and battle talk expose a real row id: `InstanceContentTextClip.ResolvedRowId`
  (or `TypedData->RowId`) and `ResolvedBNpcNameRowId` (Used, fail-open via
  `InstanceContentTextClipTracker` hooking `StaticVirtualTablePointer->Publish`), backed by
  `EventFramework.GetContentDirector()->InstanceContentTexts` (Used, fail-open unique normalized match).
- Name rows by object kind: EventNpc `BaseId` is the `ENpcResident` / `ENpcBase` row, EventObj
  `BaseId` is the `EObj` row, but BattleNpc `BaseId` is the **model** id; its name id is
  `Character.NameId` (`BNpcName`).
- Item ids already exist: `IGameGui.HoveredItem`, fed by `AgentItemDetail.ItemId`. The artifact
  stores `Item` rows by id, so a direct row-id lookup is possible instead of name-then-text.
- There is no offline `(questId, scene) -> text key` map. Scene numbers live only in the Lua bytecode
  (`.luab`), so building one is a per-patch decompiler project, not a data-prep step.

## 6. ATK node and value reference

### 6.1 Values

- `AtkValue.Type` must be checked (`IsStringValue`) before reading `String`; the game passes other
  types on some events.
- Read the whole string with `MemoryHelper.ReadSeStringAsString(..., 8192, ...)` and drop macros
  after. Stopping at the first macro cut a line at its italics and lost the line.
- A plain `String` value is caller-owned. For a swap that must be restored, allocate UTF-8 in
  unmanaged memory and keep the pointer alive for several lines (`AllocateValueBuffer`). For a
  deliberate share, `SetManagedString` leaves Chinese for other readers.
- Save the caller's `AtkValue` before changing it and put it back in a `finally`, after the original
  call returns. The game may keep reading values after the line is drawn.

### 6.2 Text nodes

- `AtkUnitBase.GetTextNodeById(id)` is the simple route. `RootNode` and `UldManager.NodeList` cover
  addons that do not expose a typed field.
- `AtkTextNode.NodeText` is a null-terminated SeString. `SetText` writes it;
  `ResizeNodeForCurrentText` fits the node to the new text.
- `GetTextDrawSize(&width, &height, utf8Pointer)` measures with the node's font. The pointer must be
  null-terminated. Use `AtkTextMeasure`.
- `TextFlags.WordWrap` and `TextFlags.Ellipsis` change how the game draws a line. Clear them only
  where the surface draws one line (item tooltip), never on a chat bubble.
- `FontType` selects one of the six game fonts. `node->SetFont(FontType)` exists and is used by the
  dev probe.
- Node ids are per addon. Node 3 in `Talk` is the line; the same id in another addon may be empty or
  another field. Scan before writing.

### 6.3 Measurement and wrapping

- `AtkTextMeasure.Measure` uses the node's own font, so the answer matches the game.
- `CjkLineWrapper` wraps Chinese and keeps closing marks off a line start and opening marks off a
  line end. The game's own wrapping does not apply those rules.
- Leave one glyph of slack when wrapping a box; a line measured to the exact width is the line the
  game breaks again.
- For a selection prompt, compare the joined line against the width and height the game gave the
  English node. Do not assume the node can grow.

## 7. Fonts

- The global client loads 25 files under `common/font/`: 23 `.fdt` font tables and the shared
  `font1.tex` / `font2.tex` atlases. The list is `FontPackFiles.Required`. A pack missing one file
  is refused, because a left-out `.fdt` points into a re-laid-out atlas.
- A Chinese-client pack replaces `chnaxis_*` and `font_chn_*`. The global client never loads those,
  so the pack is detected and refused with a hint to use a global-client pack or the built-in Sinophone CJK font.
- Redirection (Penumbra `ResourceLoader` / `ResourceService` pattern):
  1. Hook `ResourceManager.MemberFunctionPointers.GetResourceSync` and `GetResourceAsync`. When a
     requested `common/font/*` path is in the selected pack **and the request has no segment**
     (`GetResourceParameters.SegmentLength` at `+0x14` is 0), swap both the UTF-8 `path` pointer (to
     an unmanaged null-terminated path that uses forward slashes) and the `hash` (CRC32 of that
     path, ASCII lower case) **before** calling the original function. The path is the string the
     game hashes and checks, so it must be the forward-slash form. That makes `ResourceManager`
     create a `ResourceHandle` keyed to the local file instead of an SqPack-initialized handle.
  2. Hook `ReadSqPack`. When `ResourceHandle->FileName` is one of the selected pack's rooted paths, set
     `FileMode = LoadUnpackedResource`, write the Windows path as UTF-16 into `descriptor->FilePath`
     (`+0x70`) and into a caller-frame `stackalloc char[0x11 + 260 + 1]` buffer at `chars + 0x11`,
     set `descriptor->FileInterface = (byte*)chars + 1` (so `+0x21` lands on an even `char`
     boundary), call `ReadFile`, and put the descriptor's mode, interface pointer and path back.
     The descriptor is `0x278` bytes; `ResourceHandle` is at `0x50`.
     The interface buffer must be the caller's, never a pointer into the descriptor. The game's
     loose-file branch writes the loaded size at `FileInterface + 8`; at `FilePath - 0x21` that
     write lands on `ResourceHandle` at `+0x50`, overwrites its top byte, and the game's completion
     call faults on the corrupted handle. Both redirects use the caller-frame buffer for this.
     A page made this way crashed the file thread three times before the layout changed.
  3. Hook `CheckFileState` and `TextureResourceHandle.OnLoad` for the `.tex` files (Penumbra's
     `RsfService`). See below.
- A local `.tex` does not load through `ReadFile` alone since Dawntrail. `TextureResourceHandle.OnLoad`
  first checks the file's key in the game's resource state file (CRC64: folder CRC32 in the high
  word, file CRC32 in the low word, ASCII lower case, split at the last `/`). A file on disk has no
  entry, so the normal load fails with `LoadState = 0x0D` (`FailureD`, not success: `Success` is
  `0x07`). Answer "absent" for our textures from the `CheckFileState` hook, remember it on the
  thread, and after the failed original `OnLoad` call `LoadTexFileLocal(handle, lod, descriptor,
  unk)` and then `UpdateCategory(handle)`. The LOD is `0` unless `handle->ChangeLod` is set and
  `*(byte*)LodConfig + 0x0E` is `0xFF`, which asks for `2`. If any of these signatures is missing,
  refuse the pack: half a font set draws wrong glyphs.
- Load the plugin before the game reads its fonts. The manifest sets `LoadRequiredState: 2` and
  `LoadSync: true`, the same values Penumbra uses. At the default stage (`0`, draw available) the
  plugin loads about ten seconds after boot, and the client has read its fonts by then.
- Hot-reload: clicking **Apply & reload font** (in **Game font** or the setup wizard) keeps the
  five file/texture hooks installed persistently with an append-only session path/CRC64/pointer
  registry (`FontRedirectRegistry`), swaps the active game-path map atomically, and dispatches
  `AtkModule` vtable slot `43` (`ReloadFonts(false, true)`) lazily via
  `IFramework.RunOnFrameworkThread` once `AtkModule.IsUIReady()` holds and Penumbra is absent.
  Served pack deletions are deferred until `Dispose()`.
- Penumbra coexistence: ask `Penumbra.ResolvePlayerPath`, then `Penumbra.ResolveDefaultPath` over
  IPC. If either resolves a font path to a different file, leave the font to Penumbra. Do not copy
  Penumbra code. The early load can run this check before Penumbra registers its IPC, so it can
  miss; see the note in `docs/architecture.md`.
- Glyph check: `AtkStage.Instance()->AtkFontManager->FontSets[(int)fontType]`, `PickFont(false)`,
  then `GetGlyph(codepoint, font)`. A null glyph is the missing-glyph character. This is a strong
  hint, not proof; a font can hold a glyph the game still refuses to draw. `GlyphProbe` is used by
  the dev Testing section, not by a release build.

## 8. `AtkValue` macros and the English line

- `<Format(IntegerParameter(n),...)/>` and `<Digit(...)/>` draw a number. Replace the **whole tag**
  with the value the English line showed; replacing only the inner expression lets the macro strip
  remove the number.
- `<Time(...)/>` draws nothing. It fills the date and clock registers the row reads through
  `TopLevelParameter(n)`. Fill those from the date and clock the English line shows, then drop the
  tag. Indices: 222 year, 221 month, 220 weekday, 219 day, 218 hour, 217 minute, 216 second,
  215 millisecond.
- The English client writes the date month first. A number above 12 marks the day-first form.
- `<Sheet(Sheet,RowId,Column)/>` names a value from another sheet. The English line is the only
  source for which name was drawn.
- `<EnNoun>` is a name from another sheet and behaves like `Sheet`: treat it as a wildcard.
- The dumps write a sound such as `<squeal>` in angle brackets. Keep those; they are text, not
  macros. A single capitalised word or a slash in angle brackets is still a macro.
- `<Unknown60>0262</Unknown60>` carries binary data, not text. Drop the whole pair.
- `ObjectParameter(1)` is the player name. Resolve it on every lookup, because the name changes with
  the logged-in character. Indices 55 and 56 are other objects and are dropped.
- The English dumps mark italics with one asterisk and bold with two. The game draws that emphasis
  with a SeString macro, so normalization strips the asterisks and a leading `(-Alias-)` prefix.
- A sheet row with an `If` macro gets one key per branch, so the line the game shows matches.
  `PlayerParameter(4)` is the player's gender and is read from `IPlayerState`; every other
  condition shows the first branch.
- A text built at runtime has no source row and stays English. That is a limit, not a bug.

## 9. Dev probes and how to research a new surface

The Testing section's engine half is compiled only for dev builds (`SINOPHONE_TESTING`). Its harness
core lives in `Diagnostics/`, not in ImGui draw code, so the rules are unit tested.

| Probe | What it answers |
| --- | --- |
| `NativeTextProbe` | Scan any addon's text nodes, write a sample, switch font, keep the write sticky on refresh |
| `TalkContextProbe` | Logs `EventFramework` scene, event states, handler ids, Lua keys, and the last event yields; compares `LuaTexts[yieldId]` with the displayed line for `Talk` / `TalkSubtitle` |
| `IdentityProbe` | Selection prompt and battle talk text with raw `TextId`/`SheetType`, `AtkValues`, Addon row candidates, and the content director text rows |
| `GlyphProbe` | Which characters the loaded font has no glyph for |
| `ExdCacheProbe` | Live snapshot of `ResourceManager` `Exd` handle refcounts (`Pinned=0` in live capture), `ExdModule` sheet `HashTable` (`RowCapacity=0`) vs `RingBuffer` (`RowCapacity>0`, pinned `RowWrapper.RefCount`) state, and `AtkFontManager` + `FontRedirectRegistry` state |
| `ExdCacheReloader` | Safely clears unpinned `RingBuffer` sheet caches (`Item`, `DefaultTalk`, `ActionTransient`, `LogMessage`, `NpcYell`, script sheets) |
| `ChatBubbleHarness` | Start a yell bubble through `OpenBalloon`, measure the bubble nodes, check glyphs |

Protocol for a new addon:

1. **Find the addon name.** Open the window and watch `/xldata` or the addon lifecycle log.
2. **Confirm the struct and fields.** Check the installed `FFXIVClientStructs.dll` / XML. Do not
   assume the field names in this file survived a patch.
3. **Scan before writing.** Use `NativeTextProbe` to list text nodes, or add a temporary Debug log
   that walks `RootNode` and `UldManager`. Record the id and the English text in each node.
4. **Find the value path.** If the addon takes `AtkValue`s, log the count, types, and strings on
   setup and refresh. A pre-layout swap is better than a node write when the game sizes the box.
5. **Decide the timing.** Before layout if the game measures the text; after layout only as the
   documented fallback, with a guarded per-frame reapply.
6. **Test the hard cases.** A long Chinese line, a line with a macro, a line with no translation,
   turning the setting off while the window is open, plugin unload, and a second line in the same
   window.
7. **Write the pure rule down.** Sizes, fit rules, and node selection go in a class that unit tests
   can call without the game. The ImGui tab only calls it.
8. **Route the callback through `HookGuard.Run`** (or keep an existing `try/catch`), record misses
   with `FailureTrace`, and add a `PluginLog` debug line at each decision.
9. **Update** `docs/architecture.md`, `docs/translation-workflow.md`,
   `docs/native-mode-checklist.md`, and this file in the same pull request.

## 10. Dead ends and wrong methods

These cost time or caused bugs. Do not retry them.

- **Do not write a text node when the game must measure the line.** The box is already sized for
  the English text; a later node write only resizes the node and the Chinese clips. Use the
  pre-layout value swap.
- **Do not write a nameplate's `NamePlateObject.TextW` / `TextH`.** It cut the sides off a wider
  name and damaged the shared bake atlas. Use `OnNamePlateUpdate`.
- **Do not change a chat bubble text node's width or flags.** The game rewrites the line with hard
  breaks, and later lookups see fragments. Fit the background nodes.
- **Do not restore bubble node sizes on `PostHide`.** The addon hides and shows between lines; each
  restore and rewrite rebuilds the font cache and hitches.
- **Do not write `TalkSubtitle` text nodes.** The band draws the values it measured. Write
  `AtkValue[0]` and restore the caller's value.
- **Do not cast a non-Lua handler to `LuaEventHandler`.** Only Quest, CustomTalk, and
  GuildLeveAssignment derive from it.
- **Do not use `DefaultTalk.EntryId` as the row id.** Use the packed `EventId.Id`.
- **Do not use a cutscene task id as the scene number.** Read it from the path.
- **Do not read game state on every line.** The chocobo stand read is gated on the line having a
  stand variant. A new disambiguation source needs the same gate.
- **Do not read an addon pointer after `PostClose` / `PreFinalize`.** The addon may be freed.
- **Do not measure `GetTextDrawSize` with an unterminated buffer.** The game reads past the text.
- **Do not stop reading an `AtkValue` string at its first macro.** Read the whole SeString, then
  strip.
- **Do not leave a hook without a guard.** A throw inside a callback reaches the game's frame.
- **Do not leave a pointer to freed memory in a value.** Keep the unmanaged buffer for several
  lines. `SetManagedString` is only for the deliberate share path, where the caller frees the value.
- **Do not assume another addon uses the same value indices as `Talk`.** Log the value count and
  types on setup before reading `AtkValue[0]`.
- **Do not treat `AtkValue` text as plain text.** It is a SeString; use
  `ReadSeStringAsString` / `ExtractText`.
- **Do not redirect a font only in `ReadSqPack`.** The handle stays keyed to the SqPack path and
  hash, so the resource has two identities and the loading screen never clears after `ZoneInit`.
  Swap the path and CRC32 hash in `GetResourceSync` / `GetResourceAsync` before the handle exists.
- **Do not expect a `.tex` from disk to load through `ReadFile` alone.** Since Dawntrail the game
  checks the texture's key in its resource state file first; a disk file has no entry, so the load
  ends in `LoadState = 0x0D` (a failure, although the read itself returned 1 and the byte size was
  right). Use `CheckFileState` plus `LoadTexFileLocal` as Penumbra does. Read `LoadState` with
  Penumbra's enum: `0x07` is success, anything above it is a failure.
- **Do not install these hooks at Dalamud's default load stage.** The client reads its fonts in the
  first seconds of boot; the draw-available stage is about ten seconds later. Use
  `LoadRequiredState: 2` and `LoadSync: true`. The UI module does not exist yet at that stage, so
  `BattleTalkHandler` keeps its hook retry on the framework tick.
- **Do not copy a stack span into the 260-char `FilePath` without slicing it.** `Span.CopyTo`
  throws `DestinationTooShort` when the source is longer, and an exception on the file thread takes
  the game down (`E0434352` in `FileThread.Run`). Keep the saved path exactly
  `FontPackFiles.MaxLocalPathLength` and use `path[..260]` on the way back. Every detour around the
  game's file and resource calls must catch its own exceptions.
- **Do not copy the `ModOffset`/`ModSize` span out of `TTMPD.mpd`.** A `.ttmp2` keeps its files in
  an SqPack block container; the manifest points at a file header and its compressed blocks. The
  copy is a chunk of packed data, and the game then has no glyphs: every text draws nothing. Read
  the entry with `Lumina.Data.SqPackStream.ReadFile<FileResource>` and write its `Data`. Verified
  against Penumbra's import of the same pack, 50 of 50 files byte-identical.
- **Do not use a Chinese-client font pack on the global client.** It replaces files the global
  client never loads; use a global-client pack (such as the built-in Sinophone CJK font).
- **Do not add a prompt-specific rule.** Prefer a rule that applies to all text. If only a
  prompt-specific fix works, ask the developer.
- **Do not add a speaker or word-list rule for a shared line that has an id.** Use the event yield
  (`HandleEventYieldPacket` → `LuaTexts[yieldId]`), the LuaTexts map row id, the cutscene sheet row,
  or the Addon row id first. The shared-line PRs from #150 to #246 are the evidence.
- **Do not assume the journal has plain child nodes.** Its text may live in a journal canvas
  component; check before writing.
- **Do not call `ExdModule::ChangeLanguage` mid-world (`GameMain`).** Even though it completes
  synchronously and reloads all `.exd` files, `ExcelModule::ClearBeforeReload` frees old
  `ExcelRow*` allocations that graphics and gameplay subsystems cache in global static tables
  outside `ExcelLanguageEvent` (verified crash: `STATUS_INTEGER_DIVIDE_BY_ZERO` `0xC0000094` in
  `GetRandomInteger` called from `Client::Graphics::Render::Skeleton` via `sub_140200D50` ->
  `0x5E5C60` reading `0.0f` from a freed row). `HashTable`-backed sheets (`Addon`, `Action`,
  `ENpcResident`, `PlaceName`, `Quest`) require a game restart to swap.
- **Do not call `HashTableExcelPageRowResolver.Clear()` alone.** `ExcelSheet::GetRowById` does not
  lazy-load when `[ExcelSheet+0xA8] == 0`, so clearing a `HashTable` sheet leaves lookups
  returning `null`.

## 11. Where the behaviour is documented

- `docs/architecture.md` — file map, data flow, id-first lookup, native mode.
- `docs/translation-workflow.md` — the full lookup order, every fallback, and the per-surface
  workflow.
- `docs/native-mode-checklist.md` — the in-game rows a native surface must pass.
- `docs/testing.md` — the Testing section, the harness, and the failure folder.
- `AGENTS.md` — the project rules that outrank this file.
