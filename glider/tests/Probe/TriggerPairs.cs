using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace GliderProbe
{
    // What PhysX's trigger pairs are made of (GLIDER_PROBE_PAIRS=1), every 20 s: triggers on bodies that move, how many
    // other colliders they touch by kind, and whether any script on either side listens.
    internal sealed unsafe partial class Probe
    {
        private static readonly bool WantPairs = System.Environment.GetEnvironmentVariable("GLIDER_PROBE_PAIRS") == "1";
        private float pairsNext = 5f;

        private void PairsUpdate()
        {
            if (!WantPairs || Time.realtimeSinceStartup < pairsNext) return;
            pairsNext = Time.realtimeSinceStartup + 20f;
            // Things a script moves every physics step: with solid colliders they also move those, which costs far more.
            foreach (var g in Object.FindObjectsOfType<NoiseShake>().Select(s => (s, n: s.GetComponentsInChildren<Collider>().Count(c => c.enabled))).GroupBy(x => x.s.name).OrderByDescending(g => g.Sum(x => x.n)).Take(8))
                Log($"  shaking: {g.Count()} x '{g.Key}', {g.Sum(x => x.n)} enabled colliders, rigidbody {g.Count(x => x.s.GetComponentInParent<Rigidbody>() != null)}, nearest {g.Min(x => Vector3.Distance(x.s.transform.position, Camera.main.transform.position)):0} m, in view {g.Count(x => x.s.GetComponentsInChildren<Renderer>().Any(r => r.isVisible))}");
            var bodies = Object.FindObjectsOfType<Rigidbody>();
            int awake = bodies.Count(b => !b.IsSleeping());
            Log($"trigger pairs at t={Time.realtimeSinceStartup:0}: {bodies.Length} bodies, {awake} awake, {bodies.Count(b => b.isKinematic)} kinematic");
            var lines = new List<(int cost, string text)>();
            foreach (var body in bodies)
            {
                foreach (var c in body.GetComponentsInChildren<Collider>())
                {
                    if (c.attachedRigidbody?.Pointer != body.Pointer || !c.enabled) continue;     // (the interop classes have no == of their own)
                    var b = c.bounds;
                    float radius = b.extents.magnitude;
                    if (!c.isTrigger && body.IsSleeping()) continue;
                    int mask = 0;
                    for (int l = 0; l < 32; l++) if (!Physics.GetIgnoreLayerCollision(c.gameObject.layer, l)) mask |= 1 << l;
                    var hits = Physics.OverlapSphere(b.center, radius, mask, QueryTriggerInteraction.Collide);
                    int meshes = 0, terrain = 0, triggers = 0, other = 0;
                    var layers = new Dictionary<string, int>();
                    foreach (var h in hits)
                    {
                        if (h.attachedRigidbody?.Pointer == body.Pointer) continue;
                        // Unity keeps no pair for two triggers' owners unless one of them moves; a solid collider only
                        // makes a trigger pair with triggers.
                        if (!c.isTrigger && !h.isTrigger) continue;
                        if (h.isTrigger) triggers++;
                        else if (h.TryCast<MeshCollider>() is { } m) { meshes++; }
                        else if (h.TryCast<TerrainCollider>() != null) terrain++;
                        else other++;
                        string layer = LayerMask.LayerToName(h.gameObject.layer) + (h.TryCast<MeshCollider>() is { } mc ? (mc.convex ? " convex" : " mesh") : "");
                        layers[layer] = layers.TryGetValue(layer, out int n) ? n + 1 : 1;
                    }
                    int cost = meshes * 20 + terrain * 20 + triggers + other;
                    if (cost == 0) continue;
                    lines.Add((cost, $"{(c.isTrigger ? "trigger" : "solid")} {c.GetIl2CppType().Name} r={radius:0.0} '{c.name}' on '{body.name}' layer {LayerMask.LayerToName(c.gameObject.layer)} {(body.isKinematic ? "kinematic" : "dynamic")} {(body.IsSleeping() ? "asleep" : "awake")}: {meshes} meshes, {terrain} terrains, {triggers} triggers, {other} others; {string.Join(", ", layers.OrderByDescending(x => x.Value).Take(6).Select(x => $"{x.Value} {x.Key}"))}"));
                }
            }
            foreach (var l in lines.OrderByDescending(l => l.cost).Take(22)) Log("  " + l.text);
            Log($"  {lines.Count} colliders with pairs, {lines.Sum(l => l.cost)} cost units");
        }
    }
}
