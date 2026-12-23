using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace GliderProbe
{
    // Fix bench (GLIDER_PROBE_MODE=ab): standing still, uncapped, each item of GLIDER_PROBE_AB (comma separated) off and
    // on in turns, GLIDER_PROBE_ROUNDS times (default 3), GLIDER_PROBE_SECONDS each (default 6). An item is the config
    // name of one of Glider's optimizations or the name of an experiment in Experiments below. Ends with one line per
    // item: the medians of both sides and the difference. GLIDER_PROBE_TRAVEL (comma separated fast travel destinations)
    // does it at each of those places instead of where the save starts.
    internal sealed partial class Probe
    {
        // Things to try that are no optimization (yet): name -> switch.
        private static readonly Dictionary<string, Action<bool>> Experiments = new Dictionary<string, Action<bool>>(StringComparer.OrdinalIgnoreCase);

        private static bool? gliderThere;

        // Turns one of Glider's optimizations on or off (config name or class name). Does nothing without Glider.
        private static bool SetFix(string name, bool on)
        {
            gliderThere ??= AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "Glider");
            return gliderThere.Value && SwitchFix(name, on);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool SwitchFix(string name, bool on)
        {
            var fix = Glider.GliderPlugin.Find(name);
            fix?.Switch(on);
            return fix != null;
        }

        // One line per optimization: what it says about itself.
        private static string FixStatus()
        {
            gliderThere ??= AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "Glider");
            return gliderThere.Value ? ReadStatus() : "no Glider";
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadStatus() => $"Glider {Glider.GliderDriver.CostMs:0.000} ms/frame: " + string.Join("; ", Glider.GliderPlugin.All.Select(o => $"{o.Name} {(o.Running ? "on" : "off")}{(o.Error != null ? " ERROR " + o.Error : "")} [{o.Status}]"));

        // What Glider's own work cost since the last call.
        private static string FixCosts(int frames)
        {
            gliderThere ??= AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "Glider");
            return gliderThere.Value ? ReadCosts(frames) : "no Glider";
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadCosts(int frames) =>
            $"{Glider.GliderDriver.Costs(frames)}; streaming jobs waited or worked for {Glider.Fixes.StreamingFrameCap.JobSeconds:0.0} s in all";

        private void PlanFixes()
        {
            string Env(string n, string fallback) => Environment.GetEnvironmentVariable(n) is string s && s.Length > 0 ? s : fallback;
            var items = Env("GLIDER_PROBE_AB", "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToArray();
            int rounds = int.Parse(Env("GLIDER_PROBE_ROUNDS", "3"));
            float seconds = float.Parse(Env("GLIDER_PROBE_SECONDS", "6"), System.Globalization.CultureInfo.InvariantCulture);
            float settle = float.Parse(Env("GLIDER_PROBE_SETTLE", "40"), System.Globalization.CultureInfo.InvariantCulture);
            var medians = new Dictionary<string, List<float>[]>();
            var garbage = new Dictionary<string, List<float>[]>();
            void Uncapped() { QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; }
            void Set(string item, bool on)
            {
                if (Experiments.TryGetValue(item, out var experiment)) { experiment(on); return; }
                if (!SetFix(item, on)) Log("  no such fix: " + item);
            }
            var places = Env("GLIDER_PROBE_TRAVEL", "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).DefaultIfEmpty().ToArray();
            foreach (var place in places)
            {
                if (place != null) phases.Add(new Phase { Name = "ab: to " + place, Travel = place, Apply = Uncapped });
                phases.Add(new Phase { Name = "ab: settle", Seconds = settle, Apply = Uncapped, End = () => Log("  " + FixStatus()) });
                for (int r = 0; r < rounds; r++) foreach (var item in items) Pair(item, place, r);
            }
            void Pair(string item, string place, int r)
            {
                string key = place == null ? item : item + " @ " + place;
                foreach (bool on in new[] { false, true })
                {
                    bool applied = false;
                    Phase p = null;
                    p = new Phase
                    {
                        Name = $"ab: {key} {(on ? "ON" : "off")} r{r}", Seconds = seconds,
                        Apply = () => { Uncapped(); if (!applied) { applied = true; Set(item, on); } },
                        End = () =>
                        {
                            if (!medians.TryGetValue(key, out var m)) medians[key] = m = new[] { new List<float>(), new List<float>() };
                            var f = p.Frames.OrderBy(x => x).ToList();
                            m[on ? 1 : 0].Add(f[f.Count / 2]);
                            if (!garbage.TryGetValue(key, out var g)) garbage[key] = g = new[] { new List<float>(), new List<float>() };
                            g[on ? 1 : 0].Add(p.Garbage / 1024f / p.Frames.Count);
                        },
                    };
                    phases.Add(p);
                }
            }
            phases.Add(new Phase
            {
                Name = "ab: result", Seconds = 1f, Apply = Uncapped, End = () =>
                {
                    Log("  " + FixStatus());
                    foreach (var kv in medians)
                    {
                        float off = kv.Value[0].Average(), on = kv.Value[1].Average();
                        Log($"AB {kv.Key,-44} off {off:0.000} ms ({1000f / off:0} fps)  on {on:0.000} ms ({1000f / on:0} fps)  gain {off - on:+0.000;-0.000} ms {100f * (off / on - 1f):+0.0;-0.0}%   garbage {garbage[kv.Key][0].Average():0.0} -> {garbage[kv.Key][1].Average():0.0} KB per frame   [{string.Join(" ", kv.Value[0].Select(v => v.ToString("0.00")))} | {string.Join(" ", kv.Value[1].Select(v => v.ToString("0.00")))}]");
                    }
                },
            });
        }
    }
}
