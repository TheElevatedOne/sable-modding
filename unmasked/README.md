# Unmasked

![Static Badge](https://img.shields.io/badge/CLAUDE-VIBECODED?style=for-the-badge&logo=claude&label=VIBECODED&labelColor=%23333333&color=%23de7356)

A debug and cheat page for Sable, on the Mods page that [Scarf](../scarf/) adds to the game's settings. For
looking around, testing mods and getting out of a stuck spot. Needs [Picnic](../picnic/) and Scarf.

## What is on the page

| Section | Entries |
|---|---|
| Travel | Fast travel to any map destination, visited or not; travel to a marker on the map; a list of saved positions; go to the bike or the nearest chum egg; Unstuck (10 m up) |
| Player | No clip and its speed, endless stamina, movement speed, glide speed, air control, gravity, unlock all abilities, unlock the bike |
| Bike | Bike speed, bring the bike here, the game's bike reset, random bike parts |
| Looks | Mask, top, trousers, bike front, wings and booster and their paint, found or not |
| Fishing | Easy fishing, what bites next, land the fish |
| Items | Give one item by category and name, give all items, unlock all clothing, unlock all bike parts |
| Quests | Skip the current stage of a quest or finish it. The stage's conversation is played out: its items are given, the ones you hand in are taken, its reward is paid, its doors open. Money is never charged |
| World | Time of day, day length, freeze the time, game speed, open the start gate, unlock all maps, reveal all map icons |
| Camera | Hide the HUD, photo camera without limits |
| Debug (advanced) | The developers' FPS counter, autosave on / off, save now, position |
| Overlay (advanced) | Position, speed, state, time of day and frame rate while playing |

The two advanced sections appear once **Show advanced settings** is on, on Scarf's own page in Mods.

## Achievements

Cheating should not hand out Steam achievements. `BepInEx/config/com.elevated.unmasked.cfg`:

| Section | Key | Default | Meaning |
|---|---|---|---|
| Achievements | `AchievementsOff` | `false` | No achievements at all while the mod is installed |
| Achievements | `OffAfterCheating` | `true` | Achievements stop for the session once a cheat was used |
| Overlay | `ShowOverlay` | `false` | The overlay described above |
| Hotkeys | `NoClip`, `FastForward`, `Overlay`, `HideHud`, `SavePosition`, `ReturnToSavedPosition` | none | Keys for the most used entries |

## Status

Version 0.1.0, unreleased. A scripted run in the game checks 46 things, all of which pass: money, travel, movement and
bike speed while riding, gravity, day length, the hotkeys with real key presses, quest skipping, maps, and that Steam
achievements stay off. The Looks and Fishing sections were only looked at, not tried entry by entry.
If a door stays shut after a skipped quest stage, please report the quest.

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
