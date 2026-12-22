# Glider

![Static Badge](https://img.shields.io/badge/CLAUDE-VIBECODED?style=for-the-badge&logo=claude&label=VIBECODED&labelColor=%23333333&color=%23de7356)

A performance mod for Sable. The game is limited by its main thread, which is why a faster graphics card barely
changes the frame rate: every frame it runs thousands of idle scripts and animators, steps physics for scenery
nobody is near, issues a draw call per rock, and lets terrain streaming take what is left. Glider removes that
work without changing how the game looks or plays.

## What it does

Each fix is one switch in `BepInEx/config/com.elevated.glider.cfg` (or on the [Scarf](../scarf/) Mods page):

| Section | Switch | Default | What it does |
|---|---|---|---|
| Scripts | `SleepIdlePlayerTriggers` | on | Stops Unity from calling Update on about 3000 idle player triggers every frame; they wake up when the player enters them |
| Animation | `SleepInvisibleAnimators` | on | Pauses Animators that are off screen and farther than `AnimatorWakeDistance` (40 m); the game runs about 1000 every frame |
| Physics | `SleepDistantMovingColliders` | on | Switches off solid colliders of moving scenery farther than `DistantColliderDistance` (120 m) |
| Physics | `CapPhysicsRate` | **off** | Physics at most `PhysicsMaxRate` (72) times a second instead of once per frame. Experimental |
| Streaming | `FixStreamingBudget` | on | Streaming no longer sizes its budget from the (inflated) average frame time; `StreamingFrameTimeMs` overrides the value |
| Streaming | `CapStreamingPerFrame` | on | All terrain and prefab streaming jobs share `StreamingCapMs` (3 ms) per frame instead of each running a step |
| Rendering | `MergeStaticScenery` | on | Merges scenery that never moves into fewer meshes per `MergeCellSize` (48 m) cell, at most 1 ms of work per frame |
| Rendering | `RunAheadOfPresent` | on | Lets the main thread start the next frame while the previous one is being presented (`RunAheadFrames`, 1). Direct3D 11 only |

## Measured

One recorded bike ride, replayed with a virtual gamepad, before and after `CapStreamingPerFrame` on the author's
machine (not the identical route both times):

| | before | after |
|---|---|---|
| Frames over 22 ms while riding | 0.91 % | 0.35 % |
| Frames with a streaming hitch | 0.55 % | 0.07 % |
| 99th percentile frame time | 19.8 ms | 14.8 ms |

## Status

Version 0.1.0, unreleased. Open: how `RunAheadOfPresent` feels with a frame cap or vsync (it can add up to one
frame of input delay), and `CapPhysicsRate` on the bike. If the night sky stays pale, switch
`SleepInvisibleAnimators` off and report it.

## Building

Requirements: the .NET SDK (6 or newer), GNU make, and Sable with [BepInEx 6 (IL2CPP, x64)][bepinex] started
once, so that `BepInEx/interop` holds the game's assemblies.

```sh
make build                      # bin/Release/Glider.dll
make install                    # build and copy to <game>/BepInEx/plugins/ELEVATED-Glider/
make uninstall
make install GAME_DIR="/path/to/Sable"   # default: ~/.local/share/Steam/steamapps/common/Sable
```

`tests/` holds the probe that measures a session (frame times, hitches, what the main thread spent them on).

[bepinex]: https://builds.bepinex.dev/projects/bepinex_be
