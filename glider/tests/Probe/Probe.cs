using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Picnic;
using UnityEngine;
using UnityEngine.Rendering;

namespace GliderProbe
{
    // Not shipped. Once gameplay starts and Sable stands still, measures frame times in phases with suspects
    // switched off one at a time, times suspect methods, logs settings, scene counts and the native addresses
    // of suspect methods, then quits to the title and quits the game. Results: BepInEx/gliderprobe/results.txt
    [BepInPlugin("com.elevated.glider.probe", "GliderProbe", "0.1.0")]
    [BepInDependency(PicnicPlugin.Guid)]
    public sealed class ProbePlugin : BasePlugin
    {
        public override void Load()
        {
            Probe.Instance.Init(this);
            if (File.Exists(Path.Combine(Paths.ConfigPath, "gliderprobe.paths"))) Probe.WatchPaths();
            AddComponent<ProbeBehaviour>();
        }
    }

    internal sealed class ProbeBehaviour : MonoBehaviour
    {
        public ProbeBehaviour(IntPtr ptr) : base(ptr) { }
        private void Update() => Probe.Instance.Update();
        private void LateUpdate() => Probe.Instance.LateUpdate();
        private void FixedUpdate() => Probe.Instance.FixedSteps++;
    }

    internal sealed partial class Probe
    {
        internal static readonly Probe Instance = new Probe();
        private static readonly string OutDir = Path.Combine(Paths.BepInExRootPath, "gliderprobe");
        private readonly List<string> lines = new List<string>();

        internal int FixedSteps;

        // ---- method timers

        internal static readonly Dictionary<string, Timer> Timers = new Dictionary<string, Timer>();
        internal sealed class Timer { public long Ticks; public int Calls; }

        private static readonly (Type type, string method, Type[] args)[] Timed =
        {
            (typeof(MiddenRenderPipelineInstance), "Render", new[] { typeof(ScriptableRenderContext), typeof(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Camera>) }),
            (typeof(MiddenRenderPipelineCulling), "Cull", null),
            (typeof(MiddenRenderPipelineCulling), "Dispatch", null),
            (typeof(MiddenRenderPipelineCulling), "RequestReadback", null),
            (typeof(MiddenRenderPipelineCulling), "UpdateReadback", null),
        };

        private static void Prefix(MethodBase __originalMethod, out long __state) => __state = Stopwatch.GetTimestamp();

        // Coroutine steps: total and worst single step per coroutine type.
        internal static readonly Dictionary<string, (long total, long worst, int calls)> Steps = new Dictionary<string, (long, long, int)>();
        internal static bool RecordSteps;

        private static void StepPostfix(MethodBase __originalMethod, long __state)
        {
            long d = Stopwatch.GetTimestamp() - __state;
            FrameStep(__originalMethod, d);
            if (!RecordSteps) return;
            var key = __originalMethod.DeclaringType.FullName;
            Steps.TryGetValue(key, out var v);
            Steps[key] = (v.total + d, Math.Max(v.worst, d), v.calls + 1);
        }

        private void PatchCoroutines(Harmony harmony, HarmonyMethod pre)
        {
            var post = new HarmonyMethod(typeof(Probe).GetMethod(nameof(StepPostfix), BindingFlags.NonPublic | BindingFlags.Static));
            int n = 0, failed = 0;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name is "Assembly-CSharp" or "Assembly-CSharp-firstpass" or "GPUInstancer" or "MeshBakerCore" or "AstarPathfindingProject"))
            {
                Type[] types;
                try { types = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
                foreach (var t in types.Where(t => t.Name.Contains("d__") && t.IsNested))
                {
                    var m = t.GetMethod("MoveNext", BindingFlags.Public | BindingFlags.Instance);
                    if (m == null || m.GetParameters().Length != 0) continue;
                    try { harmony.Patch(m, pre, post); n++; } catch { failed++; }
                }
            }
            Log($"timing {n} coroutine types ({failed} could not be patched)");
        }

        private static void Postfix(MethodBase __originalMethod, long __state)
        {
            var key = __originalMethod.DeclaringType.Name + "." + __originalMethod.Name;
            if (!Timers.TryGetValue(key, out var t)) Timers[key] = t = new Timer();
            t.Ticks += Stopwatch.GetTimestamp() - __state;
            t.Calls++;
        }

        // ---- PlayerLoop instrumentation: a marker before every engine sub-system; the time from one marker to the
        // next is that sub-system's cost. The gap from the last marker of a frame to the first of the next is
        // time spent outside the loop (present, vsync, waiting for the GPU / render thread).

        private readonly List<string> markerNames = new List<string>();
        private long[] markerTicks = new long[0];
        private long lastStamp;
        private int lastMarker = -1;
        private bool instrumented;

        private void Mark(int id)
        {
            long now = Stopwatch.GetTimestamp();
            if (lastMarker >= 0) markerTicks[lastMarker] += now - lastStamp;
            lastMarker = id;
            lastStamp = now;
        }

        private UnityEngine.LowLevel.PlayerLoopSystem Marker(string name)
        {
            int id = markerNames.Count;
            markerNames.Add(name);
            System.Action act = () => Mark(id);
            return new UnityEngine.LowLevel.PlayerLoopSystem
            {
                type = Il2CppInterop.Runtime.Il2CppType.Of<ProbeBehaviour>(),
                updateDelegate = Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<UnityEngine.LowLevel.PlayerLoopSystem.UpdateFunction>(act),
            };
        }

        private void Instrument()
        {
            if (Environment.GetEnvironmentVariable("GLIDER_PROBE_NOLOOP") == "1") { Log("loop markers off (GLIDER_PROBE_NOLOOP)"); return; }
            try
            {
                var root = UnityEngine.LowLevel.PlayerLoop.GetCurrentPlayerLoop();
                var tops = root.subSystemList;
                var newTops = new List<UnityEngine.LowLevel.PlayerLoopSystem>();
                foreach (var top in tops)
                {
                    string topName = top.type?.Name ?? "?";
                    var subs = new List<UnityEngine.LowLevel.PlayerLoopSystem>();
                    if (top.subSystemList != null)
                        foreach (var sub in top.subSystemList)
                        {
                            subs.Add(Marker(topName + "." + (sub.type?.Name ?? "?")));
                            subs.Add(sub);
                        }
                    // Last group of the frame ends at the "outside the loop" marker.
                    subs.Add(Marker(top == tops[tops.Length - 1] ? "(outside PlayerLoop: present / vsync / GPU wait)" : topName + ".(end)"));
                    top.subSystemList = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UnityEngine.LowLevel.PlayerLoopSystem>(subs.ToArray());
                    newTops.Add(top);
                }
                root.subSystemList = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UnityEngine.LowLevel.PlayerLoopSystem>(newTops.ToArray());
                markerTicks = new long[markerNames.Count];
                UnityEngine.LowLevel.PlayerLoop.SetPlayerLoop(root);
                instrumented = true;
                Log($"PlayerLoop instrumented: {markerNames.Count} markers");
            }
            catch (Exception e) { Log("PlayerLoop instrumentation failed: " + e); }
        }

