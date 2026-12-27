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
| `Game` | Current state (`CurrentStateName`, `InGameplay`, `InScene` for a conversation or cutscene, `IsReady`) and the events `Ready`, `StateChanged`, `GameplayEntered`, `GameplayExited` |
| `Player` | Sable: `Position`, `MovementState`, `Cameras`, `Can` / `Grant` / `Revoke` an ability, `Teleport` |
| `Bike` | The hoverbike: `Position`, `EngineOn`, `Riding`, `Mount`, `Dismount`, `Summon` to Sable's side, the `Vehicle` itself |
| `Outfit`, `BikeParts` | Every piece of clothing and bike part, found or not: `All`, `Owned`, `Current`, `Wear` / `Fit`, bike `Paint` |
| `World` | `TimeOfDay`, `Day`, `Wind`, `Weather` |
| `Inventory`, `ItemDb` | Money and items by object or by name: `Add`, `Remove`, `Count`, `Has`, `CanAfford`; `ItemDb.Find`, `InCategory`, `DisplayName` |
| `Map` | `Markers` (`AddMarker`, `RemoveMarker`), fast travel `Destinations`, the `Nearest` place and its name |
| `Fishing` | `State`, `Fish`, `Rods`, `NextCatch` decides what bites, `Land` pulls it in |
| `Chums` | Chum eggs: `Nearby`, `Nearest`, `Carried`, `Delivered` |
| `Dialogue` | The conversation going on: `Text`, `Choices`, `Choose`, events `Started`, `Line`, `Ended` |
| `GameEvents` | Plain C# events: `ItemChanged`, `MoneyChanged`, `ClothingFound`, `BikePartFound`, `ChumFound`, `QuestChanged`, `HourPassed`, `FastTravelled`, `PlaceEntered`, `BikeMounted`, `BikeDismounted`, `CutsceneStarted`, `CutsceneEnded` |
| `GameText` | The game's texts and place names by key, in the player's language |
| `Quests` | `Find`, `Stages`, `Preview`, `SkipStage`, `ReachStage`, `Complete`. Skipping a stage plays the stage's conversation in a copy of the story and applies what it does (items, money, world events) |
| `Stats` | The game's named int / float / bool values: `GetInt`, `SetFloat`, `Describe`, ... |
| `Saves` | Slots: `GetSlots`, `Save`, `Load`, `Delete` |
| `Achievements` | `Find`, `IsUnlocked`, `Progress`, `Unlock` |
| `Menus`, `TitleFlow` | Drive the game's menus (`Select`, `Back`, `OpenMap`, `QuitToTitle`, ...) and get from the title screen into a save |
| `Control` | Hold or tap the game's input actions from code: `Press`, `Tap`, `Move`, `Look`, `Drive` |
| `PhotoMode` | `Active`, the photo `Screen`, `Unlimited` camera distance |
| `Events` | Subscribe to and publish any of the game's own messages |
| `Singletons` | `Get<T>()` for the game's singleton assets |
| `Cheats` | One-call helpers for testing: `GiveAllItems`, `UnlockBike`, `OpenStartGate`, `FastTravel`, `Travel`, `TravelToMap`, `UnlockAllMaps`, `SaveToDisk`, ... |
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

The four `Debug` entries are for testing; in Scarf's menu they appear with **Show advanced settings**.

## Status

Version 0.1.0, unreleased. `tests/TestDriver` plays the game from the title screen through a save and back to the title
and checks 82 calls on the way: items, clothing, bike parts, map markers, menus, travelling, riding. All of them pass.
Fishing and `Dialogue` are only read there, not played through.

Quest skipping finds the conversation for 144 of the game's 188 stages; for the others only the stage itself is reached.
When a skipped stage changes something in a place that isn't loaded, the change waits until you get there. A second test
does that with the quest "Glide and Seek".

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
