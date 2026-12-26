using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Unity.IL2CPP;
using Glider;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace GliderProbe
{
    // Test of SpreadEffectWarmUp (--mode effects), standing still: effects that start warm are started again, once with
    // the fix and once the engine's way, and have to end up with as many particles in as much space. One is cut short by
    // switching the fix off. Nothing may be left hidden or paused.
    internal sealed unsafe partial class Probe
    {
        private void PlanEffects()
        {
            float T() => Time.realtimeSinceStartup - phaseStart;
            void Check(string what, bool ok, string detail = "") => Log($"{(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? ": " + detail : "")}");
            var config = ((BasePlugin)IL2CPPChainloader.Instance.Plugins[GliderPlugin.Guid].Instance).Config;
            void Fix(bool on) { if (config.TryGetEntry<bool>("Streaming", "SpreadEffectWarmUp", out var e)) e.Value = on; else throw new Exception("no setting Streaming.SpreadEffectWarmUp"); }
            var hiddenCall = IL2CPP.il2cpp_resolve_icall("UnityEngine.Renderer::get_forceRenderingOff");
            bool Hidden(Renderer r) => hiddenCall != IntPtr.Zero && r != null && ((delegate* unmanaged[Cdecl]<IntPtr, byte>)hiddenCall)(r.Pointer) != 0;
            void Restart(ParticleSystem s) { s.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear); s.Play(false); }
            bool Close(float a, float b, float share, float slack) => Math.Abs(a - b) <= Math.Max(a, b) * share + slack;

            var chosen = new List<ParticleSystem>();
            int spread = 0, engines = 0;

            phases.Add(new Phase { Name = "effects: find", Seconds = 4f, Apply = () =>
            {
                if (chosen.Count > 0 || T() < 3f) return;
                QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
                Fix(true);
                var eye = Camera.main.transform.position;
                var all = UnityEngine.Object.FindObjectsOfType<ParticleSystem>().Where(s => s.isPlaying && s.main.prewarm && s.main.loop && s.gameObject.activeInHierarchy
                                                                                          && s.GetComponent<ParticleSystemRenderer>() != null).ToArray();
                foreach (var group in all.GroupBy(s => s.name).OrderBy(g => g.Key))
                    chosen.AddRange(group.OrderBy(s => (s.transform.position - eye).sqrMagnitude).Take(group.Key.StartsWith("Smoke") ? 3 : 1));
                if (chosen.Count > 16) chosen.RemoveRange(16, chosen.Count - 16);
                Log($"  {all.Length} effects that start warm are running, {chosen.Count} kinds tested; hidden can{(hiddenCall != IntPtr.Zero ? "" : "'t")} be read; the engine's step is {Time.fixedDeltaTime * 1000f:0.0} ms");
                Check("effects to test", chosen.Count >= 3, string.Join(", ", chosen.Select(s => s.name)));
                foreach (var w in UnityEngine.Object.FindObjectsOfType<WindZone>())
                    Log($"  wind zone {w.name}: {w.mode}, main {w.windMain:0.##}, turbulence {w.windTurbulence:0.##}, pulse {w.windPulseMagnitude:0.##} at {w.windPulseFrequency:0.###}, active {w.gameObject.activeInHierarchy}");
                foreach (var s in chosen)
                {
                    var parts = new List<string>();
                    if (s.externalForces.enabled) parts.Add($"wind x{s.externalForces.multiplier:0.##}");
                    if (s.noise.enabled) parts.Add("noise");
                    if (s.velocityOverLifetime.enabled) parts.Add("velocity");
                    if (s.limitVelocityOverLifetime.enabled) parts.Add("speed limit");
                    if (s.inheritVelocity.enabled) parts.Add("inherited velocity");
                    if (s.forceOverLifetime.enabled) parts.Add("force");
                    if (s.collision.enabled) parts.Add("collision");
                    if (s.trails.enabled) parts.Add("trails");
                    Log($"  {s.name} ({s.main.startLifetimeMultiplier:0.#} s): {s.main.simulationSpace}, gravity {s.main.gravityModifierMultiplier:0.##}, loop of {s.main.duration:0.#} s, speed {s.main.simulationSpeed:0.##}; {string.Join(", ", parts)}");
                }
                // One phase each, added now that they are known.
                int at = phases.FindIndex(p => p.Name == "effects: find") + 1;
                foreach (var s in chosen) phases.Insert(at++, One(s));
                if (chosen.Count > 0) phases.Insert(at++, CutShort(chosen.OrderByDescending(s => s.main.startLifetimeMultiplier).First()));
                if (chosen.Count > 0 && System.Environment.GetEnvironmentVariable("GLIDER_PROBE_EFFECTS_LONG") == "1") phases.Insert(at++, Settled(chosen.OrderByDescending(s => s.main.startLifetimeMultiplier).First()));
            } });

            Phase One(ParticleSystem s)
            {
                // Twice with the fix and twice the engine's way, in turns: two starts of the same kind differ too.
                int stage = 0, round = 0, frame0 = 0, frames = 0, took = 0, first = 0;
                bool paused = false, hid = false;
                float since = 0f, distance = 0f, seconds = 0f;
                double engineMs = 0;
                var with = new int[2]; var without = new int[2];
                var sizeWith = new float[2]; var sizeWithout = new float[2];
                var middleWith = new Vector3[2]; var middleWithout = new Vector3[2];
                var renderer = s.GetComponent<ParticleSystemRenderer>();
                string name = s.name;
                return new Phase { Name = "effects: " + name, Seconds = 10f, Apply = () =>
                {
                    if (s == null || renderer == null) { if (stage < 9) { stage = 9; Log($"  {name}: gone"); } return; }
                    switch (stage)
                    {
                        case 0:
                            if (T() < 0.3f) return;
                            distance = Vector3.Distance(s.transform.position, Camera.main.transform.position);
                            Fix(true);
                            Restart(s);
                            if (round == 0) first = s.particleCount;
                            frame0 = Time.frameCount; since = T(); stage = 1;
                            return;
                        case 1:     // until it runs again, or two seconds
                            if (s.isPaused) paused = true;
                            if (Hidden(renderer)) hid = true;
                            if ((s.isPaused || Hidden(renderer)) && T() - since < 3f) return;
                            took = Time.frameCount - frame0;
                            if (s.isPaused || Hidden(renderer)) Check($"{name}: there within a second", false, $"still under way after {T() - since:0.0} s and {took} frames");
                            else if (round == 0) seconds = T() - since;
                            if (round == 0) frames = took;
                            with[round] = s.particleCount; sizeWith[round] = renderer.bounds.size.magnitude; middleWith[round] = renderer.bounds.center;
                            if (round == 0) Log($"    {name}: middle of the particles from the effect, with the fix {renderer.bounds.center - s.transform.position}");
                            // the engine's way, looked at as many frames after the start
                            Fix(false);
                            long before = System.Diagnostics.Stopwatch.GetTimestamp();
                            Restart(s);
                            engineMs = Math.Max(engineMs, (System.Diagnostics.Stopwatch.GetTimestamp() - before) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                            Fix(true);
                            frame0 = Time.frameCount; stage = 2;
                            return;
                        case 2:
                            if (Time.frameCount - frame0 < took) return;
                            without[round] = s.particleCount; sizeWithout[round] = renderer.bounds.size.magnitude; middleWithout[round] = renderer.bounds.center;
                            if (round == 0) Log($"    {name}: middle of the particles from the effect, the engine's way {renderer.bounds.center - s.transform.position}");
                            if (++round < 2) { stage = 0; return; }
                            stage = 3;
                            bool engine = !paused && first >= without[0] * 0.7f && without[0] > 3;       // (one that starts others: left to the engine)
                            bool unseen = without[0] == 0 && without[1] == 0 && !renderer.isVisible;     // (the engine leaves it empty until it is seen)
                            if (engine) engines++; else spread++;
                            float size = Math.Max(Math.Max(sizeWith[0], sizeWith[1]), Math.Max(sizeWithout[0], sizeWithout[1]));
                            float apart = Vector3.Distance((middleWith[0] + middleWith[1]) * 0.5f, (middleWithout[0] + middleWithout[1]) * 0.5f);
                            float own = Vector3.Distance(middleWithout[0], middleWithout[1]);
                            Log($"  {name}, {distance:0} m away, {s.main.startLifetimeMultiplier:0.#} s of life: {(engine ? "the engine's own" : $"{first} particles at the start, {frames} frame(s) and {seconds:0.00} s instead of one of {engineMs:0.00} ms")}; "
                                + $"with the fix {with[0]} and {with[1]} particles in {sizeWith[0]:0.0} and {sizeWith[1]:0.0} m, the engine's way {without[0]} and {without[1]} in {sizeWithout[0]:0.0} and {sizeWithout[1]:0.0} m; "
                                + $"middles {apart:0.0} m apart (the engine's own two: {own:0.0} m){(unseen ? "; out of sight, where the engine leaves it empty" : "")}");
                            if (!unseen)
                            {
                                // (gusts and bursts: two starts of one kind may differ a lot, so it is the ranges that have to meet)
                                Check($"{name}: as many particles as the engine's way gives", Math.Max(with[0], with[1]) * 1.2f + 4f >= Math.Min(without[0], without[1]) && Math.Max(without[0], without[1]) * 1.2f + 4f >= Math.Min(with[0], with[1]));
                                // As large and at the same place, give or take what two starts of the engine differ by.
                                bool overlap = Math.Max(sizeWith[0], sizeWith[1]) * 1.25f + 1f >= Math.Min(sizeWithout[0], sizeWithout[1]) && Math.Max(sizeWithout[0], sizeWithout[1]) * 1.25f + 1f >= Math.Min(sizeWith[0], sizeWith[1]);
                                Check($"{name}: in as much space", overlap);
                                Check($"{name}: at the same place", apart <= Math.Max(0.25f * size, 2f * own) + 1f, $"{apart:0.0} m of {size:0.0} m");
                            }
                            if (!engine && distance >= 60f && Math.Max(with[0], without[0]) > 20) Check($"{name}: started empty and unseen", first <= Math.Max(with[0], without[0]) * 0.2f + 2 && paused && (hid || hiddenCall == IntPtr.Zero), $"{first} at the start, paused {paused}, hidden {hid}");
                            if (!engine && distance < 60f) Check($"{name}: near, so at once", frames <= 1, $"{frames} frames");
                            if (!engine && distance >= 60f) Check($"{name}: there within a second", seconds <= 1f, $"{seconds:0.00} s");
                            return;
                        case 3:
                            if (T() - since < 3f) return;
                            Check($"{name}: runs and is shown afterwards", s.isPlaying && !s.isPaused && !Hidden(renderer), $"playing {s.isPlaying}, paused {s.isPaused}, hidden {Hidden(renderer)}");
                            stage = 9;
                            return;
                    }
                } };
            }

            Phase CutShort(ParticleSystem s)
            {
                int stage = 0, first = 0;
                var renderer = s.GetComponent<ParticleSystemRenderer>();
                string name = s.name;
                return new Phase { Name = "effects: cut short", Seconds = 4f, Apply = () =>
                {
                    if (s == null || renderer == null) return;
                    switch (stage)
                    {
                        case 0:
                            if (T() < 0.3f) return;
                            Fix(true); Restart(s);
                            first = s.particleCount; stage = 1;
                            return;
                        case 1:     // the frame after: under way, and now the fix is switched off
                            bool under = s.isPaused;
                            Fix(false);
                            int cut = s.particleCount;
                            float cutSize = renderer.bounds.size.magnitude; var cutMiddle = renderer.bounds.center - s.transform.position;
                            bool shown = !Hidden(renderer), runs = s.isPlaying && !s.isPaused;
                            Restart(s);
                            int engine = s.particleCount;
                            float engineSize = renderer.bounds.size.magnitude; var engineMiddle = renderer.bounds.center - s.transform.position;
                            Fix(true);
                            Check($"{name}: switching the fix off finishes what is under way", under && runs && shown && Close(cut, engine, 0.2f, 4f),
                                  $"{first} at the start, under way {under}; after switching off {cut} particles in {cutSize:0.0} m around {cutMiddle}, the engine's way {engine} in {engineSize:0.0} m around {engineMiddle}; runs {runs}, shown {shown}");
                            stage = 2;
                            return;
                    }
                } };
            }

            // What the largest one looks like once every particle was born while it ran (GLIDER_PROBE_EFFECTS_LONG=1): started
            // the engine's way and with the fix, each left alone for longer than its particles live.
            Phase Settled(ParticleSystem s)
            {
                int stage = 0;
                float life = s.main.startLifetimeMultiplier / Math.Max(0.01f, s.main.simulationSpeed) + 6f, at = 0f;
                var renderer = s.GetComponent<ParticleSystemRenderer>();
                string name = s.name;
                var sizes = new float[4]; var middles = new Vector3[4]; var counts = new int[4];
                void Note(int i) { sizes[i] = renderer.bounds.size.magnitude; middles[i] = renderer.bounds.center - s.transform.position; counts[i] = s.particleCount; }
                void Pause(bool on) { if (config.TryGetEntry<bool>("Rendering", "PauseUnseenParticles", out var e)) e.Value = on; }
                return new Phase { Name = "effects: settled", Seconds = 2f * life + 8f, Apply = () =>
                {
                    if (s == null || renderer == null) return;
                    switch (stage)
                    {
                        case 0:
                            if (T() < 0.3f) return;
                            Pause(false); Fix(false); Restart(s); Fix(true); Note(0); at = T(); stage = 1;
                            return;
                        case 1:
                            if (T() - at < life) return;
                            Note(1); Restart(s); at = T(); stage = 2;
                            return;
                        case 2:
                            if (s.isPaused || Hidden(renderer)) return;
                            Note(2); at = T(); stage = 3;
                            return;
                        case 3:
                            if (T() - at < life) return;
                            Note(3); Pause(true); stage = 4;
                            Log($"  {name}: the engine's way {counts[0]} particles in {sizes[0]:0.0} m around {middles[0]}, {life:0} s later {counts[1]} in {sizes[1]:0.0} m around {middles[1]}; "
                                + $"with the fix {counts[2]} in {sizes[2]:0.0} m around {middles[2]}, {life:0} s later {counts[3]} in {sizes[3]:0.0} m around {middles[3]}");
                            Check($"{name}: looks the same once it has run for a while, whichever way it started", Close(sizes[1], sizes[3], 0.3f, 2f) && Vector3.Distance(middles[1], middles[3]) <= 0.3f * Math.Max(sizes[1], sizes[3]) + 2f,
                                  $"{sizes[1]:0.0} and {sizes[3]:0.0} m, middles {Vector3.Distance(middles[1], middles[3]):0.0} m apart");
                            return;
                    }
                } };
            }

            phases.Add(new Phase { Name = "effects: afterwards", Seconds = 3f, Apply = () =>
            {
                if (T() < 2f || chosen.Count == 0) return;
                var left = UnityEngine.Object.FindObjectsOfType<ParticleSystemRenderer>().Where(Hidden).Select(r => r.name).ToArray();
                Check("no effect is left hidden", left.Length == 0, string.Join(", ", left.Take(8)));
                Check("the fix spread some and still runs", spread >= 3 && GliderPlugin.Find("SpreadEffectWarmUp") is { Running: true, Error: null }, $"{spread} spread, {engines} the engine's own; {GliderPlugin.Find("SpreadEffectWarmUp")?.Status}");
                foreach (var o in GliderPlugin.All.Where(o => o.Name == "SpreadEffectWarmUp" || o.Name == "PauseUnseenParticles")) Log($"  {o.Name}: {(o.Running ? "on" : "off")} {o.Status}");
                chosen.Clear();
            } });
        }
    }
}
