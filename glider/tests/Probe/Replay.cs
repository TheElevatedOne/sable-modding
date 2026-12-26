using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using Picnic;
using UnityEngine;

namespace GliderProbe
{
    // Route replay + hitch tracer. With BepInEx/config/gliderprobe.replay present, the probe flies Sable (noclip)
    // along a recorded route (gliderprobe.route.csv: t,x,y,z from Picnic's frame log) at the recorded speed, twice,
    // and for every frame over 22 ms writes what ran in it to gliderprobe/hitches.txt: the slowest PlayerLoop step,
    // the slowest coroutine steps and the streaming methods (terrain, prefab pool, scene containers, activation)
    // that took the most time in that frame.
    internal sealed partial class Probe
    {
        private bool replayMode, tracePatched;
        private readonly List<(float t, Vector3 p)> route = new List<(float, Vector3)>();
        private StreamWriter hitchLog;

        // Per-frame accumulation (main thread only), cleared at the start of every Update.
        private static bool frameTrace;
        private static readonly Dictionary<string, (long ticks, int calls)> FrameMethods = new Dictionary<string, (long, int)>();
        private static readonly Dictionary<string, (long ticks, long worst, int calls)> FrameSteps = new Dictionary<string, (long, long, int)>();
        private static readonly Dictionary<MethodBase, string> Keys = new Dictionary<MethodBase, string>();
        private static int mainThread;
        private long[] traceMarks;
        private int traceGc;
        private int hitchCount;

        private static string KeyOf(MethodBase m)
        {
            if (!Keys.TryGetValue(m, out var k)) Keys[m] = k = m.DeclaringType.Name + "." + m.Name;
            return k;
        }

        private static void FramePostfix(MethodBase __originalMethod, long __state)
        {
            if (!frameTrace || Environment.CurrentManagedThreadId != mainThread) return;
            long d = Stopwatch.GetTimestamp() - __state;
            var k = KeyOf(__originalMethod);
            FrameMethods.TryGetValue(k, out var v);
            FrameMethods[k] = (v.ticks + d, v.calls + 1);
        }

        internal static void FrameStep(MethodBase m, long d)
        {
            if (!frameTrace) return;
            var k = m.DeclaringType.FullName;
            FrameSteps.TryGetValue(k, out var v);
            FrameSteps[k] = (v.ticks + d, Math.Max(v.worst, d), v.calls + 1);
        }

        // Streaming code and engine calls it makes. All methods with a body, except trivial accessors.
        private static readonly string[] StreamingTypes =
        {
            "AbstractTerrainContainer", "MapMagicTerrainContainer", "TerrainDataContainer", "PrefabPoolManager",
            "SceneContainer", "SubSceneLoader",
        };

