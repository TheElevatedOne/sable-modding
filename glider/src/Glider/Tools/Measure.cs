using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;

namespace Glider.Tools
{
    // Tells how fast the game runs: a benchmark that writes a summary to the log, optionally against the game without
    // Glider, and the numbers of the overlay.
    public static class Measure
    {
        internal const string Section = "Tools";
        private const float Settle = 5f;        // seconds after a switch that don't count

        private sealed class Phase { public string Name; public bool Glider; public float Seconds; }

        private static ConfigEntry<KeyCode> benchmarkKey, compareKey, overlayKey;
        internal static ConfigEntry<bool> ShowOverlay;
        private static ConfigEntry<float> seconds;

        private static readonly Queue<Phase> phases = new Queue<Phase>();
        private static readonly List<float> times = new List<float>(16384);
        private static readonly List<(string Name, Result Result)> results = new List<(string, Result)>();
        private static float elapsed = -1f;
        private static long last;
        private static List<Optimization> switched;

        public static bool Busy => phases.Count > 0;

        // The last finished benchmark, in one line, or null.
        public static string Last { get; private set; }

        public struct Result
        {
            public float Fps, Median, P99, Low, Worst;     // low: frame rate of the slowest 1 % of frames
            public int Frames;
            public override string ToString() => $"{Fps:0.0} fps, 1% low {Low:0.0}, median {Median:0.00} ms, 99% {P99:0.00} ms, worst {Worst:0} ms ({Frames} frames)";
        }

        internal static void Bind(ConfigFile config)
        {
            benchmarkKey = config.Bind(Section, "BenchmarkKey", KeyCode.None, "Measures the frame rate for a while and writes the result to the log.");
            compareKey = config.Bind(Section, "CompareKey", KeyCode.None, "Measures the frame rate with Glider and then without it. Stand still or drive the same way for both.");
            seconds = config.Bind(Section, "BenchmarkSeconds", 30f, "How long a benchmark measures.");
            overlayKey = config.Bind(Section, "OverlayKey", KeyCode.None, "Shows or hides the frame rate overlay.");
            ShowOverlay = config.Bind(Section, "ShowOverlay", false, "Shows the frame rate and what Glider is doing in a corner of the screen.");
        }

        // Starts a benchmark; with compare the game is measured with Glider and then without. Does nothing while one runs.
        public static void Start(bool compare)
        {
            if (Busy) return;
            results.Clear();
            phases.Enqueue(new Phase { Name = compare ? "with Glider" : "benchmark", Glider = true, Seconds = seconds.Value });
            if (compare) phases.Enqueue(new Phase { Name = "without Glider", Glider = false, Seconds = seconds.Value });
            elapsed = -1f;
            GliderPlugin.Instance.Log.LogInfo($"Benchmark: measuring for {phases.Sum(p => p.Seconds + Settle):0} seconds");
        }

        public static void Stop()
        {
            phases.Clear();
            Restore();
        }

        internal static void Update()
        {
            long now = Stopwatch.GetTimestamp();
            float ms = last == 0 ? 0f : (float)((now - last) * 1000.0 / Stopwatch.Frequency);
            last = now;

            if (Down(benchmarkKey)) Start(false);
            if (Down(compareKey)) Start(true);
            if (Down(overlayKey)) ShowOverlay.Value = !ShowOverlay.Value;
            Overlay.Tick(ShowOverlay.Value, ms);
            if (!Busy) return;

            var phase = phases.Peek();
            if (elapsed < 0f)
            {
                elapsed = 0f;
                times.Clear();
                if (!phase.Glider) SwitchOff();
            }
            // Only play counts: started from the menu, it waits until that is closed.
            if (Engine.TimeScale == 0f) return;
            elapsed += ms / 1000f;
            if (elapsed < Settle) return;
            times.Add(ms);
            if (elapsed < Settle + phase.Seconds) return;

            phases.Dequeue();
            elapsed = -1f;
            var result = Summarise(times);
            results.Add((phase.Name, result));
            GliderPlugin.Instance.Log.LogInfo($"Benchmark {phase.Name}: {result}");
            if (Busy) return;
            Restore();
            Last = results.Count == 2
                ? $"{results[0].Result.Fps:0} fps with Glider, {results[1].Result.Fps:0} without ({(results[0].Result.Fps / results[1].Result.Fps - 1f) * 100f:+0;-0} %)"
                : $"{result.Fps:0} fps, 1% low {result.Low:0}";
            GliderPlugin.Instance.Log.LogInfo("Benchmark: " + Last);
        }

        public static Result Summarise(List<float> ms)
        {
            if (ms.Count == 0) return default;
            var sorted = ms.OrderBy(x => x).ToArray();
            int slowest = Math.Max(1, sorted.Length / 100);
            return new Result
            {
                Frames = sorted.Length, Fps = 1000f / sorted.Average(), Median = sorted[sorted.Length / 2],
                P99 = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.99f))],
                Low = 1000f / sorted.Skip(sorted.Length - slowest).Average(), Worst = sorted[sorted.Length - 1],
            };
        }

        // The game as it is without Glider: every fix that can be undone is, until Restore.
        private static void SwitchOff()
        {
            switched = Optimizations.All.Where(o => o.Running && o.CanSwitchOff).ToList();
            foreach (var o in switched) o.Switch(false);
        }

        private static void Restore()
        {
            if (switched == null) return;
            foreach (var o in switched) if (o.Enabled.Value) o.Switch(true);
            switched = null;
        }

        private static bool Down(ConfigEntry<KeyCode> key) => key.Value != KeyCode.None && Input.GetKeyDown(key.Value);
    }
}
