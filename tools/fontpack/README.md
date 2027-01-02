# Sinophone CJK font pack

This folder builds the font pack the plugin offers as a download. It contains no font data.
English letters, numbers, UI metrics, and FFXIV's Private Use Area icons (`U+E000–U+E0FF`) come
from the local game install's official fonts, while CJK glyphs come from **Source Han Sans**,
which Adobe publishes under the SIL Open Font License 1.1.

## Files

- `SinophoneCJK.json` is a FontEditor preset (using `Source Han Sans TC`, which covers `U+4E00–U+9FFF`,
  CJK Extension A `U+3400–U+4DBF`, CJK Compatibility Ideographs `U+F900–U+FAFF`, and fullwidth
  currency/symbol glyphs `U+FFE0–U+FFE6` across all 18 CJK text faces). It combines the local game
  install's official fonts for Latin, numbers, and UI icons with Source Han Sans for CJK glyphs,
  fits within FFXIV's 6-atlas-texture lobby limit (and 7-texture in-game limit), and maps all
  `*_lobby` fonts.
- `Build-FontPack.ps1` opens the preset in Soreepeong's FontEditor and exports a `.ttmp2`.
- `LICENSE-SourceHanSans.txt` is the font license. It must travel with every pack.
- `LICENSE-FontChanger.txt` covers the preset format and the tool that writes the pack.

The preset is derived from the `Extra Scripts - Source Han Sans SC` preset in
[FFXIV-FontChanger](https://github.com/Soreepeong/FFXIV-FontChanger), which is Apache-2.0. The
FontEditor executable is downloaded from that project's release and is not committed here.

## Build

The pack is built locally. No workflow builds it: FontEditor's export is a GUI flow, and a hosted
runner did not drive it reliably. Install FontEditor and the Source Han Sans TC font, then run:

```powershell
pwsh -File tools/fontpack/Build-FontPack.ps1 `
  -FontEditor XivRes.FontGenerator64.exe `
  -Preset tools/fontpack/SinophoneCJK.json `
  -Output SinophoneCJK.ttmp2
```

FontEditor is a Windows program, so run this on a Windows machine or in a local Windows runtime.

## Check

Check the built pack before publishing. The script reads the pack with the same extractor the
plugin uses, reports whether lobby tables are explicit, aliased, or missing, counts glyphs inside
every text `.fdt` table, and fails when a table is too small, unreadable, or missing sample CJK
characters. After expanding preset codepoint ranges, confirm the rebuilt pack stays within FFXIV's
6-texture lobby and 7-texture in-game atlas limits:

```powershell
pwsh -File scripts/Test-FontPack.ps1 -Path ./SinophoneCJK.ttmp2
```

If `DALAMUD_HOME` is not set, it falls back to the default XIVLauncher Dalamud assembly folder.

## Publish

Zip `SinophoneCJK.ttmp2` with `LICENSE-SourceHanSans.txt` and upload the zip to the `font` release as
`SinophoneCJK.zip`. Upload `LICENSE-SourceHanSans.txt` to the same
release as well, because **Download Sinophone CJK font** links to it. Do not rename the font to
`Source` or imply that Adobe endorses the pack. Keep the license in every copy.