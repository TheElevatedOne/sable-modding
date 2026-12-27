# Changelog

## 0.1.0 (unreleased)

First version.

- One switch for Glider as a whole, on its page and in the config (`General` / `Enabled`): off puts the game back
  the way it runs without Glider while you play, to feel the difference.
- The page shows the switch, the preset, the comparison and one switch per fix. Status lines, tuning values and tools
  appear with Scarf's "Show advanced settings".

- Animations, cloth, particle effects, trembling and turning scenery, player triggers, sound range checks, visibility
  checks of people and the search for a menu entry under the mouse rest while nobody can see or hear the difference.
- What is smaller than three pixels on the screen isn't drawn, and kinds of rocks and plants that can't be in view cost no
  graphics work.
- Moving scenery far away has no solid colliders.
- Terrain and prefab streaming keeps to a fixed share of every frame, which takes most of the stutter out of riding, and
  no longer searches the whole world for one object with every piece of scenery that arrives.
- The paths people walk on load in a quarter of the time, and over several frames instead of in one.
- Smoke and other effects that start as if they had been running for a while no longer stop the game for up to 50 ms
  when their camp comes into range.
- No more frames of 60 to 200 ms now and then while the mod loader gives back its handles on the game's objects.
- Fixed a bug of the game: after 255 pieces of terrain in one session, about 20 minutes of steady riding, it lost the
  walking paths of the whole world.
- The main thread starts the next frame while the last one is being presented (Direct3D 11).
- The engine finds moved objects with a faster routine.
- Garbage is collected less often and in small steps only: no more freezes of 120 to 200 ms after a fast travel and now
  and then on the road.
- Off by default: a cap for the physics rate and a smaller shadow map.
- Presets, a benchmark that can compare with and without Glider, a frame rate overlay, and a status line for every fix.
- With Scarf installed, everything can be switched while playing.
