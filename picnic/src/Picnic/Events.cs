using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes;
using Messaging;

namespace Picnic
{
    // The game's own message bus. Message types live in the Messages.* namespaces, e.g.
    // Messages.Inventory.MoneyChanged, Messages.Quests.QuestUpdate, Messages.Gameplay.StartOfNewHour,
    // Messages.Gameplay.DoFastTravel, Messages.UI.SaveGame.
    //
    //   Events.Subscribe<Messages.Gameplay.StartOfNewHour>(msg => ...);
    public static class Events
    {
        private sealed class Subscription
        {
            public Action<MessageBus> Attach, Detach;
        }

        private static readonly Dictionary<Delegate, Subscription> subscriptions = new Dictionary<Delegate, Subscription>();
        private static IntPtr attachedTo;       // the bus all subscriptions are on

        // Calls handler every time the game publishes a T. Works at any time, also from a plugin's Load, when the
        // game's bus doesn't exist yet. Returns false if handler is already subscribed.
        public static bool Subscribe<T>(Action<T> handler) where T : Il2CppObjectBase
        {
            if (handler == null || subscriptions.ContainsKey(handler)) return false;
            Il2CppSystem.Action<T> wrapped = (Action<T>)(msg =>
            {
                try { handler(msg); }
                catch (Exception e) { PicnicLog.Error($"Handler for {typeof(T).Name} failed: {e}"); }
            });
            var s = new Subscription { Attach = bus => bus.Subscribe(wrapped), Detach = bus => bus.Unsubscribe(wrapped) };
            subscriptions[handler] = s;
            var current = MessageBus.Instance;
            if (current != null && current.Pointer == attachedTo) s.Attach(current);
            return true;
        }

        public static void Unsubscribe<T>(Action<T> handler) where T : Il2CppObjectBase
        {
            if (handler == null || !subscriptions.TryGetValue(handler, out var s)) return;
            subscriptions.Remove(handler);
            var current = MessageBus.Instance;
            if (current != null && current.Pointer == attachedTo) s.Detach(current);
        }

        // Sends a message to every subscriber, the game's included.
        public static void Publish<T>(T message) where T : Il2CppObjectBase => MessageBus.Instance?.Publish(message);

        // Called every frame: puts the subscriptions on the bus once there is one, and on a new one if it changes.
        internal static void Tick()
        {
            if (subscriptions.Count == 0) return;
            var bus = MessageBus.Instance;
            if (bus == null || bus.Pointer == attachedTo) return;
            attachedTo = bus.Pointer;
            foreach (var s in new List<Subscription>(subscriptions.Values)) s.Attach(bus);
        }
    }
}
