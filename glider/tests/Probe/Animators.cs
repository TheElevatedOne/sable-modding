using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace GliderProbe
{
    // Census of the animators that still run (GLIDER_PROBE_ANIMATORS=1), every 20 s: how far away they are, whether the
    // camera or only a shadow map sees them, and what they belong to.
    internal sealed unsafe partial class Probe
    {
        private static readonly bool WantAnimators = System.Environment.GetEnvironmentVariable("GLIDER_PROBE_ANIMATORS") == "1";
        private float animatorsNext = 5f;

        private void AnimatorsUpdate()
        {
            if (!WantAnimators || Time.realtimeSinceStartup < animatorsNext) return;
            animatorsNext = Time.realtimeSinceStartup + 20f;
            var cam = Camera.main;
            if (cam == null) return;
            var eye = cam.transform.position;
            var planes = FrustumPlanes(cam);
            var all = Object.FindObjectsOfType<Animator>();
            int[] near = new int[5], inView = new int[5];
            var names = new Dictionary<string, (int n, int view, float bones)>();
            foreach (var a in all)
            {
                if (!a.isActiveAndEnabled) continue;
                float d = Vector3.Distance(a.transform.position, eye);
                int k = d < 40f ? 0 : d < 80f ? 1 : d < 160f ? 2 : d < 320f ? 3 : 4;
                near[k]++;
                var p = a.transform.position; bool seen = true;
                foreach (var f in planes) if (f.x * p.x + f.y * p.y + f.z * p.z + f.w < -3f) { seen = false; break; }
                if (seen) inView[k]++;
                string name = $"{a.name.Split('(')[0].Trim()} {(k == 0 ? "<40" : k == 1 ? "<80" : k == 2 ? "<160" : k == 3 ? "<320" : ">320")} m {a.cullingMode} {a.updateMode}";
                var e = names.TryGetValue(name, out var old) ? old : default;
                names[name] = (e.n + 1, e.view + (seen ? 1 : 0), e.bones + a.GetComponentsInChildren<Transform>().Length);
            }
            Log($"animators at t={Time.realtimeSinceStartup:0}: {all.Length} in the world, running by distance (<40, <80, <160, <320, more): {string.Join(" ", near)}; of those in view {string.Join(" ", inView)}");
            foreach (var n in names.OrderByDescending(n => n.Value.bones).Take(14)) Log($"    {n.Value.n} x {n.Key}, {n.Value.view} in view, {n.Value.bones / n.Value.n:0} transforms each");
        }
    }
}
