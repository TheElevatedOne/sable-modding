using System;
using System.Linq;
using Picnic;
using UnityEngine;

namespace GliderProbe
{
    // Sky test (BepInEx/config/gliderprobe.sky): night sky shows pure white with Glider (user report). Sets the
    // time of day to day / dusk / night with Glider's fixes on, then with each fix off, and screenshots every
    // step ("(shot)" phases, taken by tools/run-auto.sh). Also lets the cycle run naturally through sunset.
    internal sealed partial class Probe
    {
        private static void SetFix(string type, bool on)
        {
            var t = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "Glider")?.GetType("Glider.Fixes." + type);
            if (t?.GetField("Active") is { } f) f.SetValue(null, on); else t?.GetProperty("Active")?.SetValue(null, on);
        }

        private void PlanSky()
        {
            float t0 = World.TimeOfDay;
            float scale = t0 > 1.01f ? 24f : 1f;
            Log($"sky: time of day now {t0}, cycle running {Cheats.DayNightCycleRunning}, scale {(scale > 1 ? "hours" : "0..1")}, skybox {RenderSettings.skybox?.name} shader {RenderSettings.skybox?.shader?.name}");
            void Uncapped() { QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; }
            void At(float frac, bool merge, bool sleep, bool freeze = true)
            {
                Uncapped();
                SetFix("MeshMerge", merge); SetFix("AnimatorSleep", sleep);
                if (freeze) { Cheats.DayNightCycleRunning = false; Cheats.TimeOfDay = frac * scale; }
            }
            bool tilted = false; float tiltUntil = 0f;
            void Tilt() { if (!tilted) { tilted = true; tiltUntil = Time.realtimeSinceStartup + 0.6f; } if (Time.realtimeSinceStartup < tiltUntil) Control.Look(new Vector2(0f, 0.6f)); else Control.Look(Vector2.zero); }
            // Natural sunset with the cycle running (about 1 game hour per real minute): 17.5 h -> ~21.5 h.
            bool started = false;
            for (int i = 0; i < 9; i++)
            {
                int k = i;
                phases.Add(new Phase { Name = $"sky natural sunset step {k} (shot)", Seconds = 17f, Apply = () =>
                {
                    Uncapped(); SetFix("MeshMerge", true); SetFix("AnimatorSleep", true); Tilt();
                    if (!started) { started = true; Cheats.DayNightCycleRunning = true; Cheats.TimeOfDay = 18.6f; }
                    if (Time.frameCount % 600 == 0) Log($"  time {World.TimeOfDay:0.00} skybox {RenderSettings.skybox?.name} ambient {RenderSettings.ambientLight}");
                } });
            }
            void Night(string name, bool merge, bool sleep) => phases.Add(new Phase { Name = $"sky after sunset: {name} (shot)", Seconds = 9f, Apply = () =>
                { Uncapped(); Tilt(); SetFix("MeshMerge", merge); SetFix("AnimatorSleep", sleep); if (Time.frameCount % 600 == 0) Log($"  time {World.TimeOfDay:0.00}"); } });
            Night("merge off", false, true);
            Night("animsleep off", true, false);
            Night("both off", false, false);
        }
    }
}
