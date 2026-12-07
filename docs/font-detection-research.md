# Font detection research

Date: 2026-12-01. Scope: the first-run check that tells a user whether the game can draw Chinese.

## What already exists

`src/Sinophone/Diagnostics/GlyphProbe.cs` reads the game font manager through
`AtkStage.Instance()->AtkFontManager` and calls `GetGlyph` on a font set. It returns the number of
missing characters, or `-1` when the manager cannot be read.

It is compiled in release. Nothing in a release build calls it for an automatic check: the
first-run setup stopped running the probe on 2026-12-02, because a font mod can supply the glyphs
after the game builds its font sets, so a wrong answer turned the native profiles off for a user
who had the font installed. The 0.6.0 setup shows a live native font preview and asks the user to
choose a font path and a preset; it does not override the choice. The Testing section still uses
the probe.

The class uses:

- `FFXIVClientStructs.FFXIV.Component.GUI.AtkStage`
- `AtkFontManager.FontSet.PickFont`
- `FontSet.GetGlyph`
- `FontType`

It does not use a harness type or a testing-only Dalamud service. A release build with
`-p:IncludeTesting=true` already compiles the file with no warnings. Moving it out of the
`SINOPHONE_TESTING` block is therefore technically possible.

## Can it be trusted?

The probe is a strong hint, not proof:

- A font can hold a glyph the game still refuses to draw.
- The game can use a different font set for a surface.
- A font replacement can happen after the probe runs.
- The font manager may not be built yet during an early plugin load.

The probe should run after the UI is ready, on the first-run screen, not during plugin load.

## Sample text

Use both scripts:

```text
這是中文樣本。这是中文样本。
```

The font types that matter are the UI font and the surface font. A first-run check should use
`FontType.Axis` and report the missing characters. A chat bubble or battle-talk check can use the
surface's own font type later.

## Visual confirmation

A real sample must be drawn by the game, not by ImGui. An ImGui window uses the plugin's CJK font;
it does not prove that the game font can draw Chinese. The existing `NativeTextProbe` already writes
Chinese into a chosen addon text node and restores it, so the mechanism is proven in a dev build.

For release first-run, the safest options are:

1. Run `GlyphProbe` and show the result. If it is reliable, no extra sample is needed.
2. If the probe cannot read the font manager, show the sample in a real game addon text node and ask
   the user to confirm.
3. Do not use an ImGui-only sample as proof.

A dedicated sample addon would be cleaner than borrowing a live addon, but creating an addon is a
larger change. The sample can use an existing safe addon or a temporary text node attached to the
plugin's own native window if that is proven safe in game.

## Recommended flow

Not implemented. The first-run setup does not run the check; the user picks the profile and the
window only states that native modes need a Chinese game font. The steps below are kept as the
record of what a check would have to do if it came back.

1. Run the glyph check after login.
2. If the result is `0` missing, mark the font as working.
3. If the result is greater than zero, mark it as missing and name the missing characters.
4. If the result is `-1`, show the native sample and ask the user.
5. If the user cannot confirm, warn and offer Overlay or font setup. Do not silently enable native
   display.
6. Store the result and allow a recheck from settings.

## Remaining work

- Test the release check on a stock font and on a replaced font in game.
- Decide whether the release check can use `AtkStage` before the first addon exists. If not, delay
  the check until the user opens the settings or first-run window.
- Choose the surface for the native sample. Do not use the plugin's ImGui font as proof.
- Record the font type and the missing characters in the log, not only a boolean.
