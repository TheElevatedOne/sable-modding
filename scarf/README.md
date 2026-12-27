# Scarf

![Static Badge](https://img.shields.io/badge/CLAUDE-VIBECODED?style=for-the-badge&logo=claude&label=VIBECODED&labelColor=%23333333&color=%23de7356)

A **Mods** category in Sable's own settings screen, in the pause menu and on the title screen. Every BepInEx
plugin gets a page there with its config entries as the game's own toggles, sliders and lists, usable with a
gamepad. Mods can add buttons, live values and key bindings to their page.

## For players

Install it and open Settings: Mods is the last category. Changes are written to the plugin's `.cfg` file at
once. Nothing else is needed; plugins that know nothing about Scarf are listed too.

- A page with more than nine settings shows its sections first; Back returns to them.
- **Reset to defaults** at the end of a page puts its settings back to their defaults (press it twice).
- **Search** at the end of the list of mods: type a part of a setting's name or description, press
  <kbd>Enter</kbd>, and the matching settings of all mods are shown on one page.
- Key bindings: select the row, then press the key. <kbd>Esc</kbd> cancels, <kbd>Backspace</kbd> clears it.
- Texts, and the hex code of a colour: select the row and type. <kbd>Enter</kbd> keeps it, <kbd>Esc</kbd> cancels.
- Lists wrap around, in every menu of the game: one more <kbd>Up</kbd> at the top of a list goes to its bottom, one
  more <kbd>Down</kbd> at the bottom to its top. From the first settings category, Mods is one press away. A
  direction that is held down stops at the end.

- Settings that mods mark as advanced (tuning values, status lines, debug tools) stay out of the way until you switch
  **Show advanced settings** on, on the **Scarf** page.

Scarf's own settings are on the **Scarf** page in Mods and in `BepInEx/config/com.elevated.scarf.cfg`, which appears
after the first start:

| Section | Key | Default | What it does |
|---|---|---|---|
| Menus | `WrapAround` | `true` | At the top of a list, Up goes to its bottom; at the bottom, Down goes to its top. For all menus of the game. |
| Menus | `ShowAdvanced` | `false` | Also show the settings mods mark as advanced: tuning values, status and debug tools. |

## For mod authors

Without any code your config entries already appear. To shape the page, depend on Scarf and use `ModSettings`:

```csharp
[BepInDependency(Scarf.ScarfPlugin.Guid)]
public class MyMod : BasePlugin
{
    public override void Load()
    {
        var page = Scarf.ModSettings.For(this);
        page.Summary = "One line shown while the mod is highlighted.";
        page.Button("Cheats", "Give all items", "One of everything.", () => GiveAll());
        page.Toggle("Cheats", "No clip", "Fly through walls.", () => noClip, v => noClip = v);
        page.Range(speedEntry, 0f, 10f, 0.5f).Name(speedEntry, "Speed").Hide(internalEntry);
    }
}
```

| Call | Row |
|---|---|
| `Button(section, label, description, pressed)` | A button |
| `Toggle(section, label, description, get, set)` | On / off |
| `Choice(section, label, description, options, get, set)` | One of a list; `options` is asked again each time the page opens |
| `Slider(section, label, description, min, max, step, get, set, format)` | A value in a range |
| `Stepper(section, label, description, step, get, set, format)` | A value without limits |
| `Info(section, label, description, value)` | A read-only value |
| `Key(section, label, description, get, set)` | A key binding |
| `Text(section, label, description, get, set)` | A text the player types |
| `Color(section, label, description, get, set)` | A colour: opens a page with red, green, blue, opacity and the hex value |
| `Range(entry, min, max, step)`, `Name(entry, label)`, `Hide(entry)`, `NeedsRestart(entry)` | Change how a config entry is shown |
| `Advanced(entries...)`, `AdvancedSection(sections...)` | Only shown while the player has **Show advanced settings** on |
| `Refresh()` | Rebuild the page after its rows changed |

A config entry can be marked without a reference to Scarf: give its `ConfigDescription` a tag object with a bool field
`IsAdvanced = true` (the `ConfigurationManagerAttributes` class of BepInEx mods); `Browsable = false` keeps it out of
the menu.

`ModSettings.PageOpened` is raised when a page is shown. `page.Hidden = true` keeps a mod out of the menu, and
`page.OnePage = true` shows a long page in one piece.

With Scarf as a dependency your `Config.Bind` also takes `Color`, `Vector2`, `Vector3`, `Vector4`, `Quaternion` and
`Rect`, which BepInEx 6 for IL2CPP can't store by itself. They are written as BepInEx 5 writes them.

## Status

Version 0.1.0, unreleased. Scripted runs in the game check 68 things, all of which pass: every kind of row with the
pad, typing and key binding with a real keyboard, a click with the real mouse, search, reset, going back, and the
game's own menu sounds; Mods after the menu was closed and opened again, three times in a row, with
<kbd>Esc</kbd> and with a controller's buttons; wrap-around with a controller's d-pad (single presses, a held
direction, switched off). The page on the title screen is the same one; opening it twice and wrap-around are tested
there.

## Building

Requirements: the .NET SDK (6 or newer), GNU make, and Sable with [BepInEx 6 (IL2CPP, x64)][bepinex] started
once, so that `BepInEx/interop` holds the game's assemblies.

```sh
make build                      # bin/Release/Scarf.dll
make install                    # build and copy to <game>/BepInEx/plugins/ELEVATED-Scarf/
make uninstall
make install GAME_DIR="/path/to/Sable"   # default: ~/.local/share/Steam/steamapps/common/Sable
```

[bepinex]: https://builds.bepinex.dev/projects/bepinex_be
