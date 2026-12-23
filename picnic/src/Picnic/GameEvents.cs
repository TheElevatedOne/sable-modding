using System;
using Items;
using Messages;
using Messages.Gameplay;
using Messages.Inventory;
using Messages.Quests;

using UnityEngine;

namespace Picnic
{
    // What happens in the game, as plain C# events. Each costs nothing until somebody subscribes. For anything else the
    // game announces see Events, for conversations Dialogue, for menus and states Game.
    public static class GameEvents
    {
        // An item's amount changed: item, before, now.
        public static event Action<Item, int, int> ItemChanged { add => itemChanged.Add(value); remove => itemChanged.Remove(value); }

        // Money changed: how much is held now, and by how much it changed.
        public static event Action<int, int> MoneyChanged { add => moneyChanged.Add(value); remove => moneyChanged.Remove(value); }

        // Something new was found, by name.
        public static event Action<string> ClothingFound { add => clothingFound.Add(value); remove => clothingFound.Remove(value); }
        public static event Action<string> BikePartFound { add => bikePartFound.Add(value); remove => bikePartFound.Remove(value); }
        public static event Action<Item> ChumFound { add => chumFound.Add(value); remove => chumFound.Remove(value); }

        // A quest started, moved on or ended: its report (Name, Status, ActiveStages).
        public static event Action<QuestStatusReport> QuestChanged { add => questChanged.Add(value); remove => questChanged.Remove(value); }

        // An hour of game time passed.
        public static event Action HourPassed { add => hourPassed.Add(value); remove => hourPassed.Remove(value); }

        // The player used fast travel, to this destination.
        public static event Action<QuestDestinationData> FastTravelled { add => fastTravelled.Add(value); remove => fastTravelled.Remove(value); }

        // The player walked into a named place: the name of its scene.
        public static event Action<string> PlaceEntered { add => placeEntered.Add(value); remove => placeEntered.Remove(value); }

        // The player got on or off the bike.
        public static event Action BikeMounted;
        public static event Action BikeDismounted;

        // One of the game's cutscenes began or ended.
        public static event Action CutsceneStarted { add { Cutscenes(); cutsceneStarted += value; } remove => cutsceneStarted -= value; }
        public static event Action CutsceneEnded { add { Cutscenes(); cutsceneEnded += value; } remove => cutsceneEnded -= value; }

        // An event that listens to a game message while it has handlers.
        private sealed class Relay<TMessage, THandler> where TMessage : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase where THandler : Delegate
        {
            private readonly string name;
            private readonly Action<THandler, TMessage> call;
            private THandler handlers;

            internal Relay(string name, Action<THandler, TMessage> call) { this.name = name; this.call = call; }

            internal void Add(THandler h)
            {
                bool first = handlers == null;
                handlers = (THandler)Delegate.Combine(handlers, h);
                if (first && handlers != null) Events.Subscribe<TMessage>(Raise);
            }

            internal void Remove(THandler h)
            {
                if (handlers == null) return;
                handlers = (THandler)Delegate.Remove(handlers, h);
                if (handlers == null) Events.Unsubscribe<TMessage>(Raise);
            }

            private void Raise(TMessage message)
            {
                foreach (THandler h in handlers?.GetInvocationList() ?? Array.Empty<Delegate>())
                {
                    try { call(h, message); }
                    catch (Exception e) { PicnicLog.Error($"{name} handler {h.Method.DeclaringType?.FullName}.{h.Method.Name} failed: {e}"); }
                }
            }
        }

        private static readonly Relay<ItemQuantityUpdated, Action<Item, int, int>> itemChanged = new(nameof(ItemChanged), (h, m) => h(m.Item, m.OldQuantity, m.NewQuantity));
        private static readonly Relay<Messages.Inventory.MoneyChanged, Action<int, int>> moneyChanged = new(nameof(MoneyChanged), (h, m) => h(m.MoneyHeld, m.MoneyToAdd));
        private static readonly Relay<CollectedNewClothing, Action<string>> clothingFound = new(nameof(ClothingFound), (h, m) => h(m.Name));
        private static readonly Relay<CollectedNewBikePart, Action<string>> bikePartFound = new(nameof(BikePartFound), (h, m) => h(m.PartName));
        private static readonly Relay<FoundChum, Action<Item>> chumFound = new(nameof(ChumFound), (h, m) => h(m.Item));
        private static readonly Relay<QuestUpdate, Action<QuestStatusReport>> questChanged = new(nameof(QuestChanged), (h, m) => h(m.QuestReport));
        private static readonly Relay<StartOfNewHour, Action> hourPassed = new(nameof(HourPassed), (h, m) => h());
        private static readonly Relay<DoFastTravel, Action<QuestDestinationData>> fastTravelled = new(nameof(FastTravelled), (h, m) => h(m.Destination));
        private static readonly Relay<Messages.Tests.LocationTriggerEntered, Action<string>> placeEntered = new(nameof(PlaceEntered), (h, m) => h(m.LocationScene.name));

        private static Action cutsceneStarted, cutsceneEnded;
        private static bool watching, driving;

        private static void Cutscenes()
        {
            var harmony = PicnicPlugin.Instance?.Harmony;
            if (watching || harmony == null) return;
            watching = true;
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(TimelineHelper), nameof(TimelineHelper.HandlePlayed)), postfix: new HarmonyLib.HarmonyMethod(typeof(GameEvents), nameof(PlayedPostfix)));
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(TimelineHelper), nameof(TimelineHelper.HandleStopped)), postfix: new HarmonyLib.HarmonyMethod(typeof(GameEvents), nameof(StoppedPostfix)));
        }

        private static void PlayedPostfix() => Safe.Invoke(cutsceneStarted, nameof(CutsceneStarted));
        private static void StoppedPostfix() => Safe.Invoke(cutsceneEnded, nameof(CutsceneEnded));

        // The game has no message for the bike: Sable's movement state tells.
        internal static void Tick()
        {
            if (BikeMounted == null && BikeDismounted == null) return;
            bool now = Player.MovementState == "DrivingState";
            if (now == driving) return;
            driving = now;
            if (now) Safe.Invoke(BikeMounted, nameof(BikeMounted)); else Safe.Invoke(BikeDismounted, nameof(BikeDismounted));
        }
    }
}