        private long[] MarkerSnapshot() => (long[])markerTicks.Clone();

        private long[] prevMarks;

        // A frame over 25 ms is a hitch: remember which loop step took the longest in it.
        private void TrackSpike(Phase p)
        {
            if (!instrumented || prevMarks == null) return;
            var now = markerTicks;
            if (Time.unscaledDeltaTime > 0.025f)
            {
                int worst = 0; long worstTicks = -1;
                for (int i = 0; i < now.Length; i++) { long d = now[i] - prevMarks[i]; if (d > worstTicks) { worstTicks = d; worst = i; } }
                string key = $"{markerNames[worst]} (~{worstTicks * 1000.0 / Stopwatch.Frequency:0} ms)";
                key = markerNames[worst];
                p.SpikeCauses.TryGetValue(key, out var c);
                p.SpikeCauses[key] = c + 1;
                p.Spikes++;
                if (p.Spikes <= 15) Log($"    hitch {Time.unscaledDeltaTime * 1000f:0} ms: {markerNames[worst]} {worstTicks * 1000.0 / Stopwatch.Frequency:0.0} ms at {Player.Position}");
            }
            Array.Copy(now, prevMarks, now.Length);
        }

        private static string TrigName(Component c) { try { return c.GetIl2CppType().Name + ":" + c.gameObject.name + "@" + Vector3Int.RoundToInt(c.transform.position); } catch { return "?"; } }
        private static void TrigEnter(AbstractPlayerTrigger __instance) => Instance.Log($"trig handle {Time.realtimeSinceStartup:0.0} {TrigName(__instance)} n={__instance.NumTriggers}");
        private static void TrigPlayerEntered(PlayerTrigger __instance) => Instance.Log($"trig entered {Time.realtimeSinceStartup:0.0} {TrigName(__instance)} state={(int)__instance._currentState}");
        private static void TrigPlayerExited(PlayerTrigger __instance) => Instance.Log($"trig exited {Time.realtimeSinceStartup:0.0} {TrigName(__instance)} state={(int)__instance._currentState}");

        private static int GcCount()
        {
            try { return Il2CppSystem.GC.CollectionCount(0); } catch { return -1; }
        }

        // ---- flythrough: noclip, 40 m/s towards a far point, 60 m above whatever is below.

        private Vector3 flyDir, moveStart;

        private void FlyStep()
        {
            if (!Player.Exists) return;
            if (!Cheats.NoClip) Cheats.NoClip = true;
            if (flyDir == Vector3.zero)
            {
                var target = new Vector3(3272f, 0f, -350f); // towards WindTower and beyond
                flyDir = target - Player.Position; flyDir.y = 0; flyDir.Normalize();
            }
            var pos = Player.Position + flyDir * 40f * Time.unscaledDeltaTime;
            if (Physics.Raycast(new Vector3(pos.x, 2000f, pos.z), Vector3.down, out var hit, 4000f)) pos.y = hit.point.y + 60f;
            Player.Transform.position = pos;
        }

        // ---- phases

        private sealed class Phase
        {
            public string Name;
            public float Seconds = 15f;
            public bool Fly, Moving;
            public string Travel; public bool Traveled; public Vector3 Settle; public float SettledFor;
            public double AvgDeltaSum; public float AvgDeltaMax;
            public int GcStart, GcEnd;
            public long GarbageStart, Garbage;
            public readonly Dictionary<string, int> SpikeCauses = new Dictionary<string, int>();
            public int Spikes;
            public Action Apply;
            public Action End;   // extra lines for the report of this phase
            public readonly List<float> Frames = new List<float>();
            public Dictionary<string, (long ticks, int calls)> TimerStart, TimerEnd;
            public int FixedStart, FixedEnd;
            public long[] MarkStart, MarkEnd;
        }

        private readonly List<Phase> phases = new List<Phase>();
        private int phaseIndex = -1;
        private float phaseStart, gameplaySince = -1;
        private bool done, quitting;
        private float quitStepAt;
        private int quitStep;

        private const float SettleSeconds = 20f, WarmupSeconds = 3f, PhaseSeconds = 15f;

        // Original values, restored at the end.
        private int origVSync, origTarget;
        private bool origOcclusion, origPrepass;

