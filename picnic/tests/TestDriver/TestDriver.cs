using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Picnic;
using Quadtree.Vehicle;
using UnityEngine;

namespace PicnicTestDriver
{
    // Not shipped. Continues the latest save from the title screen, exercises Picnic's API, opens and closes the
    // pause menu, takes screenshots into BepInEx/picnictest/, quits to the title screen without saving and quits
    // the game. Results: BepInEx/picnictest/results.txt
    //
    // Also runs every cheat. Those change the loaded save, so back up the save files first and restore them after;
    // the driver never saves, autosave is off and it refuses to run the cheats unless [Safety]
    // BlockSteamAchievements is on (nothing may reach the Steam account).
    [BepInPlugin("com.elevated.picnic.testdriver", "PicnicTestDriver", "0.1.0")]
    [BepInDependency(PicnicPlugin.Guid)]
    public sealed class TestDriverPlugin : BasePlugin
    {
        public override void Load() => AddComponent<TestDriver>();
    }

    // Thin MonoBehaviour: Il2Cpp-injected classes can't have methods taking delegates, so the logic lives in Runner.
    internal sealed class TestDriver : MonoBehaviour
    {
        public TestDriver(IntPtr ptr) : base(ptr) { }

        private void Start() => Runner.Instance.Start();
        private void Update() => Runner.Instance.Update();
    }

    internal sealed partial class Runner
    {
        internal static readonly Runner Instance = new Runner();

        private static readonly string OutDir = Path.Combine(Paths.BepInExRootPath, "picnictest");
        private readonly List<string> results = new List<string>();
        private readonly Queue<(string name, float wait, Func<bool> step)> steps = new Queue<(string, float, Func<bool>)>();
        private float nextStepAt;
        private float stepStarted = -1;
        private bool started, finished;
        private int passed, failed;

        internal void Start()
        {
            // Unity pauses an unfocused game; the driver has to keep running in the background.
            Application.runInBackground = true;
            Directory.CreateDirectory(OutDir);
            foreach (var f in Directory.GetFiles(OutDir)) File.Delete(f);
            Note("PicnicTestDriver started");
        }

        internal void Update()
        {
            if (finished) return;
            if (!started)
            {
                if (Game.CurrentStateName != "TitleScreenState") return;
                started = true;
                Plan();
                nextStepAt = Time.realtimeSinceStartup + 3f;
            }
            if (steps.Count == 0 || Time.realtimeSinceStartup < nextStepAt) return;

            var (name, wait, step) = steps.Peek();
            if (stepStarted < 0) stepStarted = Time.realtimeSinceStartup;
            bool done;
            try { done = step(); }
            catch (Exception e) { Fail(name, e.GetType().Name + ": " + e.Message); done = true; }
            if (!done)
            {
                if (Time.realtimeSinceStartup - stepStarted > 120f) { Fail(name, "timed out"); done = true; }
                else return;
            }
            steps.Dequeue();
            stepStarted = -1;
            nextStepAt = Time.realtimeSinceStartup + wait;
        }

