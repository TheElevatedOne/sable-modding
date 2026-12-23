using System;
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
    // Fix: one shared budget. Once it is used up, the remaining worker coroutines skip this frame (MoveNext returns
    // "still running" without doing anything) and continue next frame. It fills up with time, so that short frames get
    // less of the work than long ones, and a step that took longer than it should have is followed by a rest. Behind a
    // loading or black screen nobody sees the stutter, so there it runs without the limit.
    public sealed class StreamingFrameCap : Optimization
    {
        public override string Category => "Streaming";
        public override string Name => "CapStreamingPerFrame";
        public override string Description =>
            "Share one per-frame time budget between all terrain/prefab streaming jobs instead of letting each run at least one step every frame.";

        public override string Status => $"{(Engine.Frame - frame <= 1 ? jobs : 0)} jobs";

        private const float FullAfter = 10f;        // ms in which the budget fills up

        private static ConfigEntry<float> capMs;
        private static bool on, loading;
        private static int frame = -1, jobs, asked;
        private static long started;
        private static float filled;
        private static double budget;               // ms that are left; below zero after a long step

        // Seconds that jobs have waited or worked, summed over all jobs: how far streaming lags behind (for tests).
        public static double JobSeconds { get; private set; }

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

        protected override void Switched(bool on) => StreamingFrameCap.on = on;

        // Nothing of the world is on screen: before the game has started, and while it is black (fast travel).
        internal static bool Loading => SableGameManager.MainCharacter == null || BlackScreen.CurrentAlpha >= 1f;

        private static bool Prefix(ref bool __result)
        {
            int f = Engine.Frame;
            if (f != frame)
            {
                frame = f;
                loading = Loading;
                jobs = asked;
                asked = 0;
                float cap = capMs.Value, now = Engine.Now;
                JobSeconds += jobs * Engine.Delta;
                budget = Math.Min(cap, Math.Max(-cap, budget) + cap * (now - filled) * 1000f / FullAfter);
                filled = now;
            }
            asked++;
            if (on && !loading && budget <= 0.0) { __result = true; started = 0; return false; }
            started = Stopwatch.GetTimestamp();
            return true;
        }

        private static void Postfix()
        {
            if (started != 0) budget -= (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
            started = 0;
        }
    }
}