        internal void Init(BasePlugin plugin)
        {
            Directory.CreateDirectory(OutDir);
            foreach (var f in Directory.GetFiles(OutDir)) File.Delete(f);
            Log("GliderProbe started");
            LogAddresses();

            var harmony = new Harmony("com.elevated.glider.probe");
            foreach (var name in new[] { "InitPlatformAndSaves", "SignInAndSetUpSaveManager", "LoadPlatformWithSavesAndOpenTitleScreen" })
            {
                try
                {
                    var m = AccessTools.Method(typeof(Core.GameManagerStates.TitleScreenState), name);
                    harmony.Patch(m, prefix: new HarmonyMethod(typeof(Probe).GetMethod(nameof(TraceCaller), BindingFlags.NonPublic | BindingFlags.Static)));
                }
                catch (Exception e) { Log("trace patch " + name + " failed: " + e.Message); }
            }
            var pre = new HarmonyMethod(typeof(Probe).GetMethod(nameof(Prefix), BindingFlags.NonPublic | BindingFlags.Static));
            var post = new HarmonyMethod(typeof(Probe).GetMethod(nameof(Postfix), BindingFlags.NonPublic | BindingFlags.Static));
            // Census measures fps/CPU: skip the per-coroutine timing hooks there (they cost ~1 ms/frame themselves).
            bool census = Environment.GetEnvironmentVariable("GLIDER_PROBE_MODE") == "census" || File.Exists(Path.Combine(Paths.ConfigPath, "gliderprobe.census"));
            if (!census && !Lean) PatchCoroutines(harmony, pre); else Log("coroutine timing hooks skipped");
            replayMode = File.Exists(Path.Combine(Paths.ConfigPath, "gliderprobe.replay"));
            recordMode = File.Exists(Path.Combine(Paths.ConfigPath, "gliderprobe.record"));
            inputMode = File.Exists(Path.Combine(Paths.ConfigPath, "gliderprobe.inputreplay"));
            if (Lean) { Log("lean: no timing hooks"); return; }
            if (inputMode || census)
            {
                // Trigger log (to check SleepingTriggers): every enter handled and every PlayerTrigger enter/exit.
                try
                {
                    harmony.Patch(AccessTools.Method(typeof(AbstractPlayerTrigger), "HandleTriggerEnter"), postfix: new HarmonyMethod(typeof(Probe).GetMethod(nameof(TrigEnter), BindingFlags.NonPublic | BindingFlags.Static)));
                    harmony.Patch(AccessTools.Method(typeof(PlayerTrigger), "PlayerEntered"), postfix: new HarmonyMethod(typeof(Probe).GetMethod(nameof(TrigPlayerEntered), BindingFlags.NonPublic | BindingFlags.Static)));
                    harmony.Patch(AccessTools.Method(typeof(PlayerTrigger), "PlayerExited"), postfix: new HarmonyMethod(typeof(Probe).GetMethod(nameof(TrigPlayerExited), BindingFlags.NonPublic | BindingFlags.Static)));
                    Log("trigger log on");
                }
                catch (Exception e) { Log("trigger log failed: " + e.Message); }
            }
            foreach (var (type, name, args) in Timed)
            {
                try
                {
                    var m = args != null ? AccessTools.Method(type, name, args) : AccessTools.Method(type, name);
                    harmony.Patch(m, pre, post);
                    Log($"timing {type.Name}.{name}");
                }
                catch (Exception e) { Log($"could not time {type.Name}.{name}: {e.Message}"); }
            }
        }

        private static MiddenRenderPipelineAsset PipelineAsset =>
            GraphicsSettings.renderPipelineAsset?.TryCast<MiddenRenderPipelineAsset>();

        private bool passiveMode, passive, loggedMerge;
        private int window;
        private float windowStart;
        private Phase current;

        private void PlanPassive()
        {
            var bike = Cheats.UnlockBike();
            var gp = Game.CurrentState?.TryCast<Core.GameManagerStates.GameplayState>();
            Log($"UnlockBike: {bike}, bike tutorial value: {gp?._bikeTutorialCompletedValue?.name}, abilities {Player.Abilities}");
            int w = Screen.width, h = Screen.height;
            var aa = MiddenRenderPipelineConfig.Antialiasing; var sq = MiddenRenderPipelineConfig.ShadowQuality; var dd = MiddenRenderPipelineConfig.DrawDistance;
            void Native() { if (Screen.width != w) Screen.SetResolution(w, h, Screen.fullScreenMode); MiddenRenderPipelineConfig.Antialiasing = aa; MiddenRenderPipelineConfig.ShadowQuality = sq; MiddenRenderPipelineConfig.DrawDistance = dd; }
            void U() { QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; }
            phases.Add(new Phase { Name = $"bench: native {w}x{h}", Seconds = 8f, Apply = () => { U(); Native(); } });
            phases.Add(new Phase { Name = $"bench: half res {w / 2}x{h / 2}", Seconds = 8f, Apply = () => { U(); if (Screen.width != w / 2) Screen.SetResolution(w / 2, h / 2, Screen.fullScreenMode); } });
            phases.Add(new Phase { Name = $"bench: quarter res {w / 4}x{h / 4}", Seconds = 8f, Apply = () => { U(); if (Screen.width != w / 4) Screen.SetResolution(w / 4, h / 4, Screen.fullScreenMode); } });
            phases.Add(new Phase { Name = "bench: native, anti-aliasing off", Seconds = 8f, Apply = () => { U(); Native(); MiddenRenderPipelineConfig.Antialiasing = Antialiasing.None; } });
            phases.Add(new Phase { Name = "bench: native, shadows low", Seconds = 8f, Apply = () => { U(); Native(); MiddenRenderPipelineConfig.ShadowQuality = ShadowQuality.Low; } });
            phases.Add(new Phase { Name = "bench: native, draw distance low", Seconds = 8f, Apply = () => { U(); Native(); MiddenRenderPipelineConfig.DrawDistance = DrawDistance.Low; } });
            phases.Add(new Phase { Name = "bench: native again", Seconds = 8f, Apply = () => { U(); Native(); } });
        }

        // After the bench: 30 s windows while the user plays, Glider's streaming fix alternating on/off.
        private void PassiveUpdate()
        {
            QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
            if (current == null || Time.realtimeSinceStartup - windowStart >= 30f)
            {
                if (current != null)
                {
                    current.TimerEnd = Snapshot(); current.MarkEnd = MarkerSnapshot(); current.FixedEnd = FixedSteps; current.GcEnd = GcCount();
                    Log($"  moved {Vector3.Distance(Player.Position, moveStart):0} m, now at {Player.Position}, state={Player.MovementState}, driving={(Bike.Exists && Vector3.Distance(Bike.Position, Player.Position) < 3f)}");
                    if (current.Frames.Count > 10) Report(current);
                }
                window++;
                bool on = window % 2 == 1;
                SetFix("StreamingBudget", on);
                current = new Phase { Name = $"play window {window}: glider streaming fix {(on ? "ON" : "OFF")}", Moving = true };
                current.TimerStart = Snapshot(); current.MarkStart = MarkerSnapshot(); current.FixedStart = FixedSteps; current.GcStart = GcCount();
                prevMarks = MarkerSnapshot();
                windowStart = Time.realtimeSinceStartup;
                moveStart = Player.Position;
                Steps.Clear();
                Log(current.Name);
            }
            if (!Game.InGameplay) return; // menus, map, loading: not counted
            RecordSteps = true;
            current.Frames.Add(Time.unscaledDeltaTime * 1000f);
            var ft = FrameTimer.instance; if (ft != null) { current.AvgDeltaSum += ft.averageDelta * 1000f; current.AvgDeltaMax = Math.Max(current.AvgDeltaMax, ft.averageDelta * 1000f); }
            TrackSpike(current);
        }

