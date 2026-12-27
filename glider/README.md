# Glider

![Static Badge](https://img.shields.io/badge/CLAUDE-VIBECODED?style=for-the-badge&logo=claude&label=VIBECODED&labelColor=%23333333&color=%23de7356)

A performance mod for Sable: 330 instead of 96 frames per second on a simulated slow PC, 318 instead of 101 on a fast
one, with the picture and the game unchanged. A faster graphics card barely helps Sable because the game waits for
its main thread, which in every frame goes through thousands of things nobody can see: resting triggers, animations
and cloth of people behind you, trembling rocks a kilometre away, sounds out of earshot. Glider takes that work away.

## Measured

A recorded bike ride of 2 minutes and 3 km, replayed with the same inputs and without VSync in an offscreen copy of
the game:

| | Frames per second | Slowest 1 % of frames | Frames over 16.7 ms, per minute |
|---|---|---|---|
| Slow PC, game alone | 103 | 40 fps | 50 |
| Slow PC, with Glider | **330** | **114 fps** | **3** |
| Fast PC, game alone | 107 | 40 fps | 46 |
| Fast PC, with Glider | **326** | **131 fps** | **2** |
| Fast PC at 3840x2160, game alone | 103 | 38 fps | 64 |
| Fast PC at 3840x2160, with Glider | **227** | **117 fps** | **4** |

"Fast" is a Ryzen 7 5700X with a Radeon RX 6700 XT at 1920x1080. "Slow" is the same computer held to 4 processor
cores, 4 GB of video memory and 1600x900; an old processor also has slower cores, and gets less from both the game and
Glider. Both run Linux with Proton (Direct3D 11 through DXVK). Glider changes what the game and its engine do, not
the graphics driver, so the fixes are the same on Windows and with any graphics card; the numbers are from this one
computer, and Glider has not been measured on Windows.

## What it does

Every fix is one switch in `BepInEx/config/com.elevated.glider.cfg`, or on the **Mods** page of
[Scarf](../scarf/), where it can be changed while playing (switching off `SleepIdlePlayerTriggers` needs a restart).

| Section | Switch | Default | What it does |
|---|---|---|---|
| Animation | `SleepInvisibleAnimators` | on | Pauses the animation of whoever is farther than `AnimatorWakeDistance` (40 m) and off screen or smaller than `AnimatorSmallestSize` (3 pixels) |
| Animation | `SleepUnseenCloth` | on | Stops the cloth simulation of clothes and flags that are unseen or very small on screen (`ClothSmallestSize`, 1.5 % of the picture's height) and farther than `ClothWakeDistance` (40 m) |
| Physics | `SleepDistantMovingColliders` | on | Switches off solid colliders of moving scenery farther than `DistantColliderDistance` (120 m) |
| Physics | `CapPhysicsRate` | **off** | Physics at most `PhysicsMaxRate` (72) times a second instead of once per frame |
| Rendering | `SkipUnseenInstances` | on | No graphics work for kinds of rocks and plants of which none can be in view |
| Rendering | `PauseUnseenParticles` | on | Particle effects out of sight pause and simply go on when they come into view. Left alone, some run on unseen, and others make up for the missed time in one frame of up to 60 ms |
| Rendering | `LimitNpcVisibilityChecks` | on | Checks the outline of hidden people at a steady rate instead of more often the faster the game runs, and rarely while their animation rests |
| Rendering | `RunAheadOfPresent` | on | Lets the main thread start the next frame while the last one is being presented (`RunAheadFrames`, 1). Direct3D 11 only; at most one frame of input delay |
| Rendering | `SmallerShadowMap` | **off** | Halves the resolution of the shadow map `ShadowMapSteps` (1) times. For slow graphics cards: shadow edges get softer |
| Rendering | `SkipTinyThings` | on | Meshes that measure less than 3 pixels on the screen (`TinyPixels`) aren't drawn: birds a kilometre away, far pots and ropes. From a hill above a town that is more than half of everything in view |
| Scripts | `SleepIdlePlayerTriggers` | on | About 3000 triggers that wait for the player no longer run every frame |
| Scripts | `SkipUnseenShaking` | on | Trembling rocks and machines keep still while they are out of sight |
| Scripts | `RestFarTurningRocks` | on | Large rocks and machines that turn slowly stand still while far away and out of sight, and catch up before they come into view |
| Streaming | `FixStreamingBudget` | on | Terrain streaming no longer sizes its share of a frame from an inflated average; `StreamingFrameTimeMs` overrides the value |
| Streaming | `CapStreamingPerFrame` | on | All streaming jobs share `StreamingCapMs` (3 ms) per frame instead of each running a step |
| Streaming | `SkipSceneSearches` | on | Remembers an object that the game searches the whole world for whenever a piece of scenery is loaded |
| Streaming | `SpreadEffectWarmUp` | on | Effects that start as if they had been running for a while, like the smoke over a camp fire, get there over a few frames while they are far away. The engine does it in one frame, 50 ms for a single fire |
| Streaming | `FastPathLoading` | on | The walking paths that come with every piece of terrain load in a quarter of the time: 5 instead of 24 ms on average, 15 instead of 60 for a town. Also fixes a bug: the game numbers these pieces up to 255, about 20 minutes of steady riding, and then loses the walking paths of the whole world. Glider uses the numbers of pieces that are gone again |
| Streaming | `SpreadPathLoading` | on | The walking paths are unpacked and read on another thread, then made in portions of a quarter of a frame (0.5 to 2 ms), instead of all in the frame their file arrives in. Needs `FastPathLoading` |
| Systems | `FastMovedObjectLookup` | on | Replaces the engine function that finds out which objects moved with a faster one ([source](native/hierarchy.c)) |
| Systems | `CollectGarbageLess` | on | Lets more garbage pile up before it is collected (`GarbageLimitMB`, 128), and leaves out the freezes of the game's own clean-ups: 120 to 180 ms now and then on the road, 200 ms after a fast travel |
| Systems | `ReleaseHandlesOnMainThread` | on | Mods hold a handle on every object of the game they touch. The mod loader gives them back on another thread, tens of thousands in a row, and while it does the main thread has to queue for each of its own: a frame of 60 to 200 ms now and then. Glider gives them back itself, up to 1 ms worth per frame |
| Systems | `LimitSoundRangeChecks` | on | Checks which sounds are in range 8 times a second instead of every frame |
| Systems | `LimitMouseChecks` | on | Looks for the menu entry under the mouse ten times a second while the mouse rests, instead of every frame |
| Threads | `LimitJobWorkers` | on | As many worker threads as the processor has use for (`JobWorkerCount`, 0 = choose) |

`CollectGarbageLess`, `FastMovedObjectLookup`, `PauseUnseenParticles`, `RunAheadOfPresent`, `SkipTinyThings` and
`SpreadEffectWarmUp` work on machine code. They check it first and stay off, with a line in the log, if the game ships another version of it.

## Presets and tools

On Scarf's page, or in the config:

- **Glider** (`General` / `Enabled`, on) switches Glider as a whole, while you play: off puts the game back the way
  it runs without Glider, so you can feel the difference, and every fix keeps its own setting. `SleepIdlePlayerTriggers`
  is the one fix that stays until the game is restarted.
- **Preset** sets everything at once: *Default*; *Slow PC*, which also halves the shadow map for weak graphics
  cards, leaves out details below 4 pixels and lets far things rest sooner.
- The rest is shown once **Show advanced settings** is on, on Scarf's own page: the numbers behind the fixes, the
  experimental fixes, and the tools below.
- **Measure the frame rate** plays on for `BenchmarkSeconds` (30) and shows average, 1 % low and the slowest frames;
  **Compare with Glider off** does it twice. Both also have a key (`BenchmarkKey`, `CompareKey`).
- **Overlay** (`ShowOverlay`, `OverlayKey`): frame rate, frame time and Glider's own cost in a corner.
- **Status** tells what every fix is doing right now. The same goes to `BepInEx/LogOutput.log` a minute after the
  game was loaded: include that file with a bug report.

## Status

Version 0.1.0, unreleased. Played on one computer so far (Linux with Proton), not on Windows. Open: how
`CapPhysicsRate` feels on the bike with a pad in hand. What is left of the stutter on the road: the longest frame of
the ride takes 16 to 25 ms, when a piece of scenery leaves at once, at one place with many triggers, and once every
minute or two when the garbage collector finishes a round.
If something is missing or stands still that should not, switch fixes off one by one on Scarf's page to find
which one it is, and report it.

## Building

Requirements: the .NET SDK (6 or newer), GNU make, and Sable with [BepInEx 6 (IL2CPP, x64)][bepinex] started
once, so that `BepInEx/interop` holds the game's assemblies.

```sh
make build                      # bin/Release/Glider.dll
make install                    # build and copy to <game>/BepInEx/plugins/ELEVATED-Glider/
make uninstall
make install GAME_DIR="/path/to/Sable"   # default: ~/.local/share/Steam/steamapps/common/Sable
```

`native/build.sh` rebuilds the machine code that Glider puts into the engine (`native/*.c`: the moved object lookup,
the tiny things filter, and the notes of animators, bodies and effects that arrive) from C (gcc on x86-64 Linux)
after testing it; the result is checked in. `tests/` holds the probe that measures a session, and
[`../tools/`](../tools/) the scripts that run the game unattended for it.

[bepinex]: https://builds.bepinex.dev/projects/bepinex_be
