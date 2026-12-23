using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace GliderProbe
{
    // Census of the game's own occlusion culling (GLIDER_PROBE_CULLING=1), every 20 s: what it manages, how its
    // renderers are grouped and in which state they are, and which renderers it doesn't know.
    internal sealed unsafe partial class Probe
    {
        private static readonly bool WantCulling = System.Environment.GetEnvironmentVariable("GLIDER_PROBE_CULLING") == "1";
        private float cullingNext = 5f;

        private void CullingUpdate()
        {
            if (!WantCulling || Time.realtimeSinceStartup < cullingNext) return;
            cullingNext = Time.realtimeSinceStartup + 20f;
            var culling = MiddenRenderPipelineCulling.Instance;
            if (culling == null) return;
            var managed = new HashSet<int>();
            var kinds = new SortedDictionary<string, int>();
            var states = new int[4];
            var sizes = new SortedDictionary<int, int>();
            var bounds = new List<float>();
            for (int i = 0; i < culling.cullables.Count; i++)
            {
                var c = culling.cullables[i];
                string kind = System.Runtime.InteropServices.Marshal.PtrToStringAnsi(Il2CppInterop.Runtime.IL2CPP.il2cpp_class_get_name(Il2CppInterop.Runtime.IL2CPP.il2cpp_object_get_class(c.Pointer)));
                Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Renderer> renderers = null;
                if (c.TryCast<StaticCullableVolume>() is { } v) { renderers = v.renderers; states[(int)v.currentCullingState & 3]++; bounds.Add(v.bounds.size.magnitude); }
                else if (c.TryCast<TerrainPrefabCullable>() is { } t) { renderers = t.renderers; states[(int)t.currentCullingState & 3]++; bounds.Add(t.bounds.size.magnitude); }
                kinds[kind] = kinds.TryGetValue(kind, out int n) ? n + 1 : 1;
                if (renderers == null) continue;
                foreach (var r in renderers) if (r != null) managed.Add(r.GetInstanceID());
                sizes[renderers.Length] = sizes.TryGetValue(renderers.Length, out n) ? n + 1 : 1;
            }
            bounds.Sort();
            Log($"culling at t={Time.realtimeSinceStartup:0}: {string.Join(", ", kinds.Select(k => $"{k.Value} {k.Key}"))}");
            Log($"  volumes: unknown {states[0]}, culled {states[1]}, shadows only {states[2]}, visible {states[3]}; size median {(bounds.Count > 0 ? bounds[bounds.Count / 2] : 0):0.0} m, 90% {(bounds.Count > 0 ? bounds[bounds.Count * 9 / 10] : 0):0.0} m");
            Log($"  renderers per volume: {string.Join(", ", sizes.Select(s => $"{s.Key}: {s.Value}"))}");
            int all = 0, inside = 0, insideOn = 0, outside = 0, outsideOn = 0, outsideSeen = 0, insideSeen = 0;
            var names = new Dictionary<string, int>();
            foreach (var r in Object.FindObjectsOfType<MeshRenderer>())
            {
                all++;
                bool on = r.enabled;
                if (managed.Contains(r.GetInstanceID())) { inside++; if (on) insideOn++; if (on && r.isVisible) insideSeen++; continue; }
                outside++;
                if (on) outsideOn++;
                if (!on || !r.isVisible) continue;
                outsideSeen++;
                string key = r.transform.parent != null ? r.transform.parent.name : r.name;
                names[key] = names.TryGetValue(key, out int n) ? n + 1 : 1;
            }
            Log($"  mesh renderers: {all}; in volumes {inside} ({insideOn} enabled, {insideSeen} visible); not in volumes {outside} ({outsideOn} enabled, {outsideSeen} visible)");
            Log($"  visible outside, by parent: {string.Join(", ", names.OrderByDescending(k => k.Value).Take(25).Select(k => $"{k.Value} {k.Key}"))}");
        }

        // Upper bound for merging scenery (GLIDER_PROBE_FAKEMERGE=1): in every culling volume only one renderer of each
        // material and shadow mode is drawn, as if the others had been merged into it.
        private static readonly bool FakeMerge = System.Environment.GetEnvironmentVariable("GLIDER_PROBE_FAKEMERGE") == "1";
        private readonly HashSet<System.IntPtr> faked = new HashSet<System.IntPtr>();
        private float fakeNext;
        private int fakeHidden, fakeKept;

        private void FakeMergeUpdate()
        {
            if (!FakeMerge || Time.realtimeSinceStartup < fakeNext) return;
            fakeNext = Time.realtimeSinceStartup + 2f;
            var culling = MiddenRenderPipelineCulling.Instance;
            if (culling == null) return;
            int budget = 400;
            for (int i = 0; i < culling.cullables.Count && budget > 0; i++)
            {
                var v = culling.cullables[i].TryCast<StaticCullableVolume>();
                if (v == null || !faked.Add(v.Pointer)) continue;
                var seen = new HashSet<(int, int)>();
                var renderers = v.renderers; var modes = v.defaultShadowCastingModes;
                for (int k = 0; k < renderers.Length; k++)
                {
                    var r = renderers[k];
                    if (r == null || r.TryCast<MeshRenderer>() == null) continue;
                    budget--;
                    var m = r.sharedMaterial;
                    if (m == null) continue;
                    if (seen.Add((m.GetInstanceID(), (int)modes[k]))) { fakeKept++; continue; }
                    r.forceRenderingOff = true;
                    fakeHidden++;
                }
            }
            if (budget < 400) Log($"fake merge: {fakeHidden} hidden, {fakeKept} drawn, {faked.Count} volumes");
        }
    }
}
