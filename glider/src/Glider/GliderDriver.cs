using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace Glider
{
    // Runs the optimizations' per-frame work from MonoBehaviour.Update. (A custom PlayerLoop entry doesn't
    // survive: the game resets the player loop after plugins load.) Update runs before coroutines resume, which
    // is what StreamingBudget needs.
    public class GliderDriver : MonoBehaviour
    {
        public GliderDriver(IntPtr ptr) : base(ptr) { }

        private sealed class Work
        {
            public Optimization Owner;
            public Action Callback;
            public int Errors;
            public long Ticks, Worst;
            public float WorstAt;
        }

        private static readonly List<Work> works = new List<Work>();
        private static long spent;
        private static int frames;
        private static float reportAt;

        // Glider's own cost, ms per frame (average of the last two seconds).
        public static float CostMs { get; private set; }

        // What each optimization's own work cost since the last call, for tests: ms per frame and the worst frame.
        public static string Costs(int frames)
        {
            var parts = new List<string>();
            foreach (var w in works)
            {
                parts.Add($"{w.Owner.Name} {w.Ticks * 1000.0 / Stopwatch.Frequency / Math.Max(1, frames):0.0000} (worst {w.Worst * 1000.0 / Stopwatch.Frequency:0.00} at {w.WorstAt:0.0} s)");
                w.Ticks = w.Worst = 0;
            }
            return string.Join(", ", parts);
        }

        // Calls work every frame while its optimization runs.
        internal static void OnUpdate(Optimization owner, Action work) => works.Add(new Work { Owner = owner, Callback = work });

        private static float worldSince = -1f;
        private static bool reported;

        // Once, a minute after the world appeared: what every fix found, for bug reports.
        private static void Report(float now)
        {
            if (reported) return;
            if (SableGameManager.MainCharacter == null) { worldSince = -1f; return; }
            if (worldSince < 0f) worldSince = now;
            if (now - worldSince < 60f) return;
            reported = true;
            foreach (var o in Optimizations.All)
                GliderPlugin.Instance.Log.LogInfo($"{o.Name}: {(o.Error != null ? "stopped: " + o.Error : !o.Running ? "off" : o.Status.Length > 0 ? o.Status : "on")}");
        }

        private void Update()
        {
            long start = Stopwatch.GetTimestamp(), last = start;
            View.Update();
            for (int i = 0; i < works.Count; i++)
            {
                var w = works[i];
                if (!w.Owner.Running) continue;
                try { w.Callback(); }
                catch (Exception e)
                {
                    // One hiccup (an object destroyed at the wrong moment) is no reason to give up; three are.
                    if (++w.Errors >= 3) w.Owner.Fail(e);
                    else GliderPlugin.Instance?.Log.LogWarning($"{w.Owner.Category}/{w.Owner.Name}: {e}");
                }
                long now = Stopwatch.GetTimestamp(), took = now - last;
                last = now;
                w.Ticks += took;
                if (took > w.Worst) { w.Worst = took; w.WorstAt = Engine.Now; }
            }
            spent += last - start;
            frames++;
            Tools.Measure.Update();
            float seconds = Engine.Now;
            if (seconds < reportAt) return;
            reportAt = seconds + 2f;
            CostMs = (float)(spent * 1000.0 / Stopwatch.Frequency / frames);
            spent = 0; frames = 0;
            Report(seconds);
        }
    }
}
