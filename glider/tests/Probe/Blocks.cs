using System.Linq;
using UnityEngine;

namespace GliderProbe
{
    // Which renderers in view carry a property block (GLIDER_PROBE_BLOCKS=1), every 6 s of a drive? Those are drawn one
    // by one instead of together by the SRP batcher.
    internal sealed unsafe partial class Probe
    {
        private static readonly bool WantBlocks = System.Environment.GetEnvironmentVariable("GLIDER_PROBE_BLOCKS") == "1";
        private float blocksNext;

        private void BlocksUpdate()
        {
            if (!WantBlocks || Time.realtimeSinceStartup < blocksNext) return;
            blocksNext = Time.realtimeSinceStartup + 6f;
            var seen = Object.FindObjectsOfType<Renderer>().Where(r => r.isVisible).ToArray();
            var with = seen.Where(r => r.HasPropertyBlock()).ToArray();
            Log($"  blocks: {with.Length} of {seen.Length} renderers in view, {with.Sum(r => r.sharedMaterials.Length)} of {seen.Sum(r => r.sharedMaterials.Length)} materials, at {Picnic.Player.Position}");
            string Kind(Renderer r)
            {
                var m = r.sharedMaterial;
                string scripts = string.Join("+", r.GetComponents<Component>().Select(c => c.GetIl2CppType().Name).Where(n => n != "Transform" && n != "MeshFilter").Distinct().Take(6));
                return $"{(m == null ? "no material" : m.shader.name)} [{scripts}] in {r.transform.root.name}";
            }
            foreach (var g in with.GroupBy(Kind).OrderByDescending(g => g.Count()).Take(10)) Log($"    {g.Count()} x {g.Key}, e.g. {g.First().name}");
        }
    }
}
