using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Glider.Fixes
{
    // The world has ~3100 PlayerTriggers (location names, music, events). Each has an Update that only does work
    // while a delayed enter/exit is pending, but Unity still calls every one of them every frame. Measured:
    // switching off the far ones 7.5 -> 7.0 ms per frame (+7% fps).
    //
    // Fix: idle triggers (player outside, nothing pending) are disabled so Unity skips their Update. Their
    // OnDisable/OnEnable are suppressed while Glider toggles them, so they stay subscribed to their
    // TriggerReporters; when the player enters one, the trigger is woken just before the game handles the enter
    // (so teleports and fast travel work too). Triggers the game switches on/off itself (CircleArch) are left alone.
    public sealed class SleepingTriggers : Optimization
    {
        public override string Category => "Scripts";
        public override string Name => "SleepIdlePlayerTriggers";
        public override string Description =>
            "Stop Unity from calling Update on ~3000 idle player triggers every frame; they wake up when the player enters them.";

        private static readonly HashSet<System.IntPtr> sleeping = new HashSet<System.IntPtr>();
        private static readonly Dictionary<System.IntPtr, PlayerTrigger> known = new Dictionary<System.IntPtr, PlayerTrigger>();
        private static readonly List<PlayerTrigger> list = new List<PlayerTrigger>();
        private static bool toggling, active = true;
        private static int cursor;
        private static float nextDiscover;

        public static int Sleeping => sleeping.Count;

        public static bool Active
        {
            get => active;
            set { active = value; if (!value) WakeAll(); }
        }

        protected internal override void Apply(GliderPlugin plugin)
        {
            var skip = new HarmonyMethod(typeof(SleepingTriggers), nameof(SkipWhileToggling));
            plugin.Harmony.Patch(AccessTools.Method(typeof(AbstractPlayerTrigger), "OnEnable"), prefix: new HarmonyMethod(typeof(SleepingTriggers), nameof(OnEnablePrefix)));
            plugin.Harmony.Patch(AccessTools.Method(typeof(AbstractPlayerTrigger), "OnDisable"), prefix: skip);
            plugin.Harmony.Patch(AccessTools.Method(typeof(PlayerTrigger), "OnDisable"), prefix: skip);
            plugin.Harmony.Patch(AccessTools.Method(typeof(Locations.LocationTrigger), "OnEnable"), prefix: new HarmonyMethod(typeof(SleepingTriggers), nameof(OnEnablePrefix)));
            plugin.Harmony.Patch(AccessTools.Method(typeof(Locations.LocationTrigger), "OnDisable"), prefix: skip);
            plugin.Harmony.Patch(AccessTools.Method(typeof(AbstractPlayerTrigger), "HandleTriggerEnter"), prefix: new HarmonyMethod(typeof(SleepingTriggers), nameof(EnterPrefix)));
            GliderDriver.OnUpdate(Tick);
        }

        private static bool SkipWhileToggling() => !toggling;

        // The game enabling a trigger Glider put to sleep: it is still subscribed, so just forget it was asleep.
        private static bool OnEnablePrefix(AbstractPlayerTrigger __instance)
        {
            if (toggling) return false;
            return !sleeping.Remove(__instance.Pointer);
        }

        private static void EnterPrefix(AbstractPlayerTrigger __instance)
        {
            if (sleeping.Count > 0 && sleeping.Contains(__instance.Pointer)) Wake(__instance);
        }

        private static void Wake(Behaviour t)
        {
            sleeping.Remove(t.Pointer);
            toggling = true;
            try { t.enabled = true; } finally { toggling = false; }
        }

        private static void WakeAll()
        {
            foreach (var t in list) if (t != null && sleeping.Contains(t.Pointer)) Wake(t);
            sleeping.Clear();
        }

        private static void Tick()
        {
            if (!active) return;
            float now = Time.realtimeSinceStartup;
            if (now >= nextDiscover) { nextDiscover = now + 20f; Discover(); }
            // Check ~1/60 of the triggers per frame (each about once a second at 60+ fps).
            int n = Mathf.Min(list.Count, list.Count / 60 + 1);
            for (int i = 0; i < n && list.Count > 0; i++)
            {
                if (cursor >= list.Count) cursor = 0;
                var t = list[cursor];
                if (t == null) { known.Remove(list[cursor].Pointer); sleeping.Remove(list[cursor].Pointer); list.RemoveAt(cursor); continue; }
                cursor++;
                if (!t.enabled || !t.gameObject.activeInHierarchy) continue;
                if ((int)t._currentState != 0 || t.NumTriggers != 0) continue;
                toggling = true;
                try { t.enabled = false; } finally { toggling = false; }
                sleeping.Add(t.Pointer);
            }
        }

        private static void Discover()
        {
            foreach (var t in Object.FindObjectsOfType<PlayerTrigger>())
            {
                if (known.TryGetValue(t.Pointer, out var old) && old != null) continue; // (native addresses get reused)
                known[t.Pointer] = t;
                var type = t.GetIl2CppType().FullName;
                if (type != "PlayerTrigger" && type != "Locations.LocationTrigger") continue;
                if (t.GetComponentInParent<CircleArch>() != null || t.GetComponentInChildren<CircleArch>(true) != null) continue;
                list.Add(t);
            }
        }
    }
}
