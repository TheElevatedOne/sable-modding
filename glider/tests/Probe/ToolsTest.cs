using System;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using Glider;
using Glider.Tools;
using UnityEngine;

namespace GliderProbe
{
    // Test of Glider's own tools (--mode tools): the overlay (with a picture), every preset, and the comparison with
    // Glider switched off, all standing still. Everything has to be running again afterwards.
    internal sealed partial class Probe
    {
        private void PlanTools()
        {
            float T() => Time.realtimeSinceStartup - phaseStart;
            void Check(string what, bool ok, string detail = "") => Log($"{(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? ": " + detail : "")}");
            var config = ((BasePlugin)IL2CPPChainloader.Instance.Plugins[GliderPlugin.Guid].Instance).Config;
            T Get<T>(string section, string key) => config.TryGetEntry<T>(section, key, out var e) ? e.Value : throw new Exception($"no setting {section}.{key}");
            void Set<T>(string section, string key, T value) { if (config.TryGetEntry<T>(section, key, out var e)) e.Value = value; else throw new Exception($"no setting {section}.{key}"); }
            void Once(string name, float seconds, params (float at, Action what)[] steps)
            {
                int next = 0;
                phases.Add(new Phase { Name = name, Seconds = seconds, Apply = () =>
                {
                    while (next < steps.Length && T() >= steps[next].at)
                    {
                        try { steps[next].what(); }
                        catch (Exception e) { Check(name, false, e.Message); }
                        next++;
                    }
                } });
            }
            void Fixes(string when)
            {
                var broken = GliderPlugin.All.Where(o => o.Error != null).Select(o => $"{o.Name} ({o.Error})").ToArray();
                Check($"{when}: no fix failed", broken.Length == 0, string.Join(", ", broken));
                var wrong = GliderPlugin.All.Where(o => o.Enabled.Value != o.Running).Select(o => o.Name).ToArray();
                Check($"{when}: every fix that is on runs, no other", wrong.Length == 0, string.Join(", ", wrong));
            }

            Once("tools: overlay", 9f,
                (1f, () => { QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; Set("Tools", "ShowOverlay", true); }),
                (7f, () => { foreach (var o in GliderPlugin.All) Log($"  {o.Name}: {(o.Running ? "on" : "off")} {o.Status}"); Fixes("at the start"); Picture("overlay"); }));

            foreach (var name in Presets.Names.Where(n => n != Presets.Custom).Reverse())
                Once("tools: preset " + name, 9f,
                    (0f, () => Presets.Apply(name)),
                    (6f, () =>
                    {
                        Check("preset " + name, Presets.Current == name, Presets.Current);
                        Fixes(name);
                        bool slow = name != "Default";
                        Check($"{name}: smaller shadow map or not", Get<bool>("Rendering", "SmallerShadowMap") == slow);
                        var map = Resources.FindObjectsOfTypeAll<RenderTexture>().FirstOrDefault(t => t.name.StartsWith("CustomShadowMap"));
                        Log($"  shadow map {(map != null ? map.width : 0)}, step {Time.fixedDeltaTime * 1000f:0.0} ms, largest step {Time.maximumDeltaTime * 1000f:0} ms");
                    }),
                    (7f, () => Picture("preset-" + name.Replace(' ', '-').ToLowerInvariant())));

            Once("tools: one setting changed", 3f,
                (0f, () => Set("Streaming", "StreamingCapMs", 2.5f)),
                (1f, () => Check("a changed setting makes the preset Custom", Presets.Current == Presets.Custom, Presets.Current)),
                (2f, () => Presets.Apply("Default")));

            // The switch for Glider as a whole: off while playing, the preset stays what it was, and on again.
            Once("tools: Glider off and on", 12f,
                (0f, () => Set("General", "Enabled", false)),
                (4f, () =>
                {
                    Check("Glider off: every fix that can be undone is off", GliderPlugin.All.Where(o => o.CanSwitchOff).All(o => !o.Running),
                        string.Join(", ", GliderPlugin.All.Where(o => o.CanSwitchOff && o.Running).Select(o => o.Name)));
                    Check("Glider off: the fixes keep their settings", Presets.Current == "Default", Presets.Current);
                    Check("Glider off: no fix failed", GliderPlugin.All.All(o => o.Error == null), string.Join(", ", GliderPlugin.All.Where(o => o.Error != null).Select(o => o.Name)));
                    Picture("glider-off");
                }),
                (5f, () => Set("Streaming", "FastPathLoading", false)),
                (6f, () => Set("Streaming", "FastPathLoading", true)),
                (7f, () => Check("Glider off: a fix switched on by itself stays off", GliderPlugin.All.Where(o => o.CanSwitchOff).All(o => !o.Running))),
                (8f, () => Set("General", "Enabled", true)),
                (11f, () => Fixes("Glider on again")));

            Once("tools: compare", 40f,
                (0f, () => { Set("Tools", "BenchmarkSeconds", 10f); Measure.Start(true); Check("measuring", Measure.Busy); }),
                (18f, () => Check("Glider is off for the second half", GliderPlugin.All.Where(o => o.CanSwitchOff).All(o => !o.Running),
                    string.Join(", ", GliderPlugin.All.Where(o => o.CanSwitchOff && o.Running).Select(o => o.Name)))),
                (36f, () => { Check("comparison finished", !Measure.Busy && Measure.Last != null, Measure.Last ?? "no result"); Fixes("after the comparison"); Picture("compared"); }));

            Once("tools: overlay off", 3f, (0f, () => Set("Tools", "ShowOverlay", false)), (2f, () => Picture("overlay-off")));
        }
    }
}