        private void Plan()
        {
            passiveMode = File.Exists(Path.Combine(Paths.ConfigPath, "gliderprobe.passive"));
            Log("mode: " + (passiveMode ? "passive (bench, then logging while the user plays)" : "scripted"));
            if (passiveMode) { PlanPassive(); return; }
            if (replayMode) { Log("mode: route replay"); PlanReplay(); return; }
            var envMode = System.Environment.GetEnvironmentVariable("GLIDER_PROBE_MODE");
            Log($"config path {Paths.ConfigPath}, env mode {envMode}");
            if (envMode == "ab" || File.Exists(Path.Combine(Paths.ConfigPath, "gliderprobe.ab"))) { Log("mode: ab"); PlanFixes(); return; }
            if (envMode == "triggers" || File.Exists(Path.Combine(Paths.ConfigPath, "gliderprobe.triggers"))) { Log("mode: triggers"); PlanTriggers(); return; }
            if (envMode == "census" || File.Exists(Path.Combine(Paths.ConfigPath, "gliderprobe.census"))) { Log("mode: census"); PlanCensus(); return; }
            if (File.Exists(Path.Combine(Paths.ConfigPath, "gliderprobe.bench"))) { Log("mode: bench"); PlanBench(); return; }
            if (envMode == "wait" || File.Exists(Path.Combine(Paths.ConfigPath, "gliderprobe.wait"))) { Log("mode: wait"); PlanWait(); return; }
            if (File.Exists(Path.Combine(Paths.ConfigPath, "gliderprobe.res"))) { Log("mode: res"); PlanRes(false); return; }
            if (File.Exists(Path.Combine(Paths.ConfigPath, "gliderprobe.resfix"))) { Log("mode: resfix"); PlanRes(true); return; }
            if (File.Exists(Path.Combine(Paths.ConfigPath, "gliderprobe.sky"))) { Log("mode: sky"); PlanSky(); return; }
            if (envMode == "paths" || File.Exists(Path.Combine(Paths.ConfigPath, "gliderprobe.paths"))) { Log("mode: paths"); PlanPaths(); return; }
            if (envMode == "tools" || File.Exists(Path.Combine(Paths.ConfigPath, "gliderprobe.tools"))) { Log("mode: tools"); PlanTools(); return; }
            if (envMode == "effects" || File.Exists(Path.Combine(Paths.ConfigPath, "gliderprobe.effects"))) { Log("mode: effects"); PlanEffects(); return; }
            var asset = PipelineAsset;
            origVSync = QualitySettings.vSyncCount;
            origTarget = Application.targetFrameRate;
            origOcclusion = asset != null && asset.useOcclusionCulling;
            origPrepass = asset != null && asset.useDepthPrepass;

            void Uncapped() { QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; }
            void Pipeline(bool occlusion, bool prepass) { var a = PipelineAsset; if (a != null) { a.useOcclusionCulling = occlusion; a.useDepthPrepass = prepass; } }

            void Max() { MiddenRenderPipelineConfig.Antialiasing = Antialiasing.EXAA; MiddenRenderPipelineConfig.ShadowQuality = ShadowQuality.Default; MiddenRenderPipelineConfig.DrawDistance = DrawDistance.Default; MiddenRenderPipelineConfig.EdgeThickness = EdgeThickness.Thick; }
            Log($"render settings before: AA={MiddenRenderPipelineConfig.Antialiasing} shadows={MiddenRenderPipelineConfig.ShadowQuality} draw={MiddenRenderPipelineConfig.DrawDistance} edges={MiddenRenderPipelineConfig.EdgeThickness} gfx={SystemInfo.graphicsDeviceType} {SystemInfo.graphicsDeviceVersion} jobs={SystemInfo.graphicsMultiThreaded}");
            int w = Screen.width, h = Screen.height;
            void Res(int div) { if (Screen.width != w / div) Screen.SetResolution(w / div, h / div, Screen.fullScreenMode); }
            bool prepass0 = PipelineAsset?.useDepthPrepass ?? false;
            Log($"depth prepass default={prepass0}");
            var culled = new List<Animator>();
            void CullAnimators(bool on)
            {
                if (on && culled.Count == 0)
                    foreach (var an in UnityEngine.Object.FindObjectsOfType<Animator>())
                        if (an.isActiveAndEnabled && an.cullingMode == AnimatorCullingMode.AlwaysAnimate && an.GetComponentInParent<SableCharacterController>() == null) { an.cullingMode = AnimatorCullingMode.CullCompletely; culled.Add(an); }
                if (!on && culled.Count > 0) { foreach (var an in culled) if (an != null) an.cullingMode = AnimatorCullingMode.AlwaysAnimate; culled.Clear(); }
            }
            float T() => Time.realtimeSinceStartup - phaseStart;
            Vector3 p0 = Vector3.zero; float yaw0 = 0f; bool tapped = false, mounted = false, unlocked = false, rodeLogged = false;
            float Yaw() => Camera.main != null ? Camera.main.transform.eulerAngles.y : 0f;
            if (System.Environment.GetEnvironmentVariable("GLIDER_PROBE_CONTROL") == null && !File.Exists(Path.Combine(Paths.ConfigPath, "gliderprobe.control")))
            {
                PlanFixes();
            }
            else
            {
            phases.Add(new Phase { Name = "control: run forward + turn camera (Picnic.Control, no real input)", Seconds = 10f, Apply = () =>
            {
                Uncapped();
                if (T() < 0.1f) { p0 = Player.Position; yaw0 = Yaw(); }
                Control.Move(new Vector2(0f, 1f)); Control.Press("Sprint"); Control.Look(new Vector2(0.4f, 0f));
                if (T() > 9.8f && !loggedMerge) { loggedMerge = true; Control.ReleaseAll(); Log($"  moved {Vector3.Distance(p0, Player.Position):0.0} m, camera yaw {yaw0:0} -> {Yaw():0}, state={Player.MovementState}"); }
            } });
            phases.Add(new Phase { Name = "control: call bike, mount, ride (Picnic.Control)", Seconds = 30f, Apply = () =>
            {
                Uncapped();
                float t = T();
                if (!unlocked) { unlocked = true; Log($"  UnlockBike {Cheats.UnlockBike()}"); p0 = Player.Position; }
                if (!tapped && t > 1f) { tapped = true; Control.Tap("CallBike", 60); Log("  hold CallBike ~1 s"); }
                if (!mounted && t > 9f) { mounted = true; Log($"  bike at {Bike.Position}, player {Player.Position}, dist {Vector3.Distance(Bike.Position, Player.Position):0.0}"); Control.Tap("Use", 4); Log("  tap Use"); }
                if (t > 12f && t < 28f) Control.Drive(1f, Mathf.Sin(t) * 0.5f);
                if (t >= 28f && !rodeLogged) { rodeLogged = true; Control.ReleaseAll(); Log($"  rode {Vector3.Distance(p0, Player.Position):0.0} m, state={Player.MovementState}"); }
            } });
            }
        }

