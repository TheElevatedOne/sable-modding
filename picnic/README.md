# Picnic

![Static Badge](https://img.shields.io/badge/CLAUDE-VIBECODED?style=for-the-badge&logo=claude&label=VIBECODED&labelColor=%23333333&color=%23de7356)

A modding library for Sable: the things that exist only in this game (Sable herself, the bike, quests, items,
saves, menus, the time of day) behind small static classes, so that a plugin does not have to dig through the
IL2CPP assemblies for them. General Unity and BepInEx things are left to Unity and BepInEx.

```csharp
[BepInPlugin("com.example.mymod", "My Mod", "1.0.0")]
[BepInDependency(Picnic.PicnicPlugin.Guid)]
public class MyMod : BasePlugin
{
    public override void Load()
    {
        Picnic.Game.GameplayEntered += () =>
        {
            Log.LogInfo($"Day {Picnic.World.Day}, {Picnic.World.TimeOfDay:0.0} h, Sable at {Picnic.Player.Position}");
            if (Picnic.Inventory.Count("BadlandsMap") == 0) Picnic.Inventory.Add("BadlandsMap");
        };
    }
}
```

Reference `Picnic.dll` from your project (`<Reference Include="Picnic" HintPath="...">`, `Private=false`) and
ship your mod with Picnic as a dependency.

## What is in it

| Class | For |
|---|---|
| `Game` | Current state (`CurrentStateName`, `InGameplay`, `IsReady`) and the events `Ready`, `StateChanged`, `GameplayEntered`, `GameplayExited` |
| `Player` | Sable: `Position`, `MovementState`, `Cameras`, `Can` / `Grant` / `Revoke` an ability, `Teleport` |
| `Bike` | The hoverbike: `Exists`, `Position`, `EngineOn`, `Grounded`, the `Vehicle` itself |
| `World` | `TimeOfDay`, `Day`, `Wind`, `Weather` |
| `Inventory`, `Items` | Money and items by object or by name: `Add`, `Remove`, `Count`, `Has`, `CanAfford`; `Items.Find`, `InCategory`, `DisplayName` |
| `Quests` | `Find`, `Stages`, `Preview`, `SkipStage`, `ReachStage`, `Complete`. Skipping a stage plays the stage's conversation in a copy of the story and applies what it does (items, money, world events) |
| `Stats` | The game's named int / float / bool values: `GetInt`, `SetFloat`, `Describe`, ... |
| `Saves` | Slots: `GetSlots`, `Save`, `Load`, `Delete` |
| `Achievements` | `Find`, `IsUnlocked`, `Progress`, `Unlock` |
| `Menus`, `TitleFlow` | Drive the game's menus (`Select`, `Back`, `OpenMap`, `QuitToTitle`, ...) and get from the title screen into a save |
| `Control` | Hold or tap the game's input actions from code: `Press`, `Tap`, `Move`, `Look`, `Drive` |
| `Events` | Subscribe to and publish the game's own messages |
| `Singletons` | `Get<T>()` for the game's singleton assets |
| `Cheats` | One-call helpers for testing: `GiveAllItems`, `UnlockBike`, `OpenStartGate`, `FastTravel`, `Travel`, `UnlockAllMaps`, `SaveToDisk`, ... |
| `GameSettings` | Re-apply the game's settings |

Hooks are installed the first time the part that needs them is used, so a part nobody calls costs nothing.

## Configuration

`BepInEx/config/com.elevated.picnic.cfg`, created on the first start:

| Section | Key | Default | Meaning |
|---|---|---|---|
| Safety | `BlockSteamAchievements` | `false` | Keeps Steam achievements from unlocking while mods are being tested |
| Debug | `AutoContinueSlot` | `-2` | Go from the title screen straight into a save slot; `-2` is off |
| Debug | `FrameLog` | `false` | Per-frame CSV (position, frame time, scenes), hitches over 25 ms marked |
| Debug | `UnlockExploration` | `false` | On gameplay start: open the start gate, unlock the bike and gliding |
| Debug | `SelfTest` | `false` | Log what each part of the API returns when gameplay starts |

## Status

Version 0.1.0, unreleased. The API has been run in the game through its self-test and through
[Unmasked](../unmasked/), which uses most of it. Not covered yet: fishing, bike customisation beyond the three part
slots, dialogue, map markers. Quest skipping finds the conversation for 144 of the game's 188 stages; world events
of scenes that are not loaded (doors) are queued and fire when their object appears, which has not been seen in
play yet.

## Building

Requirements: the .NET SDK (6 or newer), GNU make, and Sable with [BepInEx 6 (IL2CPP, x64)][bepinex] started
once, so that `BepInEx/interop` holds the game's assemblies.

```sh
make build                      # bin/Release/Picnic.dll
make install                    # build and copy to <game>/BepInEx/plugins/ELEVATED-Picnic/
make uninstall
make install GAME_DIR="/path/to/Sable"   # default: ~/.local/share/Steam/steamapps/common/Sable
```

`make test-install` also installs the test driver in `tests/TestDriver`.

[bepinex]: https://builds.bepinex.dev/projects/bepinex_be
