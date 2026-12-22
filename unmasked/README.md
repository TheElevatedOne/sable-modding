# Unmasked

![Static Badge](https://img.shields.io/badge/CLAUDE-VIBECODED?style=for-the-badge&logo=claude&label=VIBECODED&labelColor=%23333333&color=%23de7356)

A debug and cheat page for Sable, on the Mods page that [Scarf](../scarf/) adds to the game's settings. For
looking around, testing mods and getting out of a stuck spot. Needs [Picnic](../picnic/) and Scarf.

## What is on the page

| Section | Entries |
|---|---|
| Travel | Fast travel to any map destination, visited or not; save a position and return to it; go to the bike; Unstuck (10 m up) |
| Player | No clip and its speed, endless stamina, movement speed, glide speed, air control, gravity, unlock all abilities, unlock the bike |
| Bike | Bike speed, the game's bike reset, random bike parts |
| Items | Give one item by category and name, give all items, unlock all clothing, unlock all bike parts |
| Quests | Skip the current stage of a quest or finish it. The stage's conversation is played out: its items are given, the ones you hand in are taken, its reward is paid, its doors open. Money is never charged |
| World | Time of day, day length, freeze the time, game speed, open the start gate, unlock all maps, reveal all map icons |
| Debug | The developers' FPS counter, hide the HUD, autosave on / off, save now |
| Overlay | Position, speed, state, time of day and frame rate while playing |

## Achievements

Cheating should not hand out Steam achievements. `BepInEx/config/com.elevated.unmasked.cfg`:

| Section | Key | Default | Meaning |
|---|---|---|---|
| Achievements | `AchievementsOff` | `false` | No achievements at all while the mod is installed |
| Achievements | `OffAfterCheating` | `true` | Achievements stop for the session once a cheat was used |
| Overlay | `ShowOverlay` | `false` | The overlay described above |
| Hotkeys | `NoClip`, `FastForward`, `Overlay`, `HideHud`, `SavePosition`, `ReturnToSavedPosition` | none | Keys for the most used entries |

## Status

Version 0.1.0, unreleased. Checked in the game with scripted runs (31 checks): travel, items, quest skipping,
maps. Not tried by hand yet: riding with a changed bike speed, glide and air control, the hotkeys, Hide the HUD.
A door that stays shut after a skipped quest stage means its world event did not fire; please report the quest.

## Building

Requirements: the .NET SDK (6 or newer), GNU make, and Sable with [BepInEx 6 (IL2CPP, x64)][bepinex] started
once, so that `BepInEx/interop` holds the game's assemblies.

```sh
make build                      # bin/Release/Unmasked.dll
make install                    # build and copy to <game>/BepInEx/plugins/ELEVATED-Unmasked/
make uninstall
make install GAME_DIR="/path/to/Sable"   # default: ~/.local/share/Steam/steamapps/common/Sable
```

[bepinex]: https://builds.bepinex.dev/projects/bepinex_be
