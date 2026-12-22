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
        private static readonly Dictionary<Delegate, Il2CppObjectBase> subscriptions = new Dictionary<Delegate, Il2CppObjectBase>();

        // Calls handler every time the game publishes a T. Returns false if the bus doesn't exist yet.
        public static bool Subscribe<T>(Action<T> handler) where T : Il2CppObjectBase
        {
            var bus = MessageBus.Instance;
            if (bus == null || handler == null || subscriptions.ContainsKey(handler)) return false;
            Il2CppSystem.Action<T> wrapped = (Action<T>)(msg =>
            {
                try { handler(msg); }
                catch (Exception e) { PicnicLog.Error($"Handler for {typeof(T).Name} failed: {e}"); }
            });
            bus.Subscribe(wrapped);
            subscriptions[handler] = wrapped;
            return true;
        }

        public static void Unsubscribe<T>(Action<T> handler) where T : Il2CppObjectBase
        {
            if (handler == null || !subscriptions.TryGetValue(handler, out var wrapped)) return;
            subscriptions.Remove(handler);
            MessageBus.Instance?.Unsubscribe(wrapped.Cast<Il2CppSystem.Action<T>>());
        }

        // Sends a message to every subscriber, the game's included.
        public static void Publish<T>(T message) where T : Il2CppObjectBase => MessageBus.Instance?.Publish(message);
    }
}
