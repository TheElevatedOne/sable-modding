# Changelog

## 0.1.0 (unreleased)

- Mods category in the game's settings screen (pause menu and title screen), built from the game's own widgets.
- One page per installed plugin, listing its config entries: switches, option lists, sliders, number steppers, key bindings.
- API (`ModSettings.For(plugin)`): buttons, toggles, choices, sliders, steppers, live info rows, names, ranges, hidden entries.
- Long pages show their sections first. Reset puts a page's settings back to their defaults. Changed settings and settings that need a restart are marked.
- Search over the settings of all mods.
- Text and colour rows, and `Config.Bind` for colours, vectors, quaternions and rects.
- Rows play the game's own menu sounds and work with the mouse.
- Advanced settings (tuning values, status, debug tools) are hidden until "Show advanced settings" on Scarf's page is
  switched on. Mods mark them with `Advanced`, `AdvancedSection` or the `IsAdvanced` tag.
- Lists wrap around in all of the game's menus: Up at the top goes to the bottom, Down at the bottom to the top
  (`Menus.WrapAround`, on by default).
