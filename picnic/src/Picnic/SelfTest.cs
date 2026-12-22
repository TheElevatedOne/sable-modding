using System;

namespace Picnic
{
    // Logs what each part of the API returns when gameplay starts, to check Picnic against a game update.
    // Turned on with [Debug] SelfTest = true in BepInEx/config/com.elevated.picnic.cfg.
    internal static class SelfTest
    {
        internal static void Install()
        {
            Game.Ready += () => PicnicLog.Info("SelfTest: Game.Ready fired");
            Game.GameplayEntered += Run;
            Game.GameplayExited += () => PicnicLog.Info("SelfTest: GameplayExited");
        }

        private static void Run()
        {
            Check("Manager", () => Game.Manager != null ? Game.Manager.name : "null");
            Check("Player", () => $"exists={Player.Exists} pos={Player.Position}");
            Check("Bike", () => $"exists={Bike.Exists} pos={Bike.Position} engine={Bike.EngineOn} grounded={Bike.Grounded}");
            Check("World", () => $"time={World.TimeOfDay:0.000} day={World.Day} wind={World.Wind} weather={World.Weather != null}");
            Check("Inventory", () => $"money={Inventory.Money} slots={System.Linq.Enumerable.Count(Inventory.Slots)}");
            Check("Quests", () => $"completed={Quests.Completed} tracked='{Quests.TrackedQuestName}' all={System.Linq.Enumerable.Count(Quests.All)}");
            Check("Saves", () => $"slot={Saves.CurrentSlot} canSave={Saves.CanSave} saving={Saves.Saving}");
            Check("Events", () => Events.Subscribe<Messages.Gameplay.StartOfNewHour>(OnHour) ? "subscribed StartOfNewHour" : "not subscribed");
        }

        private static void OnHour(Messages.Gameplay.StartOfNewHour msg) =>
            PicnicLog.Info($"SelfTest: StartOfNewHour (time={World.TimeOfDay:0.000})");

        private static void Check(string name, Func<string> f)
        {
            try { PicnicLog.Info($"SelfTest: {name}: {f()}"); }
            catch (Exception e) { PicnicLog.Error($"SelfTest: {name} failed: {e.GetType().Name}: {e.Message}"); }
        }
    }
}