        private void PatchStreaming(Harmony harmony)
        {
            mainThread = Environment.CurrentManagedThreadId;
            var pre = new HarmonyMethod(typeof(Probe).GetMethod(nameof(Prefix), BindingFlags.NonPublic | BindingFlags.Static));
            var post = new HarmonyMethod(typeof(Probe).GetMethod(nameof(FramePostfix), BindingFlags.NonPublic | BindingFlags.Static));
            var asm = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "Assembly-CSharp");
            var targets = new List<MethodBase>();
            foreach (var name in StreamingTypes)
            {
                var t = asm.GetType(name);
                if (t == null) { Log("trace: no type " + name); continue; }
                foreach (var type in new[] { t }.Concat(t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)))
                {
                    if (type.ContainsGenericParameters || typeof(Delegate).IsAssignableFrom(type) || type.Name.Contains("d__") || type.Name == "__c") continue;
                    foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                    {
                        if (m.IsAbstract || m.ContainsGenericParameters || m.IsSpecialName) continue;
                        // Only the streaming work items (bool step(int, Stopwatch)): patching more crashed the game.
                        var ps = m.GetParameters();
                        if (ps.Length != 2 || ps[1].ParameterType.Name != "Stopwatch") continue;
                        if (m.Name is "Finalize" or "ToString" or "GetHashCode" or "Equals" || m.Name.StartsWith("get_") || m.Name.StartsWith("set_")) continue;
                        targets.Add(m);
                    }
                }
            }
            // Engine calls streaming uses a lot (activation, instancing, destruction).
            void Add(Type type, string name, params Type[] args)
            {
                try
                {
                    var m = args.Length > 0 ? AccessTools.Method(type, name, args) : AccessTools.Method(type, name);
                    if (m != null) targets.Add(m); else Log($"trace: no {type.Name}.{name}");
                }
                catch (Exception e) { Log($"trace: {type.Name}.{name}: {e.Message}"); }
            }
            var glider = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "Glider")?.GetType("Glider.GliderDriver");
            if (glider != null) Add(glider, "Update");
            int n = 0, failed = 0;
            using var patchLog = new StreamWriter(Path.Combine(OutDir, "patching.txt"));
            foreach (var m in targets.Distinct())
            {
                patchLog.WriteLine(m.DeclaringType.FullName + "." + m.Name); patchLog.Flush();
                try { harmony.Patch(m, pre, post); n++; }
                catch (Exception e) { failed++; if (failed <= 5) Log($"trace: cannot patch {m.DeclaringType.Name}.{m.Name}: {e.Message}"); }
            }
            Log($"trace: timing {n} streaming/engine methods ({failed} failed)");
        }

        private bool LoadRoute()
        {
            var file = Path.Combine(Paths.ConfigPath, "gliderprobe.route.csv");
            if (!File.Exists(file)) { Log("replay: no route file " + file); return false; }
            foreach (var line in File.ReadLines(file).Skip(1))
            {
                var c = line.Split(',');
                if (c.Length < 4) continue;
                float f(int i) => float.Parse(c[i], CultureInfo.InvariantCulture);
                route.Add((f(0), new Vector3(f(1), f(2), f(3))));
            }
            Log($"replay: route {route.Count} points, {route[route.Count - 1].t:0} s");
            return route.Count > 10;
        }

               // ---- route driver: rides the bike along the recorded route like a player would (no teleports). Steering
        // and throttle go to a virtual Xbox pad (tools/vpad.py, UDP) and, as a fallback, to Picnic.Control.

        private System.Net.Sockets.UdpClient pad;
        private int routeIdx;
        private Vector3 lastPos; private float slowFor, reverseUntil, nextDriveLog, nextUse;

        private void SendPad(float lx, float lt, float rt, float ly = 0f)
        {
            try
            {
                pad ??= new System.Net.Sockets.UdpClient();
                var msg = System.Text.Encoding.ASCII.GetBytes(string.Format(CultureInfo.InvariantCulture, "{0:0.000} {3:0.000} 0 0 {1:0.000} {2:0.000} 0", lx, lt, rt, ly));
                pad.Send(msg, msg.Length, "127.0.0.1", 47777);
            }
            catch (Exception e) { if (pad != null) { Log("pad send failed: " + e.Message); pad = null; } }
        }

        // (plain arithmetic: every call of the game's own Vector3 routines from here leaves 32 bytes of garbage behind,
        // and the replay asks for 600 distances a frame, which was two thirds of all garbage in a measured ride)
        private static float Flat(Vector3 a, Vector3 b) { float x = a.x - b.x, z = a.z - b.z; return MathF.Sqrt(x * x + z * z); }

        // Vector3.SignedAngle(from, to, up) of two directions on the ground, in degrees.
        private static float Turn(float fromX, float fromZ, float toX, float toZ) =>
            MathF.Atan2(fromZ * toX - fromX * toZ, fromX * toX + fromZ * toZ) * (180f / MathF.PI);

        private void DriveStep(float t)
        {
            bool driving = Player.MovementState == "DrivingState";
            if (!driving)
            {
                Control.Drive(0, 0);
                if (!Bike.Exists) return;
                var toBike = Bike.Position - Player.Position; toBike.y = 0;
                float d = toBike.magnitude;
                if (d > 2.5f && Camera.main != null)
                {
                    // Walk the path the player walked (recorded positions), straight to the bike only when close.
                    var here = Player.Position;
                    int bi = routeIdx; float bd = float.MaxValue;
                    for (int i = routeIdx; i < Math.Min(route.Count, routeIdx + 60); i++) { float dd = Flat(route[i].p, here); if (dd < bd) { bd = dd; bi = i; } }
                    routeIdx = bi;
                    int k = routeIdx; while (k < route.Count - 1 && Flat(route[k].p, here) < 3f) k++;
                    var dir = d < 6f ? toBike : route[k].p - here; dir.y = 0;
                    var cf = Camera.main.transform.forward; cf.y = 0;
                    float a = Vector3.SignedAngle(cf, dir, Vector3.up) * Mathf.Deg2Rad;
                    var stick = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
                    SendPad(stick.x, 0, 0, stick.y); Control.Move(stick);
                }
                else { SendPad(0, 0, 0); Control.Move(Vector2.zero); }
                if (Time.realtimeSinceStartup >= nextUse)
                {
                    nextUse = Time.realtimeSinceStartup + 3f;
                    if (d < 4f) Control.Tap("Use", 6);
                    Log($"  t={t:0} not driving, bike {d:0.0} m away{(d < 4f ? ": tap Use" : ": walking")} route {routeIdx} at {Player.Position}");
                }
                return;
            }
            var pos = Bike.Position;
            var fwd = Bike.Transform.forward; fwd.y = 0;
            // Progress along the route: nearest point a little ahead of the last one (or anywhere if lost).
            int best = routeIdx; float bestD = float.MaxValue;
            for (int i = routeIdx; i < Math.Min(route.Count, routeIdx + 120); i++) { float d = Flat(route[i].p, pos); if (d < bestD) { bestD = d; best = i; } }
            if (bestD > 80f) for (int i = 0; i < route.Count; i++) { float d = Flat(route[i].p, pos); if (d < bestD) { bestD = d; best = i; } }
            routeIdx = best;
            int j = routeIdx; while (j < route.Count - 1 && Flat(route[j].p, pos) < 18f) j++;
            var to = route[j].p - pos; to.y = 0;
            float angle = Vector3.SignedAngle(fwd, to, Vector3.up);
            float steer = Mathf.Clamp(angle / 30f, -1f, 1f);
            float throttle = Mathf.Abs(angle) > 70f ? 0.4f : 1f;
            float speed = Flat(pos, lastPos) / Mathf.Max(1e-3f, Time.unscaledDeltaTime); lastPos = pos;
            slowFor = speed < 1.5f ? slowFor + Time.unscaledDeltaTime : 0f;
            float now = Time.realtimeSinceStartup;
            if (slowFor > 3f && now > reverseUntil + 2f) { reverseUntil = now + 1.5f; Log($"  t={t:0} stuck at {pos}, reversing"); }
            if (now < reverseUntil) { SendPad(-steer, 1f, 0f); Control.Drive(0f, -steer); }
            else { SendPad(steer, 0f, throttle); Control.Drive(throttle, steer); }
            if (now >= nextDriveLog) { nextDriveLog = now + 10f; Log($"  t={t:0} route {routeIdx}/{route.Count} (recorded t={route[routeIdx].t:0}) off {bestD:0} m, {speed:0} m/s, steer {steer:0.00}"); }
        }

        private void PlanReplay()
        {
            route.Clear();
            if (!LoadRoute()) return;
            if (!tracePatched) { tracePatched = true; PatchStreaming(new Harmony("com.elevated.glider.probe.trace")); }
            hitchLog = new StreamWriter(Path.Combine(OutDir, "hitches.txt")) { AutoFlush = true };
            float duration = route[route.Count - 1].t;
            float phaseT() => Time.realtimeSinceStartup - phaseStart;
            void Uncapped() { QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; }
            bool setUp = false;
            phases.Add(new Phase { Name = "drive: unlock exploration, call the bike, mount", Seconds = 20f, Apply = () =>
            {
                Uncapped();
                if (!setUp) { setUp = true; Control.KeepInputActiveInBackground(); Cheats.UnlockExploration(); Log($"  abilities {Player.Abilities}, bike exists {Bike.Exists} at {Bike.Position}, player {Player.Position}"); }
                if (phaseT() > 2f) DriveStep(phaseT());
            } });
            phases.Add(new Phase { Name = $"drive: follow the recorded route ({duration:0} s as driven)", Seconds = duration + 30f, Moving = true, Apply = () =>
            {
                Uncapped();
                DriveStep(phaseT());
                if (routeIdx >= route.Count - 3 && phaseT() > 20f) { Log("  route end reached"); }
            } });
            phases.Add(new Phase { Name = "drive: stop", Seconds = 2f, Apply = () => { SendPad(0, 0, 0); Control.ReleaseAll(); } });
            frameTrace = true;
        }

 // Called first thing every Update: the data gathered since the previous Update belongs to the frame whose
        // length is this frame's unscaledDeltaTime.
        private void TraceHitch()
        {
            if (hitchLog == null) return;
            float ms = Time.unscaledDeltaTime * 1000f;
            int gc = GcCount();
            if (ms > 22f && phaseIndex >= 0 && current == null && traceMarks != null)
            {
                hitchCount++;
                double toMs(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
                var loop = Enumerable.Range(0, markerTicks.Length).Select(i => (name: markerNames[i], ms: toMs(markerTicks[i] - traceMarks[i])))
                    .OrderByDescending(x => x.ms).Take(3).Select(x => $"{x.name} {x.ms:0.0}");
                var steps = FrameSteps.OrderByDescending(k => k.Value.worst).Take(3).Select(k => $"{k.Key.Split('.').Last()} {toMs(k.Value.worst):0.0}/{toMs(k.Value.ticks):0.0}x{k.Value.calls}");
                var methods = FrameMethods.OrderByDescending(k => k.Value.ticks).Take(8).Select(k => $"{k.Key} {toMs(k.Value.ticks):0.0}x{k.Value.calls}");
                hitchLog.WriteLine($"[{phases[phaseIndex].Name.Split(':')[0]} t={Time.realtimeSinceStartup - phaseStart:0.0}] {ms:0.0} ms gc={gc - traceGc} at {Player.Position}");
                hitchLog.WriteLine("   loop: " + string.Join(" | ", loop));
                hitchLog.WriteLine("   coroutines: " + string.Join(" | ", steps));
                hitchLog.WriteLine("   methods: " + string.Join(" | ", methods));
            }
            traceGc = gc;
            if (instrumented) { traceMarks ??= new long[markerTicks.Length]; Array.Copy(markerTicks, traceMarks, markerTicks.Length); }
            FrameMethods.Clear();
            FrameSteps.Clear();
        }
    }
}
