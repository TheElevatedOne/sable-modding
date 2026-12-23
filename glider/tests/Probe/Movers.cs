using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace GliderProbe
{
    // Census of everything that moves (GLIDER_PROBE_MOVERS=1), every 25 s: which transforms changed within one frame and
    // within twelve, grouped by the topmost one that did. Everything that moves costs the engine a pass over its
    // hierarchy for renderers, colliders, sounds and particles.
    internal sealed unsafe partial class Probe
    {
        private static readonly bool WantMovers = System.Environment.GetEnvironmentVariable("GLIDER_PROBE_MOVERS") == "1";
        private float moversNext = 15f;
        private int moversPhase, moversFrame;
        private Transform[] moversAll;

        private void MoversUpdate()
        {
            if (!WantMovers) return;
            if (!shakesCounted)
            {
                shakesCounted = true;
                new HarmonyLib.Harmony("gliderprobe.movers").Patch(HarmonyLib.AccessTools.Method(typeof(NoiseShake), "FixedUpdate"), prefix: new HarmonyLib.HarmonyMethod(typeof(Probe), nameof(Shaken)));
                new HarmonyLib.Harmony("gliderprobe.movers").Patch(HarmonyLib.AccessTools.Method(typeof(PlayerTrigger), "Update"), prefix: new HarmonyLib.HarmonyMethod(typeof(Probe), nameof(Triggered)));
            }
            if (moversPhase == 0)
            {
                if (Time.realtimeSinceStartup < moversNext || Camera.main == null) return;
                moversAll = Object.FindObjectsOfType<Transform>();
                foreach (var t in moversAll) t.hasChanged = false;
                moversPhase = 1; moversFrame = Time.frameCount;
            }
            else if (moversPhase == 1 && Time.frameCount >= moversFrame + 2)
            {
                Moved("one frame", 8);
                foreach (var g in Object.FindObjectsOfType<Cinemachine.CinemachineVirtualCameraBase>().GroupBy(c => $"{c.m_StandbyUpdate}{(Cinemachine.CinemachineCore.Instance.IsLive(c.Cast<Cinemachine.ICinemachineCamera>()) ? " live" : "")}"))
                    Log($"  virtual cameras {g.Key}: {g.Count()} ({string.Join(", ", g.Take(8).Select(c => c.name))})");
                foreach (var t in moversAll) if (t != null) t.hasChanged = false;
                moversPhase = 2; moversFrame = Time.frameCount;
                shakes = 0; shaken.Clear(); triggered = 0;
            }
            else if (moversPhase == 2 && Time.frameCount >= moversFrame + 12)
            {
                Moved("twelve frames", 26);
                Log($"  shaking: {shakes} calls in {Time.frameCount - moversFrame} frames for {shaken.Count} objects of {Object.FindObjectsOfType<NoiseShake>().Length}; Glider: {Glider.GliderPlugin.Find("SkipUnseenShaking")?.Status}");
                Log($"  player triggers: {triggered} calls in these frames for {Object.FindObjectsOfType<PlayerTrigger>().Length} triggers");
                foreach (var m in Object.FindObjectsOfType<AutoMoveAndRotate>())
                    Log($"  mover {m.name}: moves {m.moveUnitsPerSecond.value.ToString()} {m.moveUnitsPerSecond.space}, turns {m.rotateDegreesPerSecond.value.ToString()} {m.rotateDegreesPerSecond.space}, {Vector3.Distance(m.transform.position, Camera.main.transform.position):0} m away, {m.GetComponentsInChildren<Collider>().Length} colliders, {m.GetComponentsInChildren<Renderer>().Count(r => r.isVisible)} visible");
                Log($"  turning: Glider {Glider.GliderPlugin.Find("RestFarTurningRocks")?.Status}; wind zones: {string.Join(", ", Object.FindObjectsOfType<WindZone>().Select(w => $"{w.name} {w.mode} {w.windMain}"))}");
                foreach (var g in Object.FindObjectsOfType<Tree>().GroupBy(x => { var r = x.GetComponent<Renderer>(); var m = r != null ? r.sharedMaterial : null; return m == null ? "no material" : $"{m.shader.name}, reads _Wind: {m.HasProperty("_Wind")}, speedtree {x.hasSpeedTreeWind}"; }))
                    Log($"  trees {g.Key}: {g.Count()}, {g.Count(x => x.GetComponent<Renderer>() is { isVisible: true })} visible, e.g. {g.First().name}");
                Solvers("dynamic bones", Object.FindObjectsOfType<DynamicBone>());
                Solvers("inverse kinematics", Object.FindObjectsOfType<RootMotion.SolverManager>());
                moversAll = null; moversPhase = 0; moversNext = Time.realtimeSinceStartup + 25f;
            }
        }

        // Scripts that move bones in every frame: whose they are, and whether their animator runs and anything of them is seen.
        private void Solvers<T>(string what, IEnumerable<T> all) where T : MonoBehaviour
        {
            foreach (var g in all.Where(s => s.isActiveAndEnabled).GroupBy(s =>
                     {
                         var animator = s.GetComponentInParent<Animator>();
                         bool seen = (animator != null ? animator.transform : s.transform).GetComponentsInChildren<Renderer>().Any(r => r.isVisible);
                         return $"{s.GetIl2CppType().Name}, animator {(animator == null ? "none" : animator.enabled ? "runs" : "rests")}, {(seen ? "seen" : "unseen")}";
                     }).OrderByDescending(g => g.Count()))
                Log($"  {what} {g.Key}: {g.Count()} ({string.Join(", ", g.GroupBy(s => s.transform.root.name + "/" + s.name).OrderByDescending(n => n.Count()).Take(5).Select(n => n.Key + (n.Count() > 1 ? " x" + n.Count() : "")))})");
        }

        private static bool shakesCounted;
        private static int shakes;
        private static readonly HashSet<System.IntPtr> shaken = new HashSet<System.IntPtr>();
        private static int triggered;
        private static void Triggered() => triggered++;
        private static void Shaken(NoiseShake __instance) { shakes++; shaken.Add(__instance.Pointer); }

        private void Moved(string over, int top)
        {
            var eye = Camera.main.transform.position;
            var changed = new HashSet<System.IntPtr>();
            foreach (var t in moversAll) if (t != null && t.hasChanged) changed.Add(t.Pointer);
            var groups = new Dictionary<string, (int n, int transforms, int seen, int renderers, float near)>();
            foreach (var t in moversAll)
            {
                if (t == null || !changed.Contains(t.Pointer)) continue;
                var parent = t.parent;
                if (parent != null && changed.Contains(parent.Pointer)) continue;
                var parts = new List<string>();
                foreach (var c in t.GetComponents<Component>())
                {
                    if (c == null) continue;
                    var n = c.GetIl2CppType().Name;
                    if (n is not ("Transform" or "MeshFilter" or "MeshRenderer")) parts.Add(n);
                }
                // The script that moves it is often further up.
                string mover = "";
                for (var p = parent; p != null && mover == ""; p = p.parent)
                {
                    var a = p.GetComponent<Animator>();
                    if (a != null) mover = $" < Animator {p.name}{(a.enabled ? "" : " (off)")}";
                }
                var renderers = t.GetComponentsInChildren<Renderer>();
                bool seen = false;
                foreach (var r in renderers) if (r.isVisible) { seen = true; break; }
                string key = (parts.Count > 0 ? string.Join("+", parts.Distinct().Take(5)) : "[" + t.name.Split('(')[0].TrimEnd(' ', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9') + "]") + mover;
                var g = groups.TryGetValue(key, out var old) ? old : (0, 0, 0, 0, 1e9f);
                groups[key] = (g.Item1 + 1, g.Item2 + t.GetComponentsInChildren<Transform>().Length, g.Item3 + (seen ? 1 : 0), g.Item4 + renderers.Length, Mathf.Min(g.Item5, Vector3.Distance(t.position, eye)));
            }
            Log($"moved within {over} at t={Time.realtimeSinceStartup:0}: {changed.Count} of {moversAll.Length} transforms, {groups.Values.Sum(g => g.n)} tops");
            // Hierarchies are looked through as a whole when anything in them moved.
            var roots = new Dictionary<System.IntPtr, (string name, int size, int moved)>();
            foreach (var t in moversAll)
            {
                if (t == null || !changed.Contains(t.Pointer)) continue;
                var root = t.root;
                var r = roots.TryGetValue(root.Pointer, out var was) ? was : (root.name, root.hierarchyCount, 0);
                roots[root.Pointer] = (r.Item1, r.Item2, r.Item3 + 1);
            }
            Log($"  {roots.Values.Sum(r => r.size)} transforms in the hierarchies that moved; the largest: " + string.Join(", ", roots.Values.OrderByDescending(r => r.size).Take(14).Select(r => $"{r.name} {r.moved} of {r.size}")));
            foreach (var g in groups.OrderByDescending(g => g.Value.transforms).Take(top))
                Log($"    {g.Value.n} x {g.Key}: {g.Value.transforms} transforms, {g.Value.renderers} renderers, {g.Value.seen} seen, nearest {g.Value.near:0} m");
        }
    }
}