        // Game state changes with their time: how long loading takes.
        private string lastState = "";
        private bool lastBlack;

        private void LogStates()
        {
            string state = Game.CurrentState is { } s ? s.GetIl2CppType().Name : "none";
            bool black = BlackScreen.CurrentAlpha > 0.99f;
            if (state == lastState && black == lastBlack) return;
            lastState = state; lastBlack = black;
            Log($"state at {Time.realtimeSinceStartup:0.00} s: {state}{(black ? ", black screen" : "")}, frame {Time.frameCount}");
        }

        internal void Update()
        {
            if (stallWatcher != null) System.Threading.Volatile.Write(ref stallFrame, System.Diagnostics.Stopwatch.GetTimestamp());
            LogStates();
            if (Game.InGameplay && Player.Exists) { BehavioursUpdate(); ParticlesUpdate(); CatchUpUpdate(); BlocksUpdate(); ClothUpdate(); CullingUpdate(); PairsUpdate(); InstancerUpdate(); AnimatorsUpdate(); MoversUpdate(); ParticlesUpdate(); FakeMergeUpdate(); if (WantTypes && !typesDone) { typesDone = true; DumpTypes(); } }
            if (inputMode && !quitting) { if (Lean) LeanUpdate(); else RecordUpdate(); InputReplayUpdate(); return; }
            if (recordMode) { RecordUpdate(); return; }
            if (replayMode) TraceHitch();
            if (quitting) { Quit(); return; }
            if (passive) { if (Player.Exists) PassiveUpdate(); return; }
            if (done) return;
            if (!Game.InGameplay || !Player.Exists) { gameplaySince = -1; return; }
            if (gameplaySince < 0) { gameplaySince = Time.realtimeSinceStartup; Log("gameplay entered, settling"); return; }
            if (phaseIndex < 0)
            {
                if (Time.realtimeSinceStartup - gameplaySince < SettleSeconds) return;
                Application.runInBackground = true;
                LogSettings();
                LogScene();
                Plan();
                Instrument();
                StartPhase(0);
                return;
            }

            var p = phases[phaseIndex];
            p.Apply(); // re-apply every frame in case the game resets it
            float t = Time.realtimeSinceStartup - phaseStart;
            if (p.Travel != null)
            {
                if (!p.Traveled) { p.Traveled = true; p.Settle = Player.Position; Log($"  fast travel to {p.Travel}: {Cheats.FastTravel(p.Travel)}"); return; }
                if (Player.Exists && Player.Position.y < -2000f) { Log("  FELL THROUGH THE WORLD, stopping"); Finish(); return; }
                bool still = Game.InGameplay && Player.Exists && Player.MovementState == "GroundedState" && Vector3.Distance(Player.Position, p.Settle) < 0.3f;
                p.Settle = Player.Position;
                p.SettledFor = still ? p.SettledFor + Time.unscaledDeltaTime : 0f;
                if (p.SettledFor > 3f || t > 90f)
                {
                    Log($"  arrived at {Player.Position} after {t:0.0} s (settled={p.SettledFor > 3f})");
                    if (phaseIndex + 1 < phases.Count) StartPhase(phaseIndex + 1); else Finish();
                }
                return;
            }
            if (t < WarmupSeconds) return;
            if (p.TimerStart == null) { p.TimerStart = Snapshot(); p.FixedStart = FixedSteps; p.MarkStart = MarkerSnapshot(); p.GcStart = GcCount(); prevMarks = MarkerSnapshot(); }
            p.Frames.Add(Time.unscaledDeltaTime * 1000f);
            if (p.GarbageStart == 0) p.GarbageStart = Garbage.Total;
            p.Garbage = Garbage.Total - p.GarbageStart;
            RecordSteps = p.Fly || p.Moving;
            var ft = FrameTimer.instance; if (ft != null) { p.AvgDeltaSum += ft.averageDelta * 1000f; p.AvgDeltaMax = Math.Max(p.AvgDeltaMax, ft.averageDelta * 1000f); }
            if (p.Fly) FlyStep();
            TrackSpike(p);
            if (t < WarmupSeconds + p.Seconds) return;
            p.GcEnd = GcCount();
            p.TimerEnd = Snapshot();
            p.MarkEnd = MarkerSnapshot();
            p.FixedEnd = FixedSteps;
            Report(p);
            if (phaseIndex + 1 < phases.Count) StartPhase(phaseIndex + 1);
            else Finish();
        }

        private void StartPhase(int i)
        {
            phaseIndex = i;
            phaseStart = Time.realtimeSinceStartup;
            phases[i].Apply();
            moveStart = Player.Position;
            if (phases[i].Moving)
            {
                Player.Grant(CharacterCapabilities.CallBike | CharacterCapabilities.Drive);
                Log($"  abilities now {Player.Abilities}, bike at {Bike.Position}");
            }
            Log($"phase {i}: {phases[i].Name}");
            Log($"  glider loaded: {AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "Glider")}");
        }

        private static Dictionary<string, (long, int)> Snapshot() => Timers.ToDictionary(k => k.Key, k => (k.Value.Ticks, k.Value.Calls));

