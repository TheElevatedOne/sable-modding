using System.Collections.Generic;
using System.Linq;
using MagicaCloth;
using UnityEngine;

namespace GliderProbe
{
    // Cloth census (GLIDER_PROBE_CLOTH=1): every 20 s the simulated cloths by owner, whether they run, and whether
    // anything of the owner is on screen, with the simulation's own settings and counts.
    internal sealed unsafe partial class Probe
    {
        private static readonly bool WantCloth = System.Environment.GetEnvironmentVariable("GLIDER_PROBE_CLOTH") == "1";
        private float clothNext = 5f;

        private void ClothUpdate()
        {
            if (!WantCloth || Time.realtimeSinceStartup < clothNext) return;
            clothNext = Time.realtimeSinceStartup + 20f;
            var manager = Object.FindObjectOfType<MagicaPhysicsManager>();
            if (manager == null) { Log("cloth: no manager"); return; }
            var time = manager.UpdateTime; var team = manager.Team;
            Log($"cloth at t={Time.realtimeSinceStartup:0}: {time.UpdatePerSecond} steps/s, mode {time.GetUpdateMode()}, iterations {manager.Compute.solverIteration}, teams {team.TeamCount}, active {team.ActiveTeamCount}, particles {manager.Particle.Count}, meshes {manager.Mesh.sharedRenderMeshInfoList?.Count}, colliders {team.ColliderCount}, delay {manager.IsDelay}");
            foreach (var d in Object.FindObjectsOfType<UnityEngine.Playables.PlayableDirector>())
                if (d.GetComponent<TimelineHelper>() == null || d.state == UnityEngine.Playables.PlayState.Playing)
                    Log($"  director {d.name} ({d.gameObject.scene.name}): {d.state}, helper {d.GetComponent<TimelineHelper>() != null}, wrap {d.extrapolationMode}");
            Log($"  cameras: {string.Join(", ", Camera.allCameras.Select(c => $"{c.name} fov {c.fieldOfView:0} at {c.transform.position}"))}");
            var eye = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
            var groups = new Dictionary<string, (int n, int active, int seen, int particles, float near)>();
            foreach (var c in Object.FindObjectsOfType<BaseCloth>())
            {
                var owner = c.GetComponentInParent<Character>();
                var root = owner != null ? owner.transform : c.transform.root;
                bool seen = root.GetComponentsInChildren<Renderer>().Any(r => r.isVisible);
                bool active = c.IsActive();
                float d = Vector3.Distance(eye, c.transform.position);
                string key = $"{c.GetIl2CppType().Name} {(owner != null ? "character " + owner.name : "no character, root " + root.name)}{(c.DistanceDisable_Active ? $" off beyond {c.DistanceDisable_Distance:0} m" : "")}";
                groups.TryGetValue(key, out var g);
                groups[key] = (g.n + 1, g.active + (active ? 1 : 0), g.seen + (seen ? 1 : 0), g.particles + (active ? c.ParticleChunk.dataLength : 0), g.n == 0 ? d : Mathf.Min(g.near, d));
            }
            foreach (var g in groups.OrderByDescending(g => g.Value.particles).Take(30))
                Log($"  {g.Value.particles,5} particles, {g.Value.active}/{g.Value.n} active, {g.Value.seen} on screen, nearest {g.Value.near:0} m: {g.Key}");
            Log($"  all: {groups.Values.Sum(g => g.n)} cloths, {groups.Values.Sum(g => g.active)} active, {groups.Values.Sum(g => g.seen)} on screen");
        }
    }
}
