using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine.Playables;

namespace Glider
{
    // Knows whether one of the game's cutscenes is playing. They cut to cameras anywhere in the world and move things
    // around, so fixes that put unseen things to sleep are careful then.
    internal static class Cutscene
    {
        private static readonly HashSet<IntPtr> playing = new HashSet<IntPtr>();
        private static bool installed;

        internal static bool Playing => playing.Count > 0;

        // Called at the moment one starts, before its first frame.
        internal static event Action Started;

        // For the fixes that need it, in Apply.
        internal static void Watch()
        {
            if (installed) return;
            installed = true;
            var harmony = new Harmony(GliderPlugin.Guid + ".cutscene");
            harmony.Patch(AccessTools.Method(typeof(TimelineHelper), nameof(TimelineHelper.HandlePlayed)), postfix: new HarmonyMethod(typeof(Cutscene), nameof(Played)));
            harmony.Patch(AccessTools.Method(typeof(TimelineHelper), nameof(TimelineHelper.HandleStopped)), postfix: new HarmonyMethod(typeof(Cutscene), nameof(Stopped)));
            harmony.Patch(AccessTools.Method(typeof(TimelineHelper), nameof(TimelineHelper.OnDisable)), postfix: new HarmonyMethod(typeof(Cutscene), nameof(Stopped)));
        }

        private static void Played(TimelineHelper __instance)
        {
            if (!playing.Add(__instance.Pointer)) return;
            try { Started?.Invoke(); } catch (Exception e) { GliderPlugin.Instance?.Log.LogWarning("Cutscene start: " + e.Message); }
        }

        private static void Stopped(TimelineHelper __instance) => playing.Remove(__instance.Pointer);
    }
}
