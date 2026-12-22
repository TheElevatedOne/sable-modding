using Items;
using System.Linq;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Picnic
{
    // Cheats, mostly built on the developer commands the game still ships (DebugCommands). Everything here changes
    // the loaded save once the game saves.
    public static partial class Cheats
    {
        // DebugCommands needs the game manager; the release build may never set it up.
        internal static bool EnsureDebugCommands()
        {
            if (DebugCommands._gameManager != null) return true;
            var gm = Game.Manager;
            if (gm == null) return false;
            DebugCommands.Init(gm, SableGameManager.runtimeDataSOs);
            return DebugCommands._gameManager != null;
        }

        private static bool Run(System.Action action)
        {
            if (!Game.InGameplay && !Menus.PauseMenuOpen) return false;
            EnsureDebugCommands();
            action();
            return true;
        }

        // Some developer commands end by hiding the developer console, which the release build never loads; the
        // command itself has already run by then.
        private static bool RunDebug(System.Action action)
        {
            try { return Run(action); }
            catch (System.Exception e) when (e.Message.Contains("DebugConsole has not been loaded"))
            {
                return true;
            }
        }

        // ---- money and items

        public static int Money { get => Inventory.Money; set => Inventory.Money = value; }

        // Gives one of every item.
        public static bool GiveAllItems() => RunDebug(DebugCommands.AllItems);
        public static bool GiveItem(string itemName, int amount = 1) => Inventory.Add(itemName, amount);
        public static bool UnlockAllClothing() => RunDebug(DebugCommands.UnlockAllClothing);
        public static bool UnlockAllBikeParts() => RunDebug(DebugCommands.UnlockAllBikeParts);

        // The region maps a cartographer sells. The map screen draws a region only while its map item is held.
        public static IEnumerable<Item> Maps
        {
            get
            {
                var seen = new HashSet<string>();
                foreach (var item in ItemDb.All)
                {
                    string name = ItemDb.NameOf(item);
                    if (name != null && name.EndsWith("Map", System.StringComparison.Ordinal) && seen.Add(name)) yield return item;
                }
                foreach (var name in new[] { "CatEarCanyonMap", "BadlandsMap", "BlackDesertMap", "EasternDuneMap", "SaltPlainsMap", "WesternDuneMap", "WhiteDesertMap" })
                {
                    if (!seen.Add(name)) continue;
                    var item = ItemDb.Find(name);
                    if (item != null) yield return item;
                }
            }
        }

        // Gives every region map that isn't held yet. Returns how many that were.
        public static int UnlockAllMaps()
        {
            int given = 0;
            foreach (var map in Maps.ToList())
                if (Inventory.Count(map) <= 0) { Inventory.Add(map, 1); given++; }
            return given;
        }

        // ---- abilities and world

        // Makes the hoverbike callable and rideable as if the bike tutorial were done: sets the tutorial flags,
        // fits the finished tutorial bike parts and grants the call-bike and drive abilities.
        public static bool UnlockBike()
        {
            if (!Game.InGameplay) return false;
            foreach (var flag in new[] { "TutorialBikeReadyForAssembly", "TutorialAssembledBike", "TutorialBikeActivated",
                                         "TutorialHoverStarted", "TutorialRideBike", "TutorialBikeThroughRing" })
                Stats.SetBool(flag, true);
            var gameplay = Game.CurrentState?.TryCast<Core.GameManagerStates.GameplayState>();
            if (gameplay?._bikeTutorialCompletedValue != null) gameplay._bikeTutorialCompletedValue.Value = true;
            var tutorial = Singletons.Get<TutorialManager>();
            if (tutorial != null)
            {
                if (tutorial.BikeActivatedValue != null) tutorial.BikeActivatedValue.Value = true;
                if (tutorial.MainVehicleTutorialEndParts != null) tutorial.UpdateVehicle(tutorial.MainVehicleTutorialEndParts);
            }
            Player.Grant(CharacterCapabilities.CallBike | CharacterCapabilities.Drive);
            return true;
        }

        // Opens the Guardians' gate out of the starting canyon (normally opened late in the story by the
        // GateOpeningLogic listener). Only the gate flag is set, no story progress.
        public static bool OpenStartGate() => Game.InGameplay && Stats.SetBool("GuardianGateOpen", true);

        // Unlocks the start area's gate, the bike, and gliding (matched by name against the game's
        // CharacterCapabilities enum, because the exact member name was not confirmed). Logs what it did.
        public static void UnlockExploration()
        {
            bool gate = OpenStartGate(), bike = UnlockBike();
            PicnicLog.Info($"UnlockExploration: gate={gate} bike={bike}");
            var caps = typeof(CharacterCapabilities);
            foreach (var n in new[] { "Glide", "Gliding", "Glider" })
            {
                if (Array.IndexOf(Enum.GetNames(caps), n) < 0) continue;
                var v = (CharacterCapabilities)Enum.Parse(caps, n);
                Player.Grant(v);
                PicnicLog.Info($"UnlockExploration: granted {n}");
                return;
            }
            PicnicLog.Info("UnlockExploration: no glide capability name matched; members: " + string.Join(", ", Enum.GetNames(caps)));
        }

        public static bool UnlockAllAbilities() => RunDebug(DebugCommands.UnlockAllCharacterAbilities);
        public static bool UnlockAllMapIcons() => RunDebug(DebugCommands.UnlockAllMapIcons);

        public static bool InfiniteStamina
        {
            get => infiniteStamina;
            set
            {
                if (!Player.Exists || value == infiniteStamina) { infiniteStamina = value && Player.Exists; return; }
                if (value) { savedSprintRate = Player.SprintStaminaRate; Player.SprintStaminaRate = 0f; }
                else Player.SprintStaminaRate = savedSprintRate;
                infiniteStamina = value;
            }
        }
        private static bool infiniteStamina;
        private static float savedSprintRate;

        // ---- movement

        public static bool NoClip
        {
            get => DebugCommands.NoClipValue != null && DebugCommands.NoClipValue.Value;
            set { if (EnsureDebugCommands() && DebugCommands.NoClipValue != null) DebugCommands.NoClipValue.Value = value; }
        }

        public static float NoClipSpeed { get => DebugCommands.NoClipSpeed; set => DebugCommands.NoClipSpeed = value; }

        // Fast travel destinations: the game's QuestDestinationData assets that are fast travel points and have a
        // stored arrival position (the same data the map uses).
        public static IEnumerable<QuestDestinationData> FastTravelPoints
        {
            get
            {
                foreach (var d in Resources.FindObjectsOfTypeAll<QuestDestinationData>())
                    if (d != null && d.IsFastTravelLocation && d.PlayerFastTravelPosition.sqrMagnitude > 1f) yield return d;
            }
        }

        public static IEnumerable<string> FastTravelDestinations
        {
            get { foreach (var d in FastTravelPoints) yield return d.name.Trim(); }
        }

        // Fast travels to one of FastTravelDestinations, the way the map does it. See Travel.
        public static bool FastTravel(string destination)
        {
            foreach (var d in FastTravelPoints)
                if (string.Equals(d.name.Trim(), destination, StringComparison.OrdinalIgnoreCase)) return FastTravel(d);
            return false;
        }

        public static bool FastTravel(QuestDestinationData destination) => destination != null &&
            Travel(destination.PlayerFastTravelPosition, destination.PlayerFastTravelRotation, destination.BikeFastTravelPosition, destination.BikeFastTravelRotation);

        // Called every frame by PicnicDriver.
        internal static void Tick()
        {
            TickTravel();
            TickTuning();
            WorldEvents.Tick();
        }

        // ---- bike

        public static bool ResetBike() => RunDebug(DebugCommands.BikeReset);
        public static bool RandomBike() => RunDebug(DebugCommands.RandomBike);
        public static bool SetBikeFront(string part) => RunDebug(() => DebugCommands.ChangeBikeFront(part));
        public static bool SetBikeWings(string part) => RunDebug(() => DebugCommands.ChangeBikeWings(part));
        public static bool SetBikeBooster(string part) => RunDebug(() => DebugCommands.ChangeBikeBooster(part));

        public static IEnumerable<string> BikeFronts => Enumerate(DebugCommands.BikeFrontsAutoComplete());
        public static IEnumerable<string> BikeWings => Enumerate(DebugCommands.BikeWingsAutoComplete());
        public static IEnumerable<string> BikeBoosters => Enumerate(DebugCommands.BikeBoostersAutoComplete());

        // ---- time

        // Game speed. 1 = normal.
        public static float TimeScale
        {
            get => Time.timeScale;
            set { Time.timeScale = value; DebugCommands.TimeScale = value; }
        }

        public static float TimeOfDay
        {
            get => World.TimeOfDay;
            set { var v = World.TimeOfDayManager?.CurrentTimeOfDay; if (v != null) v.Value = value; }
        }

        public static bool DayNightCycleRunning
        {
            get => World.TimeOfDayManager?.IsDayNightCycleUpdating?.Value ?? false;
            set { var v = World.TimeOfDayManager?.IsDayNightCycleUpdating; if (v != null) v.Value = value; }
        }

        // ---- saving

        public static bool AutoSaveEnabled { get => DebugCommands.AutoSaveEnabled; set => DebugCommands.AutoSaveEnabled = value; }
        public static bool SaveToDisk() => RunDebug(DebugCommands.SaveToDisk);

        // ---- achievements

        public static int UnlockAllAchievements() => Achievements.UnlockAll();

        private static IEnumerable<string> Enumerate(Il2CppSystem.Collections.Generic.IEnumerable<string> source)
        {
            if (source == null) yield break;
            var e = source.GetEnumerator();
            var move = e.Cast<Il2CppSystem.Collections.IEnumerator>();
            while (move.MoveNext()) yield return e.Current;
        }
    }
}
