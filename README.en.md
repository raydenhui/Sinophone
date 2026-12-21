# Sinophone

[English](README.en.md) · [简体中文](README.zh-CN.md) · [繁體中文](README.md)

A [Dalamud](https://github.com/goatcorp/Dalamud) Chinese translation plugin for **Final Fantasy XIV (FFXIV / FF14)** that shows the
official Simplified (CN) or Traditional (TC) Chinese localization of the game's text on the global client.

Sinophone organizes 41 components into three categories (10 expandable groups and 6 standalone rows) in the **Components** tab:

- **Story & Dialogue**: story dialogue, cutscene subtitles, battle talk, NPC chat bubbles, selection dialogs, and quests, journal, codex & overworld activities.
- **Names & World**: NPC, enemy, interactable, minion, and collectible names, item tooltips/shops/categories/crafting logs, actions and statuses, and map/place names & voyages — with an optional **Show English** switch to display bilingual names (`中文 (English)`).
- **UI & Systems**: menus & guides, duties & achievements, chat log, social/housing/portraits/Gold Saucer, and other game text.

See the [Component Coverage Reference](docs/component-coverage.md) for the exact game windows, sheets, and **Show English** behavior of every component in every mode.

Each component can use one of three display modes (or pick from 4 quick presets):

- **Full native**: replaces the game's own data pages for the widest coverage and speed. Needs a Chinese game font. Click **Apply game pages** to switch unloaded and lazy-loaded sheets right away; a game restart updates sheets already loaded at startup.
- **Compatible native**: writes Chinese into the game's own windows on draw without modifying game data, so other plugins still read the original text. Needs a Chinese game font.
- **Overlay**: draws Chinese in Sinophone's own windows using a Windows font. Needs no game font setup.

## Install

Sinophone is not in the official Dalamud plugin list. Add it as a custom repository:

1. Open Dalamud settings (`/xlsettings`) and go to **Experimental** → **Custom Plugin Repositories**.
2. Add `https://raw.githubusercontent.com/raydenhui/Sinophone/main/pluginmaster.json` and save.
3. Open the plugin installer (`/xlplugins`), search for **Sinophone**, and install it.

On first load, a setup wizard guides you through:

1. **Settings language** (English, Traditional Chinese, Simplified Chinese, or Japanese).
2. **Live game font check**, with one-click download and live hot-reload of Sinophone's built-in Chinese font pack (no restart needed; or choose Overlay mode without changing game fonts).
3. **Chinese text source**: official Traditional Chinese (TC) or Simplified Chinese (CN), with optional fallback between the two and OpenCC conversion.
4. **Display mode preset**: **Plugin-safe** (default), **Story-focused (Plugin-safe)**, **Full Chinese**, or **Overlay only**.

After setup finishes, Sinophone downloads the official CN/TC game data from [ixion](https://github.com/thewakingsands/ixion) and builds its index in the background. If the download fails, run `/sinophone`, open **Data**, and click **Download / update data**.

## Font setup

Overlay mode does not need this step: it loads a Chinese font from Windows (or a custom `.ttf`/`.ttc`/`.otf` path set in **Appearance**).

Native modes write Chinese directly into the game's own windows. Because FFXIV's global client fonts have no Chinese glyphs, you need a Chinese game font pack.

### Sinophone CJK font pack (recommended)

Sinophone includes a one-click built-in font pack built from [Source Han Sans](https://github.com/adobe-fonts/source-han-sans) (SIL Open Font License). It covers both Traditional and Simplified Chinese across all in-game fonts, including dialogue, window titles, tabs, names, tooltips, and the title screen.

1. Download it during the first-run setup wizard, or run `/sinophone`, open **Game font**, and click **Download Sinophone CJK font**.
2. Click **Apply & reload font** to load it right away — no game restart required.

No mod manager is required. To switch back at any time, select **Use the game's original font** in **Game font** and click **Apply & reload font**.

### Using your own font pack or mod (optional)

If you prefer a different `.ttmp2` Chinese font pack:

- **Built-in loader**: run `/sinophone`, open **Game font**, click **Add a .ttmp2 font pack**, select it, and click **Apply & reload font** (no restart required).
- **Penumbra or TexTools**: if you already use a Chinese font mod through [Penumbra](https://github.com/xivdev/Penumbra) or [TexTools](https://github.com/TexTools/FFXIV_TexTools_UI), keep Sinophone's built-in font set to **Use the game's original font**.

## Compatibility

- **Overlay** and **Compatible native** (**Plugin-safe** and **Story-focused** presets) keep plugin-sensitive game data unchanged so other Dalamud plugins still read the game's original text.
- **Full native** (**Full Chinese** preset) replaces the game's sheet pages directly for full UI and story coverage. Other plugins that read those sheets will see Chinese text.

You can switch presets or set modes per group or per component at any time in `/sinophone` → **Components** (see [Component Coverage Reference](docs/component-coverage.md) for exact per-component coverage and plugin-safety notes). When you change **Full native** page settings, click **Apply game pages** (shown when changes are pending) to apply unloaded and lazy-loaded sheets right away; restart the game to refresh sheets already loaded at startup.

## Game language support

The game client can run in **English, Japanese, German, or French**. Translations are always Chinese (TC or CN).

Sheet text, names, items, subtitles, and script dialogue are matched directly against your live client's data in its active language. A few dynamic selection-dialog values (such as dates or times read from screen text) rely on English or Japanese formats, so those prompts may remain in the original language on German or French clients.

The settings window follows Dalamud's UI language by default and supports English, Traditional Chinese, Simplified Chinese, and Japanese.

## Requirements

- **Final Fantasy XIV** global client on Windows with **XIVLauncher / Dalamud** (API 15)
- Optional: a Chinese game font for native modes (downloadable inside the plugin; see [Font setup](#font-setup))

## Status

Sinophone is ready for everyday use. Because the CN and TC game versions trail the global server's patch schedule, newly added or rewritten lines may stay in the original language until the CN/TC data updates. Settings and cache formats may still change between releases.

If you find an untranslated line, a display issue, or have a feature request, please open an [issue](https://github.com/raydenhui/Sinophone/issues).

## Thanks

Sinophone is built on other people's work. Thank you to:

- [Dalamud](https://github.com/goatcorp/Dalamud) for the plugin framework, addon lifecycle events, and ImGui wrapper.
- [FFXIVClientStructs](https://github.com/aers/FFXIVClientStructs) for the game structures that native mode reads and writes.
- [ImGui](https://github.com/ocornut/imgui) for the overlay and settings UI.
- [ixion](https://github.com/thewakingsands/ixion) for the official CN and TC game data archives.
- [Source Han Sans](https://github.com/adobe-fonts/source-han-sans) for the CJK font used in the Sinophone font pack.
- [OpenCC](https://github.com/BYVoid/OpenCC) for the Simplified and Traditional Chinese conversion tables. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
- [TexTools](https://github.com/TexTools/FFXIV_TexTools_UI) and [Penumbra](https://github.com/xivdev/Penumbra) for optional custom font mod support.
- [FFXIVChnTextPatch-GP](https://github.com/GpointChen/FFXIVChnTextPatch-GP) for the sheet list and reference on which game text to translate.
- [Echoglossian](https://github.com/lokinmodar/Echoglossian), where the idea for this plugin came from.
- [fftrans](https://github.com/raydocs/fftrans) for a second, independent Talk handler that confirmed the same re-apply pattern.

The Chinese text itself comes from the game's own Simplified and Traditional localizations.

## License

Apache-2.0 — see [LICENSE](LICENSE) and [NOTICE](NOTICE).
