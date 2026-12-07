# Sinophone

[English](README.en.md) · [简体中文](README.zh-CN.md) · [繁體中文](README.md)

A [Dalamud](https://github.com/goatcorp/Dalamud) Chinese translation plugin for **Final Fantasy XIV (FFXIV / FF14)** that shows the
official Simplified (CN) or Traditional (TC) Chinese localization of the game's text on the global client. It covers:

- Story dialogue served directly to the game's own sheet pages, or shown in the overlay or native text.
- Cutscene subtitles above the game's subtitle band, or written into the band itself.
- Battle talk, the large line a boss, dungeon narration, or a duty NPC shows near the top of the
  screen.
- Chat bubbles above NPCs.
- Selection dialogs, such as yes/no, string, and icon prompts.
- Nameplates above NPCs and objects.
- The name in the item tooltip.

Every surface — grouped into **Story & Dialogue**, **Names & World**, and **UI & Systems**
(16 components including **Others** for remaining sheets) — lives in the **Components** section
with 4 quick presets, class-level bulk mode controls (`Full native`, `Compatible native`,
`Overlay`, `Off`), and **Show English** switches for names, items, actions, and map.

The overlay needs no font mod: it draws its own window and loads a Chinese font from Windows. Only
the native modes, which write Chinese into the game's own windows, need one (see
[Font setup](#font-setup)).

## Game language support

The client can run in **English, Japanese, German, or French**. The translation is always Chinese.

Sheet text, names, item names, and cutscene subtitles are matched by the game's own row ids, so
they work in any client language. Script dialogue resolves by id when the game exposes one. When it
does not, the English script dump is still the key, so a Japanese, German, or French client can
miss that line. A few selection-dialog values are read from the line in English or Japanese forms,
so a German or French prompt can also stay as it is.

The settings window is separate. It follows Dalamud's own UI language and carries English,
Simplified Chinese, Traditional Chinese, and Japanese. Change it in the plugin settings if you
want the window in another language.

## Compatibility

Overlay and native-text modes keep the game's sheet data original, so other plugins still read the
game's own text. Native page mode replaces the game's sheet pages; other plugins reading those
sheets see Chinese. Sensitive UI, names, items, actions, and map stay on text or overlay in the
first-release profile. A compatibility profile for script pages is planned after full story
coverage is verified.

## Requirements

- Dalamud API 15 (`Dalamud.NET.SDK/15.0.0`)
- .NET 10 (`net10.0-windows7.0`)
- Optional: a Chinese font for the native modes (see [Font setup](#font-setup))

## Install

Sinophone is not in the official Dalamud plugin list. Add it as a custom repository:

1. Open Dalamud settings (`/xlsettings`) and go to **Experimental** → **Custom Plugin Repositories**.
2. Add `https://raw.githubusercontent.com/raydenhui/Sinophone/main/pluginmaster.json` and save.
3. Open the plugin installer, search for **Sinophone**, and install it.

The first load opens a setup wizard. It asks for a language, a font choice, a Chinese source, and
one of four presets: **Full Chinese**, **Plugin-safe**, **Story only**, or **Overlay only**. The
default is **Plugin-safe**. Every preset needs the official CN/TC game data, so the wizard
downloads it (about 60 MB) and builds the index in the background. If the download fails, run
`/sinophone` and click **Download / update data**.

## Font setup

The overlay does not need this: it loads a Chinese font from Windows (or the font path set in the
plugin settings). This is only for the native modes, which write the translation into the game's
own windows and need the game to draw Chinese itself.

The game's font files have no Chinese glyphs, so replace them with a font pack that covers every
in-game text slot.

### Sinophone CJK pack (recommended)

The plugin can download a pack built from Source Han Sans, a font published under the SIL Open Font
License. Open **Game font** in the settings sidebar and click **Download Sinophone CJK font**. A single unified
pack covers both Simplified and Traditional Chinese, including dialogue, window titles, tabs, names, and
tooltips. The pack is downloaded once into the plugin folder and selected like any other pack;
restart the game to apply it. The license is included with the pack.

### Other font packs (AtmoOmen/FFXIVFonts)

You can also supply your own `.ttmp2` pack through TexTools, Penumbra, or the plugin's built-in
replacement (see below).

Packs from [AtmoOmen/FFXIVFonts](https://github.com/AtmoOmen/FFXIVFonts) have two limits on the
global client:

- Only four folders include a `(Global)` pack (`FangZhengHeiTi Bold`, `Sarasa Mono SC Bold`,
  `SimHei Bold`, `Source Han Sans SC Bold`). The other packs replace the Chinese client's
  `chnaxis_*` and `font_chn_*` files, which the global client never loads, so they leave the game
  font unchanged.
- All four `(Global)` packs are Simplified Chinese only, and they only carry CJK glyphs in
  `axis_*` and the `_lobby` tables. Their in-game decorative tables (`jupiter_*`,
  `miedingermid_*`, `trumpgothic_*`) stay Latin-only, so dialogue and the title screen render
  Chinese while window titles, tabs, and some HUD labels draw the missing-glyph mark (`--`).

To check whether any `.ttmp2` pack covers every text table before installing it, run
`pwsh -File scripts/Test-FontPack.ps1 -Path <pack>.ttmp2`.

### TexTools

1. Install [TexTools](https://github.com/TexTools/FFXIV_TexTools_UI/releases).
2. Import the `.ttmp2` and let it patch the game.

### Penumbra

1. Install [Penumbra](https://github.com/xivdev/Penumbra) and turn it on.
2. Import the same `.ttmp2` and enable it. To apply it without restarting, open Penumbra's
   **Settings** tab, go to **Advanced**, and click **Reload Fonts**.

Penumbra collections are per character. If the pack is enabled but the game still misses glyphs,
check the collection the current character uses.

### Either way

Full native page mode is off until a preset or a surface turns it on. The setup asks whether you can
read Chinese with the current game font, whether to install the built-in pack, or whether to use
the Overlay-only preset. It shows a live font preview but does not run an automatic probe, so the
choice is yours; you can change every surface later in `/sinophone`. Without a font pack or a mod,
compatible native lines show the missing-glyph character instead of Chinese.

### Built-in replacement

The plugin can supply the font itself, with no mod manager. Run `/sinophone`, open
**Game font** in the settings sidebar, click **Add a .ttmp2 font pack**, and pick the `.ttmp2`. The pack is copied
into the plugin folder, so the download can be deleted afterwards. Select the pack in the list (or
**Use the game's original font**) and restart the game to apply it. The plugin ships no font data.
It is off by default: the game's original font is selected until a pack is added.

## Status

Sinophone can now be used normally. Expect bugs and gaps: the CN and TC dumps trail the live game,
so new or rewritten lines can have no translation, and some surfaces still show the game's own
text. The settings and the translation data format may still change between releases.

If a line is not translated, or something looks wrong, open an
[issue](https://github.com/raydenhui/Sinophone/issues). Feature requests are welcome there too.

## Thanks

Sinophone is built on other people's work. Thank you to:

- [Dalamud](https://github.com/goatcorp/Dalamud) for the plugin framework, the addon lifecycle
  events, and the ImGui wrapper.
- [FFXIVClientStructs](https://github.com/aers/FFXIVClientStructs) for the game structures that
  native mode reads and writes.
- [ImGui](https://github.com/ocornut/imgui) for the overlay.
- [ffxiv-datamining-cn](https://github.com/thewakingsands/ffxiv-datamining-cn) and
  [ffxiv-datamining-tc](https://github.com/thewakingsands/ffxiv-datamining-tc) for the Chinese game
  data.
- [xivapi/ffxiv-datamining](https://github.com/xivapi/ffxiv-datamining) for the English CSVs and
  script dumps.
- [OpenCC](https://github.com/BYVoid/OpenCC) for the simplified and traditional conversion tables.
  See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
- [AtmoOmen/FFXIVFonts](https://github.com/AtmoOmen/FFXIVFonts) for the font modpack that lets the
  game draw Chinese.
- [TexTools](https://github.com/TexTools/FFXIV_TexTools_UI) and
  [Penumbra](https://github.com/xivdev/Penumbra) for the ways to install that font modpack.
- [FFXIVChnTextPatch-GP](https://github.com/GpointChen/FFXIVChnTextPatch-GP) for the sheet list and
  the reference for which game text is worth translating.
- [Echoglossian](https://github.com/lokinmodar/Echoglossian), where the idea for this plugin came
  from.
- [fftrans](https://github.com/raydocs/fftrans) for a second, independent Talk handler that
  confirmed the same re-apply pattern.

The Chinese text itself comes from the game's own Simplified and Traditional localizations.

## License

Apache-2.0 — see [LICENSE](LICENSE) and [NOTICE](NOTICE).
