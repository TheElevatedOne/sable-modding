using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using Glider.Native;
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
        public override string Status => $"{off} colliders asleep";

        private ConfigEntry<float> distance;
        private int off;

        private sealed class Body
        {
            public Rigidbody Rb;
            public Vector3 Last;
            public bool Moving, Empty;           // Empty: moves, but has no solid collider
            public float Radius;                // from its position to the far end of its colliders
            public List<Collider> Off;
        }

        private readonly Dictionary<int, Body> bodies = new Dictionary<int, Body>();
        private readonly List<int> dead = new List<int>();
        private readonly List<Rigidbody> candidates = new List<Rigidbody>();
        private float nextScan, nextDiscover;
        private int candidate;
        private bool searched;

        protected override void BindSettings(ConfigFile config)
        {
            distance = config.Bind(Category, "DistantColliderDistance", 120f, "Moving scenery farther than this (m) from the camera has its solid colliders switched off.");
        }

        protected internal override void Apply(GliderPlugin plugin)
        {
            Arrivals.Install();
            GliderDriver.OnUpdate(this, Tick);
        }

        protected override void Switched(bool on)
        {
            if (on) return;
            foreach (var b in bodies.Values) if (b.Off != null) Restore(b);
        }

        private void Tick()
        {
            float now = Engine.Now;
            Discover(now);
            if (!View.Exists) return;
            var camPos = View.Eye;
            // After a fast travel the player stands on whatever is there at once.
            if (now < nextScan && !View.Jumped) return;
            nextScan = now + 1f;
            float far = distance.Value, near = far * 0.8f;
            foreach (var kv in bodies)
            {
                var b = kv.Value;
                if (b.Rb == null) { dead.Add(kv.Key); continue; }
                var pos = b.Rb.position;
                if (Calc.Distance2(pos, b.Last) > 1e-6f) b.Moving = true;
                b.Last = pos;
                float d = Calc.Distance(pos, camPos) - b.Radius;
                if (b.Off != null)
                {
                    if (d < near || !b.Rb.isKinematic) Restore(b);
                }
                else if (b.Moving && !b.Empty && d > far && b.Rb.isKinematic) Sleep(b, pos);
            }
            foreach (var id in dead) { if (bodies[id].Off != null) off -= bodies[id].Off.Count; bodies.Remove(id); }
            dead.Clear();
        }

        private void Sleep(Body b, Vector3 position)
        {
            var found = new List<Collider>();
            float radius = 0f;
            foreach (var c in b.Rb.GetComponentsInChildren<Collider>())
            {
                if (!c.enabled || c.isTrigger || c.attachedRigidbody != b.Rb) continue;
                var bounds = c.bounds;
                radius = Math.Max(radius, Calc.Distance(bounds.m_Center, position) + Calc.Length(bounds.m_Extents));
                found.Add(c);
            }
            // Something big (an island, a ship) can reach the player from far away: measured from its edge.
            if (radius > b.Radius) { b.Radius = radius; return; }
            if (found.Count == 0) { b.Empty = true; return; }
            foreach (var c in found) c.enabled = false;
            b.Off = found;
            off += found.Count;
        }

        private void Restore(Body b)
        {
            foreach (var c in b.Off) if (c != null) c.enabled = true;
            off -= b.Off.Count;
            b.Off = null;
        }

        private void Discover(float now)
        {
            bool lost = false;
            if (Arrivals.Bodies.Available && searched)
                while (Arrivals.Bodies.Next(out var ptr, out lost))
                    if (Engine.Alive(ptr)) candidates.Add(new Rigidbody(ptr));
            if (!searched || lost || (!Arrivals.Bodies.Available && now >= nextDiscover))
            {
                searched = true;
                nextDiscover = now + 15f;
                candidates.Clear();
                foreach (var rb in UnityEngine.Object.FindObjectsOfType<Rigidbody>()) candidates.Add(rb);
            }
            // Only bodies that scripts move are of interest, which a body can become later: all are asked again and again,
            // a few per frame.
            for (int i = 0; i < 4 && candidates.Count > 0; i++)
            {
                if (++candidate >= candidates.Count) candidate = 0;
                var rb = candidates[candidate];
                bool gone = !Engine.Alive(rb.Pointer);
                if (!gone && !rb.isKinematic) continue;
                candidates[candidate] = candidates[candidates.Count - 1];
                candidates.RemoveAt(candidates.Count - 1);
                if (gone || bodies.ContainsKey(rb.GetInstanceID())) continue;
                if (rb.GetComponentInParent<SableCharacterController>() != null || rb.GetComponentInParent<Vehicle>() != null) continue;
                bodies[rb.GetInstanceID()] = new Body { Rb = rb, Last = rb.position };
            }
        }
    }
}
