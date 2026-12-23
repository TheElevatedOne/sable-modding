using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using MagicaCloth;
using UnityEngine;

namespace Glider.Fixes
{
    // Cloth (tents, flags, clothes) is simulated for everything that is loaded, however far away it is: on a drive
    // through the desert that was 24,700 cloth particles 1-2 km away, none of them on screen. They kept Unity's job
    // threads busy for almost half of their time, and with few CPU cores the main thread has to help those out.
    //
    // Fix: cloth that is off screen, or too far away for its movement to be seen, is switched off the way the cloth
    // system does it itself (blend weight 0, PhysicsTeam.UserBlendWeight) and blended in again when it comes near or into
    // view. The cloth system stops altogether while no cloth is active.
    public sealed class ClothSleep : Optimization
    {
        public override string Category => "Animation";
        public override string Name => "SleepUnseenCloth";
        public override string Description =>
            "Don't simulate cloth that is off screen or too far away to see it move (the game simulates every tent and robe within ~2 km).";
        public override string Status => $"{asleep} of {entries.Count} asleep";

        private ConfigEntry<float> wakeDistance, smallest;

        private const float CutsceneDistance = 150f, FadeIn = 0.3f, FadeOut = 0.6f;

        private sealed class Entry
        {
            public BaseCloth Cloth;
            public Transform Transform;         // of the cloth component
            public Renderer[] Renderers;        // what the cloth moves
            public float Radius;                // around Transform, enclosing those
            public float Authored;              // the game's own blend weight
            public float Weight = 1f;           // share of it that is applied now
            public bool Awake = true;
        }

        private readonly List<Entry> entries = new List<Entry>();
        private readonly List<Entry> fading = new List<Entry>();
        private readonly Queue<BaseCloth> created = new Queue<BaseCloth>();
        private static ClothSleep instance;
        private int cursor, asleep, cameras;
        private readonly Vector3[] eyes = new Vector3[8];
        private readonly float[] zoom = new float[8];       // size / distance -> share of the screen height
        private Vector3 lastEye;

        protected override void BindSettings(ConfigFile config)
        {
            wakeDistance = config.Bind(Category, "ClothWakeDistance", 40f,
                "Cloth within this distance (m) of the camera is always simulated, visible or not.");
            smallest = config.Bind(Category, "ClothSmallestSize", 1.5f,
                "Visible cloth sleeps when it is smaller than this many percent of the screen height.");
        }

        protected internal override void Apply(GliderPlugin plugin)
        {
            instance = this;
            Cutscene.Watch();
            new Harmony(GliderPlugin.Guid + ".cloth").Patch(AccessTools.Method(typeof(PhysicsManagerTeamData), nameof(PhysicsManagerTeamData.CreateTeam)),
                postfix: new HarmonyMethod(typeof(ClothSleep), nameof(Created)));
            GliderDriver.OnUpdate(this, Tick);
        }

        protected override void Switched(bool on)
        {
            if (on) return;
            foreach (var e in entries)
                if (e.Cloth != null) e.Cloth.UserBlendWeight = e.Authored;
            foreach (var e in entries) { e.Weight = 1f; e.Awake = true; }
            fading.Clear();
            asleep = 0;
        }

        // The cloth system registers every cloth once, when it is set up.
        private static void Created(PhysicsTeam team)
        {
            var cloth = team?.TryCast<BaseCloth>();
            if (cloth != null) instance.created.Enqueue(cloth);
        }

        private void Tick()
        {
            for (int i = 0; i < 4 && created.Count > 0; i++) Add(created.Dequeue());
            if (entries.Count == 0) return;
            LookAround();
            if (cameras == 0) return;

            // Every cloth is looked at a few times a second, all at once after the camera jumped.
            bool jumped = Calc.Distance2(eyes[0], lastEye) > 20f * 20f;
            lastEye = eyes[0];
            int n = jumped ? entries.Count : Math.Min(entries.Count, Math.Max(2, entries.Count / 12));
            for (int k = 0; k < n && entries.Count > 0; k++)
            {
                if (cursor >= entries.Count) cursor = 0;
                var e = entries[cursor];
                if (!Engine.Alive(e.Cloth.Pointer))
                {
                    if (!e.Awake) asleep--;
                    fading.Remove(e);
                    entries.RemoveAt(cursor);
                    continue;
                }
                cursor++;
                bool awake = Wanted(e, out bool visible);
                if (awake == e.Awake) continue;
                e.Awake = awake;
                asleep += awake ? -1 : 1;
                if (!awake && !visible) { Set(e, 0f); fading.Remove(e); }
                else if (!fading.Contains(e)) fading.Add(e);
            }
            float dt = Engine.Delta;
            for (int i = fading.Count - 1; i >= 0; i--)
            {
                var e = fading[i];
                if (!Engine.Alive(e.Cloth.Pointer)) { fading.RemoveAt(i); continue; }
                float w = e.Awake ? Math.Min(1f, e.Weight + dt / FadeIn) : Math.Max(0f, e.Weight - dt / FadeOut);
                Set(e, w);
                if (w == (e.Awake ? 1f : 0f)) fading.RemoveAt(i);
            }
        }