        private void Report(Phase p)
        {
            var f = p.Frames.OrderBy(x => x).ToList();
            float avg = f.Average();
            try { p.End?.Invoke(); } catch (Exception e) { Log("  phase end failed: " + e.Message); }
            Log($"  frames={f.Count} avg={avg:0.00}ms ({1000f / avg:0} fps) p50={f[f.Count / 2]:0.00} p95={f[(int)(f.Count * 0.95f)]:0.00} p99={f[(int)(f.Count * 0.99f)]:0.00} max={f[f.Count - 1]:0.00}");
            Log($"  distance covered: {Vector3.Distance(Player.Position, moveStart):0} m");
            Log($"  FrameTimer average (streaming budget basis): mean {p.AvgDeltaSum / f.Count:0.00} ms, max {p.AvgDeltaMax:0.00} ms");
            if ((p.Fly || p.Moving) && Steps.Count > 0)
            {
                double ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
                foreach (var kv in Steps.OrderByDescending(k => k.Value.worst).Take(12))
                    Log($"  [coroutine worst] {kv.Key}: worst {ms(kv.Value.worst):0.0} ms, total {ms(kv.Value.total) / f.Count:0.000} ms/frame, {kv.Value.calls} steps");
                foreach (var kv in Steps.OrderByDescending(k => k.Value.total).Take(8))
                    Log($"  [coroutine total] {kv.Key}: {ms(kv.Value.total) / f.Count:0.000} ms/frame, worst {ms(kv.Value.worst):0.0} ms, {kv.Value.calls} steps");
                Steps.Clear();
            }
            Log($"  hitches(>25ms)={p.Spikes} gc0 collections={p.GcEnd - p.GcStart} causes: " + string.Join(", ", p.SpikeCauses.OrderByDescending(k => k.Value).Take(6).Select(k => $"{k.Key} x{k.Value}")));
            Log($"  fixed steps/frame={(p.FixedEnd - p.FixedStart) / (float)f.Count:0.00} fixedDeltaTime={Time.fixedDeltaTime * 1000f:0.00}ms vsync={QualitySettings.vSyncCount} target={Application.targetFrameRate}");
            foreach (var kv in p.TimerEnd)
            {
                p.TimerStart.TryGetValue(kv.Key, out var s);
                double ms = (kv.Value.Item1 - s.Item1) * 1000.0 / Stopwatch.Frequency / f.Count;
                int calls = kv.Value.Item2 - s.Item2;
                Log($"  {kv.Key}: {ms:0.000} ms/frame, {calls / (float)f.Count:0.00} calls/frame");
            }
            if (instrumented && p.MarkStart != null)
            {
                var costs = Enumerable.Range(0, markerNames.Count)
                    .Select(i => (name: markerNames[i], ms: (p.MarkEnd[i] - (i < p.MarkStart.Length ? p.MarkStart[i] : 0)) * 1000.0 / Stopwatch.Frequency / f.Count))
                    .Where(x => x.ms >= 0.05).OrderByDescending(x => x.ms).Take(passive ? 8 : 40);
                foreach (var (name, ms) in costs) Log($"  [loop] {name}: {ms:0.000} ms/frame");
            }
        }

        private void Finish()
        {
            done = true;
            Cheats.NoClip = false;
            var a = PipelineAsset;
            if (a != null) { a.useOcclusionCulling = origOcclusion; a.useDepthPrepass = origPrepass; }
            QualitySettings.vSyncCount = origVSync;
            Application.targetFrameRate = origTarget;
            if (passiveMode)
            {
                Log("bench done: passive logging starts, play normally");
                passive = true;
                return;
            }
            Log("DONE, restoring settings and quitting");
            quitting = true;
            quitStepAt = Time.realtimeSinceStartup + 1f;
        }

        // Pause menu -> quit to title (no save) -> quit game.
        private void Quit()
        {
            if (Time.realtimeSinceStartup < quitStepAt) return;
            quitStepAt = Time.realtimeSinceStartup + 3f;
            switch (quitStep)
            {
                case 0: Menus.OpenPauseMenu(); quitStep++; break;
                case 1: if (Menus.PauseMenuOpen) { Menus.QuitToTitle(); quitStep++; } break;
                case 2: if (Game.CurrentStateName == "TitleScreenState") { Menus.QuitGame(); quitStep++; } break;
            }
        }

        // ---- static info

        private void LogSettings()
        {
            Log($"screen {Screen.width}x{Screen.height} fullscreen={Screen.fullScreenMode} refresh={Screen.currentResolution.refreshRate}");
            Log($"vsync={QualitySettings.vSyncCount} targetFrameRate={Application.targetFrameRate} maxQueuedFrames={QualitySettings.maxQueuedFrames}");
            Log($"fixedDeltaTime={Time.fixedDeltaTime} maximumDeltaTime={Time.maximumDeltaTime} timeScale={Time.timeScale}");
            Log($"quality level={QualitySettings.GetQualityLevel()} shadows={QualitySettings.shadows} shadowRes={QualitySettings.shadowResolution} shadowDistance={QualitySettings.shadowDistance} cascades={QualitySettings.shadowCascades} lodBias={QualitySettings.lodBias} pixelLights={QualitySettings.pixelLightCount} aa={QualitySettings.antiAliasing} streamingMips={QualitySettings.streamingMipmapsActive}");
            var a = PipelineAsset;
            Log(a == null ? "pipeline asset: not MiddenRenderPipelineAsset" : $"pipeline: occlusionCulling={a.useOcclusionCulling} depthPrepass={a.useDepthPrepass} opaqueSorting={a.opaqueSorting} prepassSorting={a.depthPrepassSorting}");
            var q = QualityManager.Instance;
            if (q != null)
                Log($"QualityManager: farClip={q.FarClipPlane}/{q.MediumFarClipPlane}/{q.LowFarClipPlane} preload={q.PreloadRange} unload={q.UnloadRange} hiTerrain={q.HighDetailTerrainRange} detailPrefabs={q.DetailPrefabsRange} largePrefabs={q.LargePrefabsRange} particles={q.SmallParticlesRange} fixedScreen={q.FixedScreenSize} shadowBlur={q.UseShadowBlur} dynRes={q.DynamicResolution} shadowRes={q.ShadowResolution} shadowDist={q.ShadowDistance} cascades={q.ShadowCascades} emissionIter={q.EmissionIterations} memGuard={q.NeedsMemoryGuard}");
            var c = MiddenRenderPipelineCulling.Instance;
            if (c != null) Log($"Culling: minDistance={c.minDistance} cullables={c.cullables?.Count} maxRecord={c.maxCullablesRecord} occlusion={c.ShouldDoOcclusionCulling} activeGameplay={c.IsInActiveGameplay}");
            var gm = Game.Manager;
            if (gm != null && gm.fpsSettings != null) Log($"FPSSettingsAsset: {Describe(gm.fpsSettings)}");
            Log($"settings: framerate={GameSettings.Framerate} draw={GameSettings.DrawDistance} shadows={GameSettings.ShadowQuality}");
        }

