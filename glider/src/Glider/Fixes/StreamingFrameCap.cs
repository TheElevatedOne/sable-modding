using System.Diagnostics;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace Glider.Fixes
{
    // Every streaming job (load/unload prefabs, terrain...) runs in its own WorkerPromise coroutine, and each of
    // them does at least one step per frame before checking its budget. While driving, 15-20 of them are active
    // at once, so a frame does 15-20 steps (prefab activations of 0.5-7 ms each): 8-25 ms of streaming in one
    // frame = the bursts of 25-45 ms frames (recorded drive: 292 of 499 hitch frames were LoadPrefabs).
    //
    // Fix: one shared streaming budget per frame. Once it is used up, the remaining worker coroutines skip this
    // frame (MoveNext returns "still running" without doing anything) and continue next frame.
    public sealed class StreamingFrameCap : Optimization
    {
        public override string Category => "Streaming";
        public override string Name => "CapStreamingPerFrame";
        public override string Description =>
            "Share one per-frame time budget between all terrain/prefab streaming jobs instead of letting each run at least one step every frame.";

        private static ConfigEntry<float> capMs;
        public static bool Active = true;
        private static int frame = -1;
        private static long spent, started;
        private static readonly long Freq = Stopwatch.Frequency;

        protected override void BindSettings(ConfigFile config)
        {
            capMs = config.Bind(Category, "StreamingCapMs", 3f,
                "Streaming time (ms) allowed per frame across all jobs. Higher = faster loading, more stutter while driving.");
        }

        protected internal override void Apply(GliderPlugin plugin)
        {
            var m = AccessTools.Method(typeof(WorkerPromise._WorkerCoroutine_d__2), "MoveNext");
            plugin.Harmony.Patch(m, new HarmonyMethod(typeof(StreamingFrameCap), nameof(Prefix)), new HarmonyMethod(typeof(StreamingFrameCap), nameof(Postfix)));
        }

        private static bool Prefix(ref bool __result)
        {
            int f = Time.frameCount;
            if (f != frame) { frame = f; spent = 0; }
            // Always let the first step of a frame through so streaming never stalls.
            if (Active && spent > 0 && spent * 1000 / Freq >= capMs.Value) { __result = true; started = 0; return false; }
            started = Stopwatch.GetTimestamp();
            return true;
        }

        private static void Postfix()
        {
            if (started != 0) spent += Stopwatch.GetTimestamp() - started;
            started = 0;
        }
    }
}
