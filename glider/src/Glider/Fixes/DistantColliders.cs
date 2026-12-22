using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace Glider.Fixes
{
    // Some scenery moves all the time (e.g. the floating "SevenSisterRock" pieces): kinematic rigidbodies with
    // several MeshColliders each. PhysX has to update every moved shape and its interactions every physics step,
    // which is most of the 1.6 ms the physics step costs, even when the player is far away. Measured: switching
    // off the colliders of moving bodies over 100 m away: physics 1.6 -> 1.15 ms, +5-8% fps.
    //
    // Fix: solid (non-trigger) colliders of moving kinematic bodies far from the camera are disabled and switched
    // back on before the camera gets close. Triggers stay on (quests and events may rely on them).
    public sealed class DistantColliders : Optimization
    {
        public override string Category => "Physics";
        public override string Name => "SleepDistantMovingColliders";
        public override string Description =>
            "Disable solid colliders of moving scenery far from the camera (they cost physics time every step).";

        private ConfigEntry<float> distance;
        public static bool Active = true;
        public static int Disabled;

        private sealed class Body { public Rigidbody Rb; public Vector3 Last; public bool Moving; public List<Collider> Off; }
        private readonly Dictionary<int, Body> bodies = new Dictionary<int, Body>();
        private float nextScan, nextDiscover;

        protected override void BindSettings(ConfigFile config)
        {
            distance = config.Bind(Category, "DistantColliderDistance", 120f, "Moving scenery farther than this (m) from the camera has its solid colliders switched off.");
        }

        protected internal override void Apply(GliderPlugin plugin) => GliderDriver.OnUpdate(Tick);

        private void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (!Active) { if (Disabled > 0) RestoreAll(); return; }
            if (now >= nextDiscover) { nextDiscover = now + 15f; Discover(); }
            if (now < nextScan) return;
            nextScan = now + 1f;
            var cam = Camera.main;
            if (cam == null) return;
            var camPos = cam.transform.position;
            float far = distance.Value, near = far * 0.8f;
            var dead = new List<int>();
            foreach (var kv in bodies)
            {
                var b = kv.Value;
                if (b.Rb == null) { dead.Add(kv.Key); continue; }
                var pos = b.Rb.position;
                if ((pos - b.Last).sqrMagnitude > 1e-6f) b.Moving = true;
                b.Last = pos;
                float d = Vector3.Distance(pos, camPos);
                if (b.Off != null)
                {
                    if (d < near || !b.Rb.isKinematic) Restore(b);
                }
                else if (b.Moving && b.Rb.isKinematic && d > far)
                {
                    b.Off = new List<Collider>();
                    foreach (var c in b.Rb.GetComponentsInChildren<Collider>())
                        if (c.enabled && !c.isTrigger && c.attachedRigidbody == b.Rb) { c.enabled = false; b.Off.Add(c); }
                    Disabled += b.Off.Count;
                }
            }
            foreach (var id in dead) { var b = bodies[id]; if (b.Off != null) Disabled -= b.Off.Count; bodies.Remove(id); }
        }

        private void Restore(Body b)
        {
            foreach (var c in b.Off) if (c != null) c.enabled = true;
            Disabled -= b.Off.Count;
            b.Off = null;
        }

        private void RestoreAll() { foreach (var b in bodies.Values) if (b.Off != null) Restore(b); }

        private void Discover()
        {
            foreach (var rb in Object.FindObjectsOfType<Rigidbody>())
            {
                int id = rb.GetInstanceID();
                if (bodies.ContainsKey(id) || !rb.isKinematic) continue;
                if (rb.GetComponentInParent<SableCharacterController>() != null || rb.GetComponentInParent<Vehicle>() != null) continue;
                bodies[id] = new Body { Rb = rb, Last = rb.position };
            }
        }
    }
}
