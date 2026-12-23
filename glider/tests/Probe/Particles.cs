using System.Collections.Generic;
using System.Linq;
using Picnic;
using UnityEngine;

namespace GliderProbe
{
    // Census of the particle effects (GLIDER_PROBE_PARTICLES=1), every 20 s: how many are simulated although nobody can
    // see them, and why (their culling mode).
    internal sealed unsafe partial class Probe
    {
        private static readonly bool WantParticles = System.Environment.GetEnvironmentVariable("GLIDER_PROBE_PARTICLES") == "1";
        private float particlesNext = 12f;
        private readonly HashSet<string> particleShapes = new HashSet<string>();
        private static readonly delegate* unmanaged[Cdecl]<System.IntPtr*, int> particleCulling =
            (delegate* unmanaged[Cdecl]<System.IntPtr*, int>)Il2CppInterop.Runtime.IL2CPP.il2cpp_resolve_icall("UnityEngine.ParticleSystem/MainModule::get_cullingMode_Injected");

        private void ParticlesUpdate()
        {
            if (!WantParticles || Time.realtimeSinceStartup < particlesNext) return;
            particlesNext = Time.realtimeSinceStartup + 20f;
            var cam = Camera.main;
            if (cam == null) return;
            var eye = cam.transform.position;
            var groups = new Dictionary<string, (int n, int particles)>();
            var names = new Dictionary<string, (int n, int particles, float near)>();
            int all = 0;
            foreach (var p in Object.FindObjectsOfType<ParticleSystem>())
            {
                all++;
                if (!p.IsAlive(false)) { Count(groups, "nothing alive", 0); continue; }
                var r = p.GetComponent<ParticleSystemRenderer>();
                bool seen = r != null && r.enabled && r.isVisible;
                var main = p.main;
                var ptr = p.Pointer;                            // a MainModule is just a reference to its effect
                string mode = particleCulling == null ? "?" : particleCulling(&ptr) switch { 0 => "automatic", 1 => "pause and catch up", 2 => "pause", 3 => "always", var x => x.ToString() };
                string kind = $"{(seen ? "seen" : r == null || !r.enabled ? "no renderer" : "unseen")} {mode}{(main.loop ? " looping" : "")}{(p.isPaused ? " paused" : "")} {main.simulationSpace}";
                Count(groups, kind, p.particleCount);
                if (main.loop && particleShapes.Add(p.name.Split('(')[0].Trim()))
                {
                    var s = p.shape; var b = r != null ? r.bounds : default;
                    Log($"    effect {p.name}: {mode}, shape {s.shapeType} scale {s.scale} radius {s.radius:0.#}, object scale {p.transform.lossyScale}, lifetime {main.startLifetimeMultiplier:0.#} s of {main.duration:0.#}, {p.particleCount} particles in {b.size}, shadows {(r != null ? r.shadowCastingMode.ToString() : "-")}");
                }
                if (seen) continue;
                string name = $"{p.name.Split('(')[0].Trim()} [{mode}{(main.loop ? " looping" : "")}]";
                float d = Vector3.Distance(p.transform.position, eye);
                var o = names.TryGetValue(name, out var was) ? was : (0, 0, 1e9f);
                names[name] = (o.Item1 + 1, o.Item2 + p.particleCount, Mathf.Min(o.Item3, d));
            }
            Log($"particle effects at t={Time.realtimeSinceStartup:0}: {all}; " + string.Join("; ", groups.OrderByDescending(g => g.Value.particles).Select(g => $"{g.Value.n} {g.Key} ({g.Value.particles})")));
            foreach (var n in names.OrderByDescending(n => n.Value.particles).Take(10)) Log($"    unseen: {n.Value.n} x {n.Key}, {n.Value.particles} particles, nearest {n.Value.near:0} m");
        }

        // GLIDER_PROBE_CATCHUP=1: after every frame of more than 20 ms, the effects that had just come into view. An effect
        // that the engine paused itself makes up for the missed time in that very frame.
        private static readonly bool WantCatchUp = System.Environment.GetEnvironmentVariable("GLIDER_PROBE_CATCHUP") == "1";
        private sealed class Watched { public ParticleSystem System; public ParticleSystemRenderer Renderer; public bool Seen; public float Since; }
        private readonly Dictionary<int, Watched> watched = new Dictionary<int, Watched>();
        private float watchNext;

        private void CatchUpUpdate()
        {
            if (!WantCatchUp) return;
            float now = Time.realtimeSinceStartup, ms = Time.unscaledDeltaTime * 1000f;
            var gone = new List<int>();
            foreach (var (id, w) in watched)
            {
                if (w.System == null || w.Renderer == null) { gone.Add(id); continue; }
                bool seen = w.Renderer.isVisible;
                if (seen && !w.Seen && ms > 20f)
                {
                    var ptr = w.System.Pointer; var main = w.System.main;
                    string path = w.System.name; for (var p = w.System.transform.parent; p != null; p = p.parent) path = p.name + "/" + path;
                    Log($"  catch-up {ms:0} ms: {path}: mode {particleCulling(&ptr)}{(main.loop ? " looping" : "")}{(main.prewarm ? " prewarmed" : "")}{(w.System.isPaused ? " paused" : "")}, {main.simulationSpace}, " +
                        $"{w.System.particleCount} particles of {main.maxParticles}, lifetime {main.startLifetimeMultiplier:0.#}, shadows {w.Renderer.shadowCastingMode}, " +
                        $"known for {now - w.Since:0} s, {Vector3.Distance(w.System.transform.position, Player.Position):0} m away");
                }
                w.Seen = seen;
            }
            foreach (var id in gone) watched.Remove(id);
            if (now < watchNext) return;
            watchNext = now + 1f;
            foreach (var p in Object.FindObjectsOfType<ParticleSystem>())
            {
                if (watched.ContainsKey(p.GetInstanceID())) continue;
                var r = p.GetComponent<ParticleSystemRenderer>();
                if (r != null) watched[p.GetInstanceID()] = new Watched { System = p, Renderer = r, Seen = r.isVisible, Since = now };
            }
        }

        private static void Count(Dictionary<string, (int n, int particles)> d, string key, int particles)
        {
            var o = d.TryGetValue(key, out var was) ? was : (0, 0);
            d[key] = (o.Item1 + 1, o.Item2 + particles);
        }
    }
}