        private void Plan()
        {
            Do("title: state", 0, () => { Check("state is title", Game.CurrentStateName == "TitleScreenState", Game.CurrentStateName); return true; });
            Do("title: press start", 4, () => { started0 = lastPress = Time.realtimeSinceStartup; Check("Menus.PressStart", Menus.PressStart(), ""); return true; });
            Do("screenshot title menu", 1, () => Shot("0-title-menu"));
            Do("wait for slots", 0, () =>
            {
                // "Press any button" only reacts once the title has finished animating in: press again every 5 s.
                if (Saves.GetSlots().Any(x => x.Used) || Time.realtimeSinceStartup - started0 > 90f) return true;
                if (Time.realtimeSinceStartup - lastPress > 8f)
                {
                    lastPress = Time.realtimeSinceStartup;
                    pressCount++;
                    var input = SableGameManager.MenuInput;
                    var action = input?.Actions?.AnyKeyAction;
                    int route = pressCount % 3;
                    int listeners = input?.broadcastAction?.GetInvocationList()?.Length ?? -1;
                    Note($"  press #{pressCount} route={(route == 1 ? "broadcast" : route == 2 ? "TitleScreenState.OnInputBroadcast" : "UiController.OnInputBroadcast")} listeners={listeners} slotsUsed={Saves.GetSlots().Count(x => x.Used)}");
                    if (action != null)
                    {
                        action.CommitWithState(true, InControl.InputManager.CurrentTick, Time.unscaledDeltaTime);
                        if (route == 1) input.broadcastAction?.Invoke(action);
                        else if (route == 2) Game.CurrentState?.TryCast<Core.GameManagerStates.TitleScreenState>()?.OnInputBroadcast(action);
                        else Menus.Controller?.OnInputBroadcast(action);
                    }
                }
                return false;
            });
            Do("title: presses", 0, () => { Note($"  PressStart sent {pressCount + 1} times"); return true; });
            Do("title: slots", 3, () =>
            {
                var slots = Saves.GetSlots();
                Check("save slots loaded", slots.Any(x => x.Used), $"{slots.Count(x => x.Used)} used of {slots.Length}");
                foreach (var x in slots) Note("  " + x);
                return true;
            });
            Do("title: select continue", 0, () => { Check("Menus.Send(Select) on Continue", Menus.Send(Menus.Button.Select), ""); titleLeftAt = Time.realtimeSinceStartup; return true; });
            Do("wait for load (menu)", 0, () => Game.CurrentStateName != "TitleScreenState" || Time.realtimeSinceStartup - titleLeftAt > 10f);
            Do("fallback: load message", 0, () =>
            {
                bool viaMenu = Game.CurrentStateName != "TitleScreenState";
                Check("loading started via title menu", viaMenu, Game.CurrentStateName);
                if (!viaMenu && Saves.MostRecentSlot >= 0) Check("Saves.Load (fallback)", Saves.Load(Saves.MostRecentSlot), $"slot {Saves.MostRecentSlot}");
                if (!viaMenu && Saves.MostRecentSlot < 0) { Note("no save to load: skipping to the end"); SkipUntil("finish"); }
                return true;
            });
            Do("wait for gameplay", 5, () => Game.InGameplay && Player.Exists);
            Do("screenshot gameplay", 1, () => Shot("1-gameplay"));

            Do("autosave off", 0, () => { Cheats.AutoSaveEnabled = false; Check("autosave off", !Cheats.AutoSaveEnabled, ""); return true; });
            Do("player", 0, () =>
            {
                Check("player exists", Player.Exists, $"pos={Player.Position} state={Player.MovementState}");
                Check("abilities", Player.Abilities != 0, Player.Abilities.ToString());
                Check("stamina rates", Player.StaminaRechargeRate > 0, $"recharge={Player.StaminaRechargeRate} sprint={Player.SprintStaminaRate}");
                return true;
            });
            Do("bike", 0, () => { Check("bike exists", Bike.Exists, $"pos={Bike.Position} engine={Bike.EngineOn}"); return true; });
            Do("world", 0, () => { Check("time of day", World.TimeOfDay >= 0, $"time={World.TimeOfDay:0.00} day={World.Day} cycle={Cheats.DayNightCycleRunning}"); return true; });
            Do("stats", 0, () =>
            {
                var names = Stats.Names.ToList();
                Check("stats found", names.Count > 0, $"{names.Count} values");
                foreach (var n in names.OrderBy(n => n)) Note($"  stat {n} [{Stats.TypeOf(n)}] = {Stats.Describe(n)}");
                return true;
            });
            Do("items", 0, () =>
            {
                var all = ItemDb.All.ToList();
                Check("item database", all.Count > 0, $"{all.Count} items");
                foreach (Category c in Enum.GetValues(typeof(Category))) Note($"  {c}: {ItemDb.InCategory(c).Count()}");
                var first = all.FirstOrDefault();
                Check("find by name", first != null && ItemDb.Find(ItemDb.NameOf(first)) != null, ItemDb.NameOf(first) + " / " + ItemDb.DisplayName(first));
                return true;
            });
            Do("inventory", 0, () =>
            {
                Check("inventory", Inventory.Instance != null, $"money={Inventory.Money} slots={Inventory.Slots.Count()}");
                foreach (var s in Inventory.Slots) Note($"  slot {s.GetIl2CppType().Name}");
                return true;
            });
            Do("money set and restore", 0, () =>
            {
                var spent = Inventory.Instance.moneySpentCounter;
                int spentBefore = spent != null ? spent.Value : 0;
                int before = Inventory.Money;
                Inventory.Money = before + 25;
                bool up = Inventory.Money == before + 25;
                Inventory.Money = before;
                if (spent != null) spent.Value = spentBefore;
                Check("money setter", up && Inventory.Money == before, $"{before} -> {before + 25} -> {Inventory.Money}");
                return true;
            });
            Do("quests", 0, () => { Check("quests", Quests.All.Any(), $"all={Quests.All.Count()} completed={Quests.Completed} tracked={Quests.TrackedQuestName}"); return true; });
            Do("achievements", 0, () =>
            {
                var all = Achievements.All.ToList();
                Check("achievements", all.Count > 0, $"{all.Count} total, {all.Count(Achievements.IsUnlocked)} unlocked");
                foreach (var a in all) Note($"  ach {a.ID} type={a.AchievementType} unlocked={Achievements.IsUnlocked(a)} progress={Achievements.Progress(a):0.00}");
                return true;
            });
            Do("settings", 0, () => { Check("settings", GameSettings.Manager != null, $"fps={GameSettings.Framerate} draw={GameSettings.DrawDistance} shadows={GameSettings.ShadowQuality} music={GameSettings.MusicVolume:0.00}"); return true; });
            Do("cheat lists", 0, () =>
            {
                Check("fast travel list", true, string.Join(", ", Cheats.FastTravelDestinations));
                Check("bike parts lists", true, $"fronts={Cheats.BikeFronts.Count()} wings={Cheats.BikeWings.Count()} boosters={Cheats.BikeBoosters.Count()}");
                return true;
            });
            Do("time scale", 0, () => { Cheats.TimeScale = 2f; bool ok = Mathf.Approximately(Time.timeScale, 2f); Cheats.TimeScale = 1f; Check("time scale", ok && Mathf.Approximately(Time.timeScale, 1f), ""); return true; });
            Do("noclip on", 1, () => { Cheats.NoClip = true; Check("noclip on", Cheats.NoClip, ""); return true; });
            Do("noclip off", 1, () => { Cheats.NoClip = false; Check("noclip off", !Cheats.NoClip, ""); return true; });
            Do("message bus", 0, () => { Check("subscribe", Events.Subscribe<Messages.Gameplay.StartOfNewHour>(OnHour), ""); return true; });

            Do("cheats: safety", 0, () =>
            {
                bool safe = Achievements.SteamBlockActive || !Achievements.SteamRunning;
                Check("steam achievements blocked", safe, $"Steam running: {Achievements.SteamRunning}");
                if (!safe) { Note("Steam block is off: skipping cheats"); SkipUntil("open pause menu"); }
                return true;
            });
            Do("cheat: stat set/restore", 0, () =>
            {
                var name = Stats.Names.FirstOrDefault(n => Stats.TypeOf(n) == "Int");
                if (name == null) { Check("int stat", false, "none"); return true; }
                int before = Stats.GetInt(name);
                Stats.SetInt(name, before + 7);
                bool ok = Stats.GetInt(name) == before + 7;
                Stats.SetInt(name, before);
                Check("Stats.SetInt", ok && Stats.GetInt(name) == before, $"{name}: {before} -> {before + 7} -> {Stats.GetInt(name)}");
                return true;
            });
            Do("cheat: abilities", 0, () =>
            {
                var before = Player.Abilities;
                Player.Revoke(CharacterCapabilities.Jump);
                bool revoked = !Player.Abilities.HasFlag(CharacterCapabilities.Jump);
                Player.Abilities = before;
                Check("revoke/restore ability", revoked && Player.Abilities == before, before.ToString());
                Check("Cheats.UnlockAllAbilities", Cheats.UnlockAllAbilities(), Player.Abilities.ToString());
                return true;
            });
            Do("cheat: give/remove item", 0, () =>
            {
                var item = ItemDb.InCategory(Category.General).FirstOrDefault();
                if (item == null) { Check("general item", false, "none"); return true; }
                int before = Inventory.Count(item);
                Inventory.Add(item, 2);
                int after = Inventory.Count(item);
                Inventory.Remove(item, 2);
                Check("Inventory.Add/Remove", after == before + 2 && Inventory.Count(item) == before, $"{ItemDb.NameOf(item)}: {before} -> {after} -> {Inventory.Count(item)}");
                return true;
            });
            Do("cheat: all items", 1, () =>
            {
                int before = Inventory.Slots.Count();
                Check("Cheats.GiveAllItems", Cheats.GiveAllItems(), "");
                Note($"  inventory slots {before} -> {Inventory.Slots.Count()}");
                return true;
            });
            Do("cheat: clothing/bike/map", 1, () =>
            {
                Check("Cheats.UnlockAllClothing", Cheats.UnlockAllClothing(), "");
                Check("Cheats.UnlockAllBikeParts", Cheats.UnlockAllBikeParts(), "");
                Check("Cheats.UnlockAllMapIcons", Cheats.UnlockAllMapIcons(), "");
                return true;
            });
            Do("cheat: money", 0, () => { int m = Cheats.Money; Cheats.Money = 99999; Check("Cheats.Money", Cheats.Money == 99999, $"{m} -> {Cheats.Money}"); return true; });
            Do("cheat: stamina", 0, () =>
            {
                Cheats.InfiniteStamina = true;
                bool on = Cheats.InfiniteStamina && Player.SprintStaminaRate == 0f;
                Cheats.InfiniteStamina = false;
                Check("Cheats.InfiniteStamina", on && Player.SprintStaminaRate > 0f, $"sprint rate back to {Player.SprintStaminaRate}");
                return true;
            });
            Do("cheat: time of day", 1, () =>
            {
                Cheats.DayNightCycleRunning = false;
                Cheats.TimeOfDay = 20.5f;
                return true;
            });
            Do("screenshot night", 1, () => Shot("4-time-20h30"));
            Do("cheat: time check", 0, () =>
            {
                Check("Cheats.TimeOfDay", Mathf.Abs(Cheats.TimeOfDay - 20.5f) < 0.2f, $"{Cheats.TimeOfDay:0.00}");
                Cheats.TimeOfDay = 13f;
                Cheats.DayNightCycleRunning = true;
                Check("Cheats.DayNightCycleRunning", Cheats.DayNightCycleRunning, "");
                return true;
            });
            Do("cheat: hud off", 1, () => { Menus.HudVisible = false; return true; });
            Do("screenshot no hud", 1, () => Shot("5-hud-hidden"));
            Do("cheat: hud on", 1, () => { Menus.HudVisible = true; Check("Menus.HudVisible", Menus.HudVisible, ""); return true; });
            Do("cheat: random bike", 2, () => { Check("Cheats.RandomBike", Cheats.RandomBike(), ""); return true; });
            Do("screenshot bike", 1, () => Shot("6-random-bike"));
            Do("cheat: teleport", 1, () =>
            {
                var p = Player.Position;
                Player.Teleport(p + new Vector3(3f, 2f, 0f));
                Check("Player.Teleport", Vector3.Distance(Player.Position, p) > 2f, $"{p} -> {Player.Position}");
                return true;
            });
            Do("cheat: fast travel", 0, () =>
            {
                fastTravelFrom = Player.Position;
                var all = Cheats.FastTravelDestinations.ToList();
                var dest = all.Contains("WindTower") ? "WindTower" : all.FirstOrDefault();
                Check("Cheats.FastTravel", dest != null && Cheats.FastTravel(dest), dest ?? "no destinations");
                return true;
            });
            Do("wait for fast travel", 0, () => Game.InGameplay && Player.Exists && Vector3.Distance(Player.Position, fastTravelFrom) > 50f);
            Do("fast travel: settle", 0, () =>
            {
                // Wait until Sable is grounded and has stopped moving (the routine streams the world in first).
                if (Player.MovementState != "GroundedState" || Vector3.Distance(Player.Position, arrivedAt) > 0.5f)
                {
                    arrivedAt = Player.Position;
                    return false;
                }
                Check("standing after fast travel", true, $"at {Player.Position}");
                return true;
            });
            Do("screenshot fast travel", 1, () => Shot("7-fast-travel"));
            Do("cheat: noclip", 1, () => { Cheats.NoClip = true; return true; });
            Do("cheat: noclip off", 1, () => { Check("Cheats.NoClip", Cheats.NoClip, ""); Cheats.NoClip = false; return true; });
            Do("cheats: steam calls", 0, () => { Note($"  Steam achievement/stat calls blocked so far: {Achievements.BlockedSteamCalls}"); return true; });

            // Places, looks, fishing, eggs, conversations and the plain events.
            Do("game events: listen", 0, () =>
            {
                GameEvents.ItemChanged += (item, before, now) => { itemEvents++; Note($"  event ItemChanged {ItemDb.NameOf(item)} {before} -> {now}"); };
                GameEvents.MoneyChanged += (held, by) => { moneyEvents++; Note($"  event MoneyChanged {held} ({by})"); };
                GameEvents.QuestChanged += r => Note($"  event QuestChanged {r?.Name} {r?.Status}");
                GameEvents.HourPassed += () => { hourEvents++; Note($"  event HourPassed at {World.TimeOfDay:0.00}"); };
                GameEvents.FastTravelled += d => { travelEvents++; Note($"  event FastTravelled {Map.NameOf(d)}"); };
                GameEvents.PlaceEntered += n => Note($"  event PlaceEntered {n}");
                GameEvents.BikeMounted += () => mounted++; GameEvents.BikeDismounted += () => dismounted++;
                GameEvents.CutsceneStarted += () => Note("  event CutsceneStarted"); GameEvents.CutsceneEnded += () => Note("  event CutsceneEnded");
                Dialogue.Started += s => Note("  event Dialogue.Started " + s?.name); Dialogue.Line += l => Note("  event Dialogue.Line " + l); Dialogue.Ended += s => Note("  event Dialogue.Ended");
                return true;
            });
            Do("game events: cause some", 1, () =>
            {
                // (The cheats above gave one of everything.)
                var item = ItemDb.All.First(i => ItemDb.NameOf(i) != null && Inventory.Count(i) > 0);
                Inventory.Remove(item, 1); Inventory.Add(item, 1); Cheats.Money = Cheats.Money + 5; Cheats.TimeOfDay = 11.98f;
                return true;
            });
            Do("game events: heard", 0, () => { Check("item events", itemEvents >= 1, itemEvents + ""); Check("money event", moneyEvents >= 1, moneyEvents + ""); return true; });
            Do("map", 0, () =>
            {
                int before = Map.Markers.Count(), free = Map.FreeMarkers;
                var at = Player.Position + new Vector3(500f, 0f, 200f);
                var m = Map.AddMarker(at);
                Check("Map.AddMarker", m != null && Map.Markers.Count() == before + 1, $"{before} markers, {free} free, new one at {m?.MapLocation}");
                Check("marker is where it was asked for", m != null && (m.MapLocation - Map.ToMap(at)).magnitude < 1f, "");
                Map.RemoveMarker(m);
                Check("Map.RemoveMarker", Map.Markers.Count() == before, "");
                Check("Map.Destinations", Map.Destinations.Count() > 10, Map.Destinations.Count() + " places, nearest: " + Map.NameOf(Map.Nearest(Player.Position)));
                Check("names of places", Map.Destinations.Any(d => GameText.Place(d.LocationNameKey) != null), string.Join(", ", Map.Destinations.Select(Map.NameOf).Distinct().Take(8)));
                return true;
            });
            foreach (var slot in new[] { ClothingPartType.Head, ClothingPartType.Body, ClothingPartType.Legs })
            {
                var part = slot; ClothingItem worn = null, other = null;
                Do("outfit " + part, 1.5f, () =>
                {
                    worn = Outfit.Current(part);
                    other = Outfit.All(part).FirstOrDefault(c => worn == null || c.Pointer != worn.Pointer);
                    Note($"  {part}: {Outfit.All(part).Count()} there are, {Outfit.Owned(part).Count()} owned, wearing '{Outfit.NameOf(worn)}'");
                    Check($"Outfit.Wear {part}", Outfit.Wear(other), Outfit.NameOf(other));
                    return true;
                });
                Do("outfit check " + part, 0.5f, () =>
                {
                    Check($"wearing it: {part}", Outfit.Current(part)?.Pointer == other?.Pointer, Outfit.NameOf(Outfit.Current(part)));
                    if (part == ClothingPartType.Legs) Shot("8-outfit");
                    return true;
                });
                Do("outfit back " + part, 1, () => { if (worn != null) Check($"back to the old {part}", Outfit.Wear(worn) && Outfit.Current(part)?.Pointer == worn.Pointer, ""); else Outfit.Remove(part); return true; });
            }
            VehiclePart fitted = null, spare = null;
            Do("bike parts", 1.5f, () =>
            {
                fitted = BikeParts.Current(VehiclePartType.Front);
                spare = BikeParts.All(VehiclePartType.Front).FirstOrDefault(p => fitted == null || p.Pointer != fitted.Pointer);
                Note($"  fronts: {BikeParts.All(VehiclePartType.Front).Count()} there are, fitted '{BikeParts.NameOf(fitted)}'; {BikeParts.Paints.Count()} paints");
                Check("BikeParts.Fit", BikeParts.Fit(spare), BikeParts.NameOf(spare));
                Check("BikeParts.Paint", BikeParts.Paint(VehiclePartType.Front, BikeParts.Paints.Skip(1).FirstOrDefault()), "");
                return true;
            });
            Do("bike parts check", 1, () =>
            {
                Check("part is fitted", BikeParts.Current(VehiclePartType.Front)?.Pointer == spare?.Pointer, BikeParts.NameOf(BikeParts.Current(VehiclePartType.Front)));
                if (fitted != null) Check("old part back", BikeParts.Fit(fitted), "");
                return true;
            });
            Do("fishing", 0, () =>
            {
                Check("Fishing lists", Fishing.Fish.Any() && Fishing.Rods.Any(), $"{Fishing.Fish.Count()} fish, {Fishing.Rods.Count()} rods, state {Fishing.State}");
                var fish = ItemDb.NameOf(Fishing.Fish.First().InventoryItem);
                Fishing.NextCatch = fish; Check("Fishing.NextCatch", Fishing.NextCatch == fish, fish); Fishing.NextCatch = null;
                return true;
            });
            Do("chums", 0, () => { Check("Chums", Chums.Delivered >= 0 && Chums.Carried >= 0, $"{Chums.Nearby.Count()} nearby, {Chums.Carried} carried, {Chums.Delivered} delivered"); return true; });
            Do("bike: get on", 2, () => { Bike.Summon(); Check("Bike.Mount", Bike.Mount(), ""); return true; });
            Do("bike: throttle", 1, () => { Check("Bike.Riding", Bike.Riding, Player.MovementState); Control.Drive(1f, 0.5f); return true; });
            Do("bike: get off", 2, () => { Check("Control.Drive", Bike.Vehicle.Accelerator > 0.9f && Bike.Vehicle.SteeringInput > 0.1f, $"throttle {Bike.Vehicle.Accelerator:0.00}, steering {Bike.Vehicle.SteeringInput:0.00}"); Control.ReleaseAll(); Check("Bike.Dismount", Bike.Dismount(), ""); return true; });
            Do("bike: events", 0, () => { Check("mount events", mounted == 1 && dismounted == 1, $"{mounted} on, {dismounted} off"); return true; });
            Do("land on the map", 0, () => { landAt = Map.ToMap(Player.Position) + new Vector2(150f, 150f); Check("Cheats.TravelToMap", Cheats.TravelToMap(landAt), landAt + ""); return true; });
            Do("wait for landing", 4, () => Game.InGameplay && !Cheats.TravelPending && Player.Exists && (Map.ToMap(Player.Position) - landAt).magnitude < 20f);
            Do("landed", 0, () => { Check("standing on the ground there", Physics.Raycast(Player.Position + Vector3.up, Vector3.down, 6f), $"{Player.Position} {Player.MovementState}"); Check("hour event", hourEvents >= 1, hourEvents + ""); return true; });
            Do("screenshot landed", 1, () => Shot("9-landed"));

            Do("open pause menu", 0, () => { Check("Menus.OpenPauseMenu", Menus.OpenPauseMenu(), ""); return true; });
            Do("wait for pause menu", 2, () => Menus.PauseMenuOpen && Menus.FocusedCanvas != null);
            Do("menu canvases", 0, () => { Check("open canvases", Menus.OpenCanvases.Any(), string.Join(", ", Menus.OpenCanvases.Select(c => c.name))); return true; });
            Do("screenshot menu", 1, () => Shot("2-pause-menu"));
            Do("menu: next tab", 1.5f, () => { Check("Menus.NextTab", Menus.NextTab(), ""); return true; });
            Do("screenshot tab", 1, () => Shot("3-pause-menu-next-tab"));
            Do("menu: previous tab", 1.5f, () => { Check("Menus.PreviousTab", Menus.PreviousTab(), ""); return true; });
            Do("close pause menu", 0, () => { Check("Menus.ClosePauseMenu", Menus.ClosePauseMenu(), ""); return true; });
            Do("wait for gameplay again", 2, () => Game.InGameplay);
            Do("events seen", 0, () => { Check("gameplay re-entered", Game.InGameplay, Game.CurrentStateName); return true; });

            if (Environment.GetEnvironmentVariable("PICNIC_TEST_DOORS") == "1")
            {
                // (Ends in a cutscene, which can't be paused: nothing after it.)
                PlanDoors();
                Do("finish", 0, () => { Finish(); return true; });
                return;
            }

            Do("quit to title", 0, () => { Menus.OpenPauseMenu(); return true; });
            Do("wait for menu", 2, () => Menus.PauseMenuOpen);
            Do("quit", 0, () => { Check("Menus.QuitToTitle", Menus.QuitToTitle(), ""); return true; });
            Do("wait for title", 3, () => Game.CurrentStateName == "TitleScreenState");
            Do("finish", 0, () => { Finish(); return true; });
        }

