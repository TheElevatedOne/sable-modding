using System.Collections.Generic;
using System.Linq;
using GPUInstancer;
using UnityEngine;

namespace GliderProbe
{
    // Census of GPU Instancer (GLIDER_PROBE_INSTANCER=1), every 20 s: every prototype costs a handful of compute
    // dispatches and draws per frame, whether any of its instances can be seen or not.
    internal sealed unsafe partial class Probe
    {
        private static readonly bool WantInstancer = System.Environment.GetEnvironmentVariable("GLIDER_PROBE_INSTANCER") == "1";
        private float instancerNext = 5f;

        // GeometryUtility.CalculateFrustumPlanes is missing from the game's build. Planes point inwards.
        internal static Vector4[] FrustumPlanes(Camera cam)
        {
            var m = cam.projectionMatrix * cam.worldToCameraMatrix;
            var planes = new Vector4[6];
            for (int i = 0; i < 6; i++)
            {
                float sign = (i & 1) == 0 ? 1f : -1f; int row = i / 2;
                var p = new Vector4(m[3, 0] + sign * m[row, 0], m[3, 1] + sign * m[row, 1], m[3, 2] + sign * m[row, 2], m[3, 3] + sign * m[row, 3]);
                planes[i] = p / new Vector3(p.x, p.y, p.z).magnitude;
            }
            return planes;
        }

        private void InstancerUpdate()
        {
            if (!WantInstancer || Time.realtimeSinceStartup < instancerNext) return;
            instancerNext = Time.realtimeSinceStartup + 20f;
            var cam = Camera.main;
            if (cam == null) return;
            var eye = cam.transform.position;
            var planes = FrustumPlanes(cam);
            Log($"instancer at t={Time.realtimeSinceStartup:0}: {GPUInstancerManager.activeManagerList.Count} managers, occlusion {GPUInstancerManager.ShouldDoOcclusionCulling}");
            foreach (var manager in GPUInstancerManager.activeManagerList)
            {
                if (manager.runtimeDataList == null) continue;
                int total = manager.runtimeDataList.Count, empty = 0, far = 0, unseen = 0, draws = 0, drawsSkippable = 0, noArray = 0;
                var lines = new List<(int n, string text)>();
                for (int i = 0; i < total; i++)
                {
                    var d = manager.runtimeDataList[i];
                    if (d == null || d.prototype == null) continue;
                    int renderers = 0, lods = d.instanceLODs?.Count ?? 0;
                    for (int l = 0; l < lods; l++) foreach (var r in d.instanceLODs[l].renderers) renderers += r.mesh != null ? r.mesh.subMeshCount : 0;
                    int myDraws = renderers * (d.hasShadowCasterBuffer ? 2 : 1);
                    draws += myDraws;
                    if (d.instanceCount == 0 || d.transformationMatrixVisibilityBuffer == null) { empty++; drawsSkippable += d.instanceCount == 0 ? 0 : myDraws; continue; }
                    float nearest = float.MaxValue; int inRange = 0, inView = 0;
                    var array = d.instanceDataArray;
                    float reach = d.prototype.maxDistance;
                    if (array == null) noArray++;
                    else
                    {
                        float radius = d.instanceBounds.extents.magnitude + d.instanceBounds.center.magnitude;
                        for (int k = 0; k < d.instanceCount && k < array.Length; k++)
                        {
                            var m = array[k];
                            var at = new Vector3(m.m03, m.m13, m.m23);
                            float s = Mathf.Max(m.GetColumn(0).magnitude, Mathf.Max(m.GetColumn(1).magnitude, m.GetColumn(2).magnitude));
                            if (s == 0f) continue;
                            float dist = Vector3.Distance(at, eye);
                            nearest = Mathf.Min(nearest, dist - radius * s);
                            if (dist - radius * s > reach) continue;
                            inRange++;
                            bool inside = true;
                            foreach (var p in planes) if (p.x * at.x + p.y * at.y + p.z * at.z + p.w < -radius * s) { inside = false; break; }
                            if (inside) inView++;
                        }
                        if (inRange == 0) { far++; drawsSkippable += myDraws; }
                        else if (inView == 0) { unseen++; drawsSkippable += d.hasShadowCasterBuffer ? 0 : myDraws; }
                    }
                    lines.Add((d.instanceCount, $"{d.instanceCount} of {d.bufferSize} instances, {inRange} in range, {inView} in view, nearest {nearest:0} m, reach {reach:0} m, {lods} LODs, {renderers} draws, shadows {d.hasShadowCasterBuffer}: {d.prototype.name}"));
                }
                Log($"  {manager.GetIl2CppType().Name} '{manager.name}': {total} prototypes: {empty} empty, {far} all out of range, {unseen} none in view, {noArray} without array; {draws} draws, {drawsSkippable} of them pointless");
                foreach (var l in lines.OrderByDescending(l => l.n).Take(12)) Log("    " + l.text);
            }
        }
    }
}
