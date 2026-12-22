# Scarf

![Static Badge](https://img.shields.io/badge/CLAUDE-VIBECODED?style=for-the-badge&logo=claude&label=VIBECODED&labelColor=%23333333&color=%23de7356)

A **Mods** category in Sable's own settings screen, in the pause menu and on the title screen. Every BepInEx
plugin gets a page there with its config entries as the game's own toggles, sliders and lists, usable with a
gamepad. Mods can add buttons, live values and key bindings to their page.

## For players

Install it and open Settings: Mods is the last category. Changes are written to the plugin's `.cfg` file at
once. Nothing else is needed; plugins that know nothing about Scarf are listed too.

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
| `Range(entry, min, max, step)`, `Name(entry, label)`, `Hide(entry)` | Change how a config entry is shown |
| `Refresh()` | Rebuild the page after its rows changed |

`ModSettings.PageOpened` is raised when a page is shown. `page.Hidden = true` keeps a mod out of the menu.

## Status

Version 0.1.0, unreleased. Checked in the game with a scripted run: the page opens from the pause menu and the
title screen, and rows react to the pad. Not tried yet: key binding rows with a real key, mouse clicks on rows
(hover works). Rows have no sound effects.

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
