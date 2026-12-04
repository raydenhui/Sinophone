# Sinophone CJK font pack

This folder builds the font pack the plugin offers as a download. It contains no font data.
English letters, numbers, UI metrics, and FFXIV's Private Use Area icons (`U+E000–U+E0FF`) come
from the local game install's official fonts, while CJK glyphs come from **Source Han Sans**,
which Adobe publishes under the SIL Open Font License 1.1.

## Files

- `SinophoneCJK-SC.json` and `SinophoneCJK-TC.json` are FontEditor presets. They combine the local
  game install's official fonts for Latin, numbers, and UI icons with Source Han Sans for CJK
  glyphs, fit within FFXIV's 6-atlas-texture lobby limit (and 7-texture in-game limit), and map
  all `*_lobby` fonts.
- `Build-FontPack.ps1` opens a preset in Soreepeong's FontEditor and exports a `.ttmp2`.
- `LICENSE-SourceHanSans.txt` is the font license. It must travel with every pack.
- `LICENSE-FontChanger.txt` covers the preset format and the tool that writes the pack.

The presets are derived from the `Extra Scripts - Source Han Sans SC` preset in
[FFXIV-FontChanger](https://github.com/Soreepeong/FFXIV-FontChanger), which is Apache-2.0. The
FontEditor executable is downloaded from that project's release and is not committed here.

## Build

The pack is built locally. No workflow builds it: FontEditor's export is a GUI flow, and a hosted
runner did not drive it reliably. Install FontEditor and the Source Han Sans SC or TC font, then
run:

```powershell
pwsh -File tools/fontpack/Build-FontPack.ps1 `
  -FontEditor XivRes.FontGenerator64.exe `
  -Preset tools/fontpack/SinophoneCJK-SC.json `
  -Output SinophoneCJK-SC.ttmp2
```

Use `SinophoneCJK-TC.json` for the Traditional pack. FontEditor is a Windows program, so run this
on a Windows machine or in a local Windows runtime.

## Check

Check the built pack before publishing. The script reads the pack with the same extractor the
plugin uses and fails when a font table is too small to hold CJK glyphs:

```powershell
pwsh -File scripts/Test-FontPack.ps1 -Path ./SinophoneCJK-SC.ttmp2
```

It needs `DALAMUD_HOME` set to the Dalamud assembly folder, or `-DalamudHome`.

## Publish

Zip the `.ttmp2` with `LICENSE-SourceHanSans.txt` and upload the zip to the `font` release as
`SinophoneCJK-SC.zip` or `SinophoneCJK-TC.zip`. Upload `LICENSE-SourceHanSans.txt` to the same
release as well, because **Download Sinophone CJK font** links to it. Do not rename the font to
`Source` or imply that Adobe endorses the pack. Keep the license in every copy.