        private int itemEvents, moneyEvents, hourEvents, travelEvents, mounted, dismounted;
        private Vector2 landAt;
        private Vector3 fastTravelFrom;
        private float titleLeftAt;
        private float started0, lastPress;
        private int pressCount;
        private Vector3 arrivedAt;

        // Drops queued steps up to (not including) the named one.
        private void SkipUntil(string name)
        {
            var rest = steps.ToList();
            int i = rest.FindIndex(x => x.name == name);
            if (i < 0) return;
            steps.Clear();
            steps.Enqueue(rest[0]);
            foreach (var x in rest.Skip(i)) steps.Enqueue(x);
        }

        private void OnHour(Messages.Gameplay.StartOfNewHour msg) => Note($"event StartOfNewHour at {World.TimeOfDay:0.00}");

        private void Do(string name, float waitAfter, Func<bool> step) => steps.Enqueue((name, waitAfter, step));

        private bool Shot(string name)
        {
            UnityEngine.ScreenCapture.CaptureScreenshot(Path.Combine(OutDir, name + ".png"));
            Note("screenshot " + name);
            return true;
        }

        private void Check(string name, bool ok, string detail)
        {
            if (ok) passed++; else failed++;
            Note($"{(ok ? "PASS" : "FAIL")} {name}{(string.IsNullOrEmpty(detail) ? "" : ": " + detail)}");
        }

        private void Fail(string step, string why) { failed++; Note($"FAIL step '{step}': {why}"); }

        private void Note(string line)
        {
            results.Add(line);
            File.WriteAllLines(Path.Combine(OutDir, "results.txt"), results);
        }

        private void Finish()
        {
            Note($"DONE passed={passed} failed={failed}");
            finished = true;
            Cheats.AutoSaveEnabled = true;
            Menus.QuitGame();
        }
    }
}
