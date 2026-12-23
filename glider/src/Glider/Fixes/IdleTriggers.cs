using System;
using System.Collections.Generic;
using HarmonyLib;
using Locations;

namespace Glider.Fixes
{
    // The world has ~3100 PlayerTriggers (location names, postboxes, music, events). Each has an Update that only does
    // something while a delayed enter or exit is counting down, but Unity still calls every one of them every
    // frame. Measured: 0.5-0.7 ms per frame, 7-10% of the frame rate.
    //
    // Fix: Unity is told the class has no Update (ScriptUpdates), and Glider calls it only for the triggers that are
    // counting down. Nothing else about the triggers changes: they stay enabled and subscribed to their colliders.
    public sealed class IdleTriggers : Optimization
    {
        public override string Category => "Scripts";
        public override string Name => "SleepIdlePlayerTriggers";
        public override string Description =>
            "Stop Unity from calling Update on ~3000 idle player triggers every frame. Triggers the player enters work as before.";
        public override bool CanSwitchOff => false;
        public override string Status => called ? "Unity still calls them" : $"{waiting.Count} counting down";

        // PlayerTrigger.State: outside, entering (delayed), inside, leaving (delayed).
        private const int Entering = 1, Leaving = 3;

        private static readonly List<PlayerTrigger> waiting = new List<PlayerTrigger>();
        private static int errors;
        private static bool called;             // Unity does it after all: then Glider doesn't

        protected internal override void Apply(GliderPlugin plugin)
        {
            var changed = new HarmonyMethod(typeof(IdleTriggers), nameof(StateChanged));
            plugin.Harmony.Patch(AccessTools.Method(typeof(PlayerTrigger), nameof(PlayerTrigger.PlayerEntered)), postfix: changed);
            plugin.Harmony.Patch(AccessTools.Method(typeof(PlayerTrigger), nameof(PlayerTrigger.PlayerExited)), postfix: changed);
            // Last: without the hooks above a delayed trigger would never fire.
            ScriptUpdates.Take(typeof(PlayerTrigger), "Update", typeof(LocationTrigger));
            GliderDriver.OnUpdate(this, Tick);
        }

        private static bool CountingDown(PlayerTrigger t) => (int)t._currentState is Entering or Leaving;

        private static void StateChanged(PlayerTrigger __instance)
        {
            if (!CountingDown(__instance)) return;
            if (!called && ScriptUpdates.Called(__instance.Pointer))
            {
                called = true;
                GliderPlugin.Instance.Log.LogWarning("SleepIdlePlayerTriggers has no effect: Unity still calls the triggers");
            }
            if (called) return;
            foreach (var t in waiting) if (t.Pointer == __instance.Pointer) return;
            waiting.Add(__instance);
        }

        private static void Tick()
        {
            for (int i = waiting.Count - 1; i >= 0; i--)
            {
                var t = waiting[i];
                // A trigger that is switched off or gone gets no Update from Unity either (switching off resets it).
                if (t == null || !CountingDown(t)) { waiting.RemoveAt(i); continue; }
                if (!t.isActiveAndEnabled) continue;
                // An error in the game's own code must not cost the other triggers their turn.
                try { t.Update(); }
                catch (Exception e) { if (errors++ < 3) GliderPlugin.Instance.Log.LogWarning($"player trigger {t.name}: {e.Message}"); }
                if (!CountingDown(t)) waiting.RemoveAt(i);
            }
        }
    }
}