        private void LogBindings(string label, InControl.PlayerActionSet set)
        {
            if (set == null) { Log($"bindings {label}: none"); return; }
            var actions = set.Actions;
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                var names = new List<string>();
                var list = a.defaultBindings;
                if (list != null) foreach (var b in list) names.Add($"{b.BindingSourceType}:{b.Name}");
                Log($"  {label}.{a.Name}: {string.Join(" | ", names)}");
            }
        }

        private static string EventTargets(UnityEngine.Events.UnityEventBase ev)
        {
            if (ev == null) return "";
            var parts = new List<string>();
            try
            {
                for (int i = 0; i < ev.GetPersistentEventCount(); i++)
                {
                    var t = ev.GetPersistentTarget(i);
                    parts.Add($"{(t != null ? t.name : "null")}.{ev.GetPersistentMethodName(i)}");
                }
            }
            catch (Exception e) { parts.Add("?" + e.GetType().Name); }
            return string.Join(", ", parts);
        }

        private static string PathOf(Transform t)
        {
            var parts = new List<string>();
            for (int i = 0; t != null && i < 6; i++, t = t.parent) parts.Insert(0, t.name);
            return string.Join("/", parts);
        }

        // Finds the gate out of the start area: blocking objects nearby and the quest conditions that switch objects.
        private void GateScan()
        {
            var me = Player.Position;
            var rx = new System.Text.RegularExpressions.Regex("gate|door|block|barrier|wall|exit|canyon|ceremony|glid|tutorial|leftcanyon|mask", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var seen = new HashSet<string>();
            foreach (var tr in Resources.FindObjectsOfTypeAll<Transform>())
            {
                if (tr == null || !tr.gameObject.scene.IsValid()) continue;
                var n = tr.name;
                if (!System.Text.RegularExpressions.Regex.IsMatch(n, "gate|blocker|barrier|blockade", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) continue;
                float d = Vector3.Distance(tr.position, me);
                if (d > 1500f) continue;
                var line = $"  object {PathOf(tr)} active={tr.gameObject.activeInHierarchy} dist={d:0} at {tr.position}";
                if (seen.Add(line)) Log(line);
            }
            void L(Component c, string cond, string events)
            {
                if (c == null) return;
                var line = $"{c.GetIl2CppType().Name} on {PathOf(c.transform)} ({Vector3.Distance(c.transform.position, me):0} m): {cond} -> {events}";
                if (rx.IsMatch(line) && seen.Add(line)) Log("  listener " + line);
            }
            foreach (var c in Resources.FindObjectsOfTypeAll<InkVariableListener>())
                if (c.gameObject.scene.IsValid()) L(c, $"ink {c.Variable} {c.ListenerType}/{c.StringType} int={c.IntValue} str={c.StringValue}", EventTargets(c.ValueReached));
            foreach (var c in Resources.FindObjectsOfTypeAll<GameTemplate.MultiBoolValueListener>())
                if (c.gameObject.scene.IsValid()) L(c, "all of " + (c.Values == null ? "" : string.Join("+", c.Values.Select(v => v != null ? v.name : "null"))), "true: " + EventTargets(c.AllValuesTrue) + " | false: " + EventTargets(c.NotAllValuesTrue));
            foreach (var c in Resources.FindObjectsOfTypeAll<BoolValueBetweenListener>())
                if (c.gameObject.scene.IsValid()) L(c, $"{c.FirstValue?.name} & {c.SecondValue?.name}", EventTargets(c.Callback));
            foreach (var c in Resources.FindObjectsOfTypeAll<GameTemplate.BoolEventListener>())
                if (c.gameObject.scene.IsValid()) L(c, $"event {c.BoolEvent?.name}", EventTargets(c.Callback));
            Log($"gate scan done ({seen.Count} lines)");
        }

        // Where the draw calls come from: Vegetation Studio settings and visible renderers grouped by scene root.
        private void DrawSources()
        {
            foreach (var v in Resources.FindObjectsOfTypeAll<AwesomeTechnologies.VegetationSystem>())
            {
                if (!v.gameObject.scene.IsValid()) continue;
                var types = new Dictionary<string, int>();
                if (v.VegetationPackageList != null)
                    foreach (var pkg in v.VegetationPackageList)
                        if (pkg?.VegetationInfoList != null)
                            foreach (var it in pkg.VegetationInfoList) { var k = $"{it.VegetationType}/{it.VegetationRenderType}"; types[k] = types.TryGetValue(k, out var c) ? c + 1 : 1; }
                Log($"  vegetation system {v.name} active={v.isActiveAndEnabled} render={v.RenderVegetation} trees={v.RenderTrees} instanced={v.RenderInstanced} gpuCulling={v.UseGPUCulling} indirectLoDs={v.UseIndirectLoDs} packages={v.VegetationPackageList?.Count}: {string.Join(", ", types.Select(kv => kv.Key + " x" + kv.Value))}");
            }
            var roots = new Dictionary<string, int[]>();
            int total = 0, skinned = 0, instancedMats = 0;
            foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (!r.isVisible || !r.enabled) continue;
                int subs = r.sharedMaterials?.Length ?? 1;
                total += subs;
                if (r.TryCast<SkinnedMeshRenderer>() != null) skinned += subs;
                foreach (var m in r.sharedMaterials) if (m != null && m.enableInstancing) instancedMats++;
                var root = r.transform.root.name;
                if (!roots.TryGetValue(root, out var a)) roots[root] = a = new int[2];
                a[0]++; a[1] += subs;
            }
            var pairs = new Dictionary<string, int>();
            int readable = 0, mpb = 0, statics = 0, lod = 0;
            foreach (var r in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
            {
                if (!r.isVisible || !r.enabled) continue;
                var mf = r.GetComponent<MeshFilter>(); var mesh = mf != null ? mf.sharedMesh : null;
                if (mesh != null && mesh.isReadable) readable++;
                if (r.HasPropertyBlock()) mpb++;
                if (r.gameObject.isStatic) statics++;
                if (r.GetComponentInParent<LODGroup>() != null) lod++;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) { var k = (mesh != null ? mesh.GetInstanceID() : 0) + "/" + i + "/" + (mats[i] != null ? mats[i].GetInstanceID() : 0); pairs[k] = pairs.TryGetValue(k, out var c) ? c + 1 : 1; }
            }
            Log($"  visible mesh renderers: {pairs.Values.Sum()} draws -> {pairs.Count} distinct mesh+material pairs (instancing could merge); readable meshes {readable}, with property blocks {mpb}, static {statics}, in LOD groups {lod}; SRP batcher={GraphicsSettings.useScriptableRenderPipelineBatching}");
            Log($"  visible renderers: {total} submeshes ({skinned} skinned, {instancedMats} with instancing-enabled materials)");
            foreach (var kv in roots.OrderByDescending(kv => kv.Value[1]).Take(15)) Log($"    {kv.Value[1],5} submeshes / {kv.Value[0],5} renderers under {kv.Key}");
        }

        private static void TraceCaller(MethodBase __originalMethod)
        {
            try { Instance.Log($"TRACE {__originalMethod.Name} called from:\n{new Il2CppSystem.Diagnostics.StackTrace().ToString()}"); }
            catch (Exception e) { Instance.Log("TRACE failed: " + e.Message); }
        }

        private void LogModules()
        {
            foreach (System.Diagnostics.ProcessModule m in System.Diagnostics.Process.GetCurrentProcess().Modules)
                Log($"  module {m.ModuleName} base=0x{m.BaseAddress.ToInt64():x} size=0x{m.ModuleMemorySize:x}");
        }

        private void LogAnimation()
        {
            var anims = UnityEngine.Object.FindObjectsOfType<Animator>();
            var modes = new Dictionary<string, int>(); int enabled = 0, visible = 0, noCtrl = 0;
            foreach (var a in anims)
            {
                if (!a.isActiveAndEnabled) continue; enabled++;
                var k = a.cullingMode.ToString(); modes[k] = modes.TryGetValue(k, out var c) ? c + 1 : 1;
                if (a.runtimeAnimatorController == null) noCtrl++;
                foreach (var r in a.GetComponentsInChildren<Renderer>()) if (r.isVisible) { visible++; break; }
            }
            Log($"  animators: {anims.Length} total, {enabled} enabled, {visible} with a visible renderer, {noCtrl} without controller; culling modes: {string.Join(", ", modes.Select(kv => kv.Key + " x" + kv.Value))}");
            var dirs = UnityEngine.Object.FindObjectsOfType<UnityEngine.Playables.PlayableDirector>();
            var st = new Dictionary<string, int>();
            foreach (var d in dirs) { if (!d.isActiveAndEnabled) continue; var k = $"{d.state}/{d.timeUpdateMode}/{d.extrapolationMode}"; st[k] = st.TryGetValue(k, out var c) ? c + 1 : 1; }
            Log($"  playable directors: {dirs.Length} total; enabled by state/update/wrap: {string.Join(", ", st.Select(kv => kv.Key + " x" + kv.Value))}");
            foreach (var d in dirs.Where(d => d.isActiveAndEnabled && d.state == UnityEngine.Playables.PlayState.Playing).Take(12))
                Log($"    playing: {PathOf(d.transform)} asset={d.playableAsset?.name} time={d.time:0.0}/{d.duration:0.0} dist={Vector3.Distance(d.transform.position, Player.Position):0}");
        }

        private void LogScene()
        {
            try { LogAnimation(); } catch (Exception e) { Log("animation scan failed: " + e.Message); }
            try { LogModules(); } catch (Exception e) { Log("modules failed: " + e.Message); }
            try { DrawSources(); } catch (Exception e) { Log("draw sources failed: " + e.Message); }
            try { GateScan(); } catch (Exception e) { Log("gate scan failed: " + e); }
            try
            {
                var pi = UnityEngine.Object.FindObjectOfType<PlayerInput>();
                LogBindings("player", pi?.Actions);
                var vi = UnityEngine.Object.FindObjectOfType<VehicleControllerInput>();
                LogBindings("vehicle", vi?.Actions);
            }
            catch (Exception e) { Log("bindings failed: " + e.Message); }
            Count<Camera>("cameras", x => x.enabled && x.gameObject.activeInHierarchy);
            Count<Light>("lights", x => x.enabled && x.gameObject.activeInHierarchy);
            Count<Light>("shadow lights", x => x.enabled && x.gameObject.activeInHierarchy && x.shadows != LightShadows.None);
            Count<Renderer>("renderers", x => x.enabled && x.gameObject.activeInHierarchy);
            Count<SkinnedMeshRenderer>("skinned renderers", x => x.enabled && x.gameObject.activeInHierarchy);
            Count<ParticleSystem>("particle systems playing", x => x.isPlaying);
            Count<Rigidbody>("rigidbodies awake", x => !x.IsSleeping());
            Count<Collider>("colliders", x => x.enabled);
            Count<Animator>("animators", x => x.enabled && x.gameObject.activeInHierarchy);
            Count<MonoBehaviour>("behaviours enabled", x => x.enabled && x.gameObject.activeInHierarchy);
            // The most common behaviour types: who has the most Update() candidates.
            try
            {
                var top = UnityEngine.Object.FindObjectsOfType<MonoBehaviour>()
                    .Where(x => x.enabled && x.gameObject.activeInHierarchy)
                    .GroupBy(x => x.GetIl2CppType().FullName).OrderByDescending(g => g.Count()).Take(25);
                foreach (var g in top) Log($"  behaviour {g.Key}: {g.Count()}");
            }
            catch (Exception e) { Log("behaviour census failed: " + e.Message); }
        }

        private void Count<T>(string name, Func<T, bool> filter) where T : UnityEngine.Object
        {
            try
            {
                var all = UnityEngine.Object.FindObjectsOfType<T>();
                Log($"{name}: {all.Count(filter)} (of {all.Length})");
            }
            catch (Exception e) { Log($"{name}: failed {e.Message}"); }
        }

        private static string Describe(UnityEngine.Object o)
        {
            try { return JsonUtility.ToJson(o); } catch { return o.name; }
        }

        // Native addresses of suspect methods (RVA in GameAssembly.dll), for disassembly.
        private unsafe void LogAddresses()
        {
            var baseAddr = NativeLibrary.Load("GameAssembly.dll");
            foreach (var type in new[] { typeof(MiddenRenderPipelineCulling), typeof(MiddenRenderPipelineInstance), typeof(PhysicsTimeStep), typeof(QualityManager), typeof(FrameTimer), typeof(StreamingManager) })
                foreach (var f in type.GetFields(BindingFlags.NonPublic | BindingFlags.Static).Where(f => f.Name.StartsWith("NativeMethodInfoPtr_")))
                {
                    var info = (IntPtr)f.GetValue(null);
                    if (info == IntPtr.Zero) continue;
                    var code = *(IntPtr*)info;
                    Log($"rva {type.Name}.{f.Name.Substring(20)} 0x{(long)code - (long)baseAddr:X}");
                }
        }

        private void Log(string line)
        {
            lines.Add(line);
            File.WriteAllLines(Path.Combine(OutDir, "results.txt"), lines);
        }
    }
}