        private static void Set(Entry e, float weight)
        {
            e.Weight = weight;
            e.Cloth.UserBlendWeight = weight * e.Authored;
        }

        private bool Wanted(Entry e, out bool visible)
        {
            visible = false;
            foreach (var r in e.Renderers)
                if (Engine.Alive(r.Pointer) && Engine.Visible(r.Pointer)) { visible = true; break; }
            var at = Engine.Position(e.Transform.Pointer);
            float near = Cutscene.Playing ? CutsceneDistance : wakeDistance.Value, share = 0f;
            // A little reluctant to change, so that nothing flips back and forth at the limit.
            if (e.Awake) near *= 1.15f;
            for (int i = 0; i < cameras; i++)
            {
                float distance = Calc.Distance(at, eyes[i]) - e.Radius;
                if (distance < near) return true;
                share = Math.Max(share, 2f * e.Radius / distance * zoom[i]);
            }
            return visible && share * 100f > smallest.Value * (e.Awake ? 0.85f : 1f);
        }

        private float nextLook;
        private readonly List<(Camera Camera, Transform Place)> all = new List<(Camera, Transform)>();

        private void LookAround()
        {
            float now = Engine.Now;
            if (now >= nextLook)
            {
                nextLook = now + 0.5f;
                all.Clear();
                foreach (var c in Camera.allCameras) if (c != null) all.Add((c, c.transform));
            }
            cameras = 0;
            foreach (var (c, place) in all)
            {
                if (cameras == eyes.Length || !Engine.Alive(c.Pointer) || !Engine.Alive(place.Pointer)) continue;
                eyes[cameras] = Engine.Position(place.Pointer);
                zoom[cameras++] = Engine.Zoom(c.Pointer);
            }
        }

        private void Add(BaseCloth cloth)
        {
            if (cloth == null) return;
            // The player's own clothes always move.
            if (cloth.GetComponentInParent<SableCharacterController>() != null) return;
            var renderers = Renderers(cloth);
            if (renderers.Count == 0) return;
            var transform = cloth.transform;
            var at = transform.position;
            float radius = 0.5f;
            foreach (var r in renderers)
            {
                var b = r.bounds;
                radius = Math.Max(radius, Calc.Distance(b.m_Center, at) + Calc.Length(b.m_Extents));
            }
            entries.Add(new Entry { Cloth = cloth, Transform = transform, Renderers = renderers.ToArray(), Radius = radius, Authored = cloth.UserBlendWeight });
        }

        // The renderers a cloth deforms. Cloth made of bones doesn't know them: those of its character then, or the
        // first ones found on the way up.
        private static List<Renderer> Renderers(BaseCloth cloth)
        {
            var found = new List<Renderer>();
            var deformer = cloth.TryCast<MagicaMeshCloth>()?.Deformer ?? cloth.TryCast<MagicaMeshSpring>()?.Deformer;
            if (deformer != null)
                for (int i = 0; i < deformer.RenderDeformerCount; i++)
                {
                    var target = deformer.GetRenderDeformer(i);
                    var r = target != null ? target.GetComponent<Renderer>() : null;
                    if (r != null) found.Add(r);
                }
            if (found.Count > 0) return found;
            var owner = cloth.GetComponentInParent<Character>();
            for (var t = owner != null ? owner.transform : cloth.transform; t != null; t = t.parent)
            {
                found.AddRange(t.GetComponentsInChildren<Renderer>(true));
                if (found.Count > 0) break;
            }
            return found;
        }
    }
}
