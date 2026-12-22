using System;
using System.Diagnostics;
using Glider.Fixes;
using UnityEngine;

namespace GliderProbe
{
    // Wait bench (BepInEx/config/gliderprobe.wait): standing still, uncapped. Which part of the wait at the start
    // of each frame costs the time (the frame-queue semaphore, the swap chain's sync time, its refresh rate), and
    // what each remedy of Glider's PresentWait gains. The frame rate on screen is counted from the engine's own
    // present counter, not from the main thread, which can run ahead. Ends with two resolution switches, which
    // the first version of PresentWait broke.
    internal sealed partial class Probe
    {
        // Resolution switch test (gliderprobe.res = untouched game, gliderprobe.resfix = PresentWait with 1 extra
        // frame): windowed 1600x900, then back to what it was. Each step logs the mode a few seconds later.
        private void PlanRes(bool fix)
        {
            float T() => Time.realtimeSinceStartup - phaseStart;
            if (fix) { Log("res: PresentWait " + (PresentWait.Install() ? "installed" : PresentWait.Status)); PresentWait.ExtraFrames = 1; }
            int rw = Screen.width, rh = Screen.height; var mode = Screen.fullScreenMode;
            Log($"res: start {rw}x{rh} {mode}, fix={fix}");
            (int w, int h, FullScreenMode m)[] steps = { (1600, 900, FullScreenMode.Windowed), (rw, rh, mode), (1280, 720, FullScreenMode.Windowed), (rw, rh, mode) };
            foreach (var (w, h, m) in steps)
            {
                bool asked = false, logged = false;
                phases.Add(new Phase { Name = $"res: {w}x{h} {m}", Seconds = 8f, Apply = () =>
                {
                    QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
                    if (!asked && T() > 1f) { asked = true; Log("  asking"); Screen.SetResolution(w, h, m); }
                    if (!logged && T() > 6f) { logged = true; PresentWait.Counters(out long a, out long b); Log($"  now {Screen.width}x{Screen.height} {Screen.fullScreenMode}; waits-presents {a - b}"); }
                } });
            }
        }

        private void PlanWait()
        {
            float T() => Time.realtimeSinceStartup - phaseStart;
            if (!PresentWait.Install()) { Log("wait: PresentWait not installed: " + PresentWait.Status); }
            Log($"wait: {PresentWait.Status}, maxQueuedFrames={QualitySettings.maxQueuedFrames}, {Screen.width}x{Screen.height} {Screen.fullScreenMode}");
            long w0 = 0, p0 = 0, t0 = 0; int ahead = 0, aheadMax = 0, samples = 0;
            // extra only goes up: PresentWait never takes frames back.
            void Set(int extra)
            {
                QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
                if (extra > PresentWait.ExtraFrames) PresentWait.ExtraFrames = extra;
                PresentWait.Measure = true;
                if (PresentWait.Counters(out long w, out long p))
                {
                    if (t0 == 0 || T() < 0.05f) { w0 = w; p0 = p; t0 = Stopwatch.GetTimestamp(); PresentWait.ResetStats(); ahead = aheadMax = samples = 0; }
                    int a = (int)(w - p); ahead += a; samples++; if (a > aheadMax) aheadMax = a;
                }
            }
            void End()
            {
                if (!PresentWait.Counters(out long w, out long p)) return;
                double sec = (Stopwatch.GetTimestamp() - t0) / (double)Stopwatch.Frequency;
                long c = PresentWait.Calls;
                Log($"  ON SCREEN {(p - p0) / sec:0.0} fps (main thread {(w - w0) / sec:0.0}); frames ahead avg {(samples > 0 ? ahead / (float)samples : 0):0.00} max {aheadMax}; wait {(c > 0 ? PresentWait.TicksSemaphore * 1000.0 / Stopwatch.Frequency / c : 0):0.000} ms/frame; extra frames {PresentWait.ExtraFrames}");
                t0 = 0;
            }
            void Add(string name, int extra, float seconds = 12f) =>
                phases.Add(new Phase { Name = "wait: " + name, Seconds = seconds, Apply = () => Set(extra), End = End });
            void Switch(string name, int w, int h, FullScreenMode m)
            {
                bool asked = false, logged = false;
                phases.Add(new Phase { Name = "wait: " + name, Seconds = 8f, Apply = () =>
                {
                    Set(0);
                    if (!asked && T() > 1f) { asked = true; Log("  asking"); Screen.SetResolution(w, h, m); }
                    if (!logged && T() > 6f) { logged = true; Log($"  now {Screen.width}x{Screen.height} {Screen.fullScreenMode}"); }
                }, End = End });
            }
            int rw = Screen.width, rh = Screen.height; var mode = Screen.fullScreenMode;
            Add("settle", 0, 60f);
            Add("normal", 0); Add("normal", 0); Add("normal", 0);
            Add("1 extra frame", 1); Add("1 extra frame", 1); Add("1 extra frame", 1);
            Switch("switch to 1600x900 windowed", 1600, 900, FullScreenMode.Windowed);
            Add("1 extra frame, windowed", 1);
            Switch($"switch back to {rw}x{rh} {mode}", rw, rh, mode);
            Add("1 extra frame, after the switches", 1); Add("1 extra frame, after the switches", 1);
            Add("2 extra frames", 2); Add("2 extra frames", 2);
            Switch("switch to 1280x720 windowed (2 extra)", 1280, 720, FullScreenMode.Windowed);
            Switch($"switch back to {rw}x{rh} {mode} (2 extra)", rw, rh, mode);
            Add("2 extra frames, after the switches", 2);
        }
    }
}
