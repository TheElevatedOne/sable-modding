using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using HarmonyLib;
using Picnic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GliderProbe
{
    // Record mode (BepInEx/config/gliderprobe.record): changes nothing in the game, only records while the user
    // plays. One CSV row per frame (gliderprobe/record-<time>.csv): frame time, GC, position, movement state,
    // camera, controller input (InControl active device), streaming budget, and what took time in that frame:
    // every PlayerLoop step, coroutine and streaming work item over 0.2 ms. Scene loads/unloads are logged as rows.
    internal sealed partial class Probe
    {
        private bool recordMode, recording;
        private StreamWriter rec;
        private long[] recMarks;
        private int recGc, recFrame, recScenes = -1;
        private float recStart, recFlush;
        private Vector3 recPos;
        private readonly StringBuilder sb = new StringBuilder(1024);

        private static readonly (string name, InControl.InputControlType type)[] Buttons =
        {
            ("A", InControl.InputControlType.Action1), ("B", InControl.InputControlType.Action2),
            ("X", InControl.InputControlType.Action3), ("Y", InControl.InputControlType.Action4),
            ("LB", InControl.InputControlType.LeftBumper), ("RB", InControl.InputControlType.RightBumper),
            ("LS", InControl.InputControlType.LeftStickButton), ("RS", InControl.InputControlType.RightStickButton),
            ("Back", InControl.InputControlType.Back), ("Start", InControl.InputControlType.Start),
            ("View", InControl.InputControlType.View), ("Menu", InControl.InputControlType.Menu),
            ("Up", InControl.InputControlType.DPadUp), ("Down", InControl.InputControlType.DPadDown),
            ("Left", InControl.InputControlType.DPadLeft), ("Right", InControl.InputControlType.DPadRight),
        };

        private void RecordUpdate()
        {
            if (!recording)
            {
                if (!Game.InGameplay || !Player.Exists) return;
                recording = true;
                Application.runInBackground = true;
                LogSettings();
                Instrument();
                if (!tracePatched) { tracePatched = true; PatchStreaming(new Harmony("com.elevated.glider.probe.trace")); }
                var file = Path.Combine(OutDir, "record-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".csv");
                rec = new StreamWriter(file, false, Encoding.ASCII, 1 << 16);
                rec.WriteLine("t,frame,ms,gc,x,y,z,speed,state,gameplay,camYaw,camPitch,lsx,lsy,rsx,rsy,lt,rt,buttons,device,avgDeltaMs,loop,coroutines,work");
                recStart = Time.realtimeSinceStartup;
                frameTrace = true;
                Log("recording to " + file);
                return;
            }
            float now = Time.realtimeSinceStartup;
            float ms = Time.unscaledDeltaTime * 1000f;
            int gc = GcCount();
            double toMs(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
            sb.Clear();
            var p = Player.Exists ? Player.Position : Vector3.zero;
            float speed = Vector3.Distance(p, recPos) / Mathf.Max(1e-4f, Time.unscaledDeltaTime); recPos = p;
            var cam = Camera.main != null ? Camera.main.transform.eulerAngles : Vector3.zero;
            sb.Append((now - recStart).ToString("0.0000")).Append(',').Append(recFrame++).Append(',').Append(ms.ToString("0.00")).Append(',').Append(gc - recGc).Append(',')
              .Append(p.x.ToString("0.0")).Append(',').Append(p.y.ToString("0.0")).Append(',').Append(p.z.ToString("0.0")).Append(',').Append(speed.ToString("0.0")).Append(',')
              .Append(Player.Exists ? Player.MovementState : "").Append(',').Append(Game.InGameplay ? 1 : 0).Append(',')
              .Append(cam.y.ToString("0")).Append(',').Append(cam.x.ToString("0")).Append(',');
            recGc = gc;
            string device = "";
            try
            {
                var d = InControl.InputManager.ActiveDevice;
                float v(InControl.InputControlType t) => d.GetControl(t).Value;
                sb.Append(v(InControl.InputControlType.LeftStickX).ToString("0.00")).Append(',').Append(v(InControl.InputControlType.LeftStickY).ToString("0.00")).Append(',')
                  .Append(v(InControl.InputControlType.RightStickX).ToString("0.00")).Append(',').Append(v(InControl.InputControlType.RightStickY).ToString("0.00")).Append(',')
                  .Append(v(InControl.InputControlType.LeftTrigger).ToString("0.00")).Append(',').Append(v(InControl.InputControlType.RightTrigger).ToString("0.00")).Append(',');
                bool first = true;
                foreach (var (name, type) in Buttons)
                    if (d.GetControl(type).IsPressed) { if (!first) sb.Append(' '); sb.Append(name); first = false; }
                if (Input.anyKey) sb.Append(first ? "" : " ").Append("key");
                device = d.Name;
            }
            catch { sb.Append(",,,,,,"); }
            sb.Append(',').Append(device?.Replace(',', ' ')).Append(',');
            var ft = FrameTimer.instance;
            sb.Append(ft != null ? (ft.averageDelta * 1000f).ToString("0.00") : "").Append(",\"");
            if (instrumented)
            {
                recMarks ??= (long[])markerTicks.Clone();
                bool first = true;
                for (int i = 0; i < markerTicks.Length; i++)
                {
                    double d = toMs(markerTicks[i] - recMarks[i]);
                    if (d >= 0.2) { if (!first) sb.Append(';'); sb.Append(markerNames[i]).Append('=').Append(d.ToString("0.00")); first = false; }
                }
                Array.Copy(markerTicks, recMarks, markerTicks.Length);
            }
            sb.Append("\",\"");
            sb.Append(string.Join(";", FrameSteps.Where(k => toMs(k.Value.ticks) >= 0.2).OrderByDescending(k => k.Value.ticks)
                .Select(k => $"{k.Key.Split('.').Last()}={toMs(k.Value.ticks):0.00}/{toMs(k.Value.worst):0.00}x{k.Value.calls}")));
            sb.Append("\",\"");
            sb.Append(string.Join(";", FrameMethods.Where(k => toMs(k.Value.ticks) >= 0.1).OrderByDescending(k => k.Value.ticks)
                .Select(k => $"{k.Key}={toMs(k.Value.ticks):0.00}x{k.Value.calls}")));
            sb.Append('"');
            rec.WriteLine(sb.ToString());
            FrameMethods.Clear();
            FrameSteps.Clear();
            if (SceneManager.sceneCount != recScenes)
            {
                recScenes = SceneManager.sceneCount;
                var names = Enumerable.Range(0, recScenes).Select(i => SceneManager.GetSceneAt(i)).Where(s => s.isLoaded).Select(s => s.name);
                rec.WriteLine($"#scenes {now - recStart:0.000} {string.Join(";", names)}");
            }
            if (now - recFlush > 1f) { recFlush = now; rec.Flush(); }
        }
    }
}
