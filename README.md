# Sable mods

![Static Badge](https://img.shields.io/badge/CLAUDE-VIBECODED?style=for-the-badge&logo=claude&label=VIBECODED&labelColor=%23333333&color=%23de7356)

Four [BepInEx 6](https://builds.bepinex.dev/projects/bepinex_be) plugins for [Sable](https://store.steampowered.com/app/757310/Sable/)
(Unity 2020.3, IL2CPP), each in its own directory with its own Makefile:

| Mod | What it is | Needs |
|---|---|---|
| [Picnic](picnic/) | Library for other mods: the game's own systems (player, bike, quests, items, saves, menus) behind plain calls | - |
| [Glider](glider/) | Performance: fewer idle scripts, animators and colliders, merged scenery, streaming that stays in its budget | - |
| [Scarf](scarf/) | A **Mods** page in the game's settings where every plugin's options can be changed with the pad | - |
| [Unmasked](unmasked/) | Debug and cheat page: travel, items, quests, time of day, no clip | Picnic, Scarf |

All four are version 0.1.0 and unreleased. `tools/` holds the scripts used to run the game unattended while
developing (probes, input replay, muting).

## Building

Each mod: `make build`, `make install` (see its README). The game has to be installed with BepInEx 6 IL2CPP and
started once before anything compiles.
