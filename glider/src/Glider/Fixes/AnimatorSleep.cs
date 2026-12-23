using System;
using System.Collections.Generic;
using System.Diagnostics;
using BepInEx.Configuration;
using Glider.Native;
using UnityEngine;

namespace Glider.Fixes
{
    // The world has ~1000 active Animators, nearly all set to AlwaysAnimate, so Unity evaluates every one of them
    // every frame even when nothing they move is on screen (~1 ms per frame).
    //
    // Fix: Animators whose renderers are all off screen and far from the camera are switched off; they are switched
    // back on when they come close or into view. The state they were in is kept. In view but no more than a dot counts
    // as off screen: a bird a kilometre away flies on, only its wings don't flap.
    //
    // With the animation rest the scripts that work on its result: hair and straps (DynamicBone), inverse kinematics, and
    // the search for footsteps in it.
    public sealed class AnimatorSleep : Optimization
    {
        public override string Category => "Animation";
        public override string Name => "SleepInvisibleAnimators";
        public override string Description =>
            "Pause Animators of objects that are off screen and far from the camera (the game runs ~1000 of them every frame).";
        public override string Status => $"{sleeping} of {entries.Count} asleep";

        private ConfigEntry<float> wakeDistance, smallest;

        private sealed class Entry
        {
            public Animator Animator;
            public GameObject Object;
            public Transform Transform;
            public Renderer[] Renderers;
            public IntPtr[] RendererPtrs;       // the script objects of the renderers (see Engine)
            public IntPtr Ptr, ObjectPtr, TransformPtr;
            public int Id;
            public bool Asleep;                 // switched off by Glider
            public Behaviour[] Followers;       // scripts that work on the animated bones
            public bool[] Resting;              // which of them Glider switched off
            public Character Walker;            // whose steps are looked for in the animation, or null
            public bool Silenced;
        }

        // Longest time per frame for waking, resting and looking at new ones: a crowd that comes into view at once takes
        // a few frames to wake instead of stopping one.
        private static readonly long Budget = Stopwatch.Frequency / 1500;

        private readonly List<Entry> entries = new List<Entry>();
        private readonly HashSet<int> known = new HashSet<int>();
        private readonly Queue<Animator> found = new Queue<Animator>();
        private float nextDiscover;
        private bool searched;
        private int cursor, glance, sleeping;

        protected override void BindSettings(ConfigFile config)
        {
            wakeDistance = config.Bind(Category, "AnimatorWakeDistance", 40f,
                "Animators within this distance (m) of the camera always run, visible or not.");
            smallest = config.Bind(Category, "AnimatorSmallestSize", 3f,
                "Animators of things smaller than this many pixels on the screen rest too.");
        }

        protected internal override void Apply(GliderPlugin plugin)
        {
            Arrivals.Install();
            Cutscene.Watch();
            Cutscene.Started += WakeAll;
            GliderDriver.OnUpdate(this, Tick);
        }

        protected override void Switched(bool on) { if (!on) WakeAll(); }

        private void Tick()
        {
            long end = Stopwatch.GetTimestamp() + Budget;
            Discover();
            Track(end);
            if (Cutscene.Playing || entries.Count == 0) return;     // cutscenes drive animators anywhere: all run
            if (!View.Exists) return;
            Vector3 camPos = View.Eye;
            float wake2 = wakeDistance.Value * wakeDistance.Value, dot = smallest.Value;

            // Those that rest are glanced at 20 times a second, so that nobody comes into view standing still.
            for (int k = (int)(entries.Count * Math.Min(Engine.Delta, 0.05f) * 20f); k >= 0; k--)
            {
                if (++glance >= entries.Count) glance = 0;
                var e = entries[glance];
                if (!e.Asleep || !Engine.Alive(e.Ptr) || !Engine.Alive(e.ObjectPtr) || !Visible(e, camPos, dot)) continue;
                Wake(e);
                if (Stopwatch.GetTimestamp() > end) return;
            }

            // Each animator is looked at about once a second at 60 fps, twice at 120.
            int n = Math.Min(entries.Count, Math.Max(16, entries.Count / 60));
            for (int k = 0; k < n && entries.Count > 0; k++)
            {
                if (cursor >= entries.Count) cursor = 0;
                var e = entries[cursor];
                if (!Engine.Alive(e.Ptr) || !Engine.Alive(e.ObjectPtr)) { Forget(cursor); continue; }
                cursor++;
                bool on = Engine.BehaviourEnabled(e.Ptr);
                if (e.Asleep && on) { e.Asleep = false; sleeping--; Follow(e, true); }      // the game switched it on itself
                if (!e.Asleep && !on) continue;                             // the game switched it off
                bool wanted = !Engine.Active(e.ObjectPtr) || Calc.Distance2(Engine.Position(e.TransformPtr), camPos) < wake2 || Visible(e, camPos, dot);
                if (e.Asleep == !wanted) continue;
                if (wanted) Wake(e);
                else
                {
                    e.Animator.keepAnimatorControllerStateOnDisable = true;
                    e.Animator.enabled = false;
                    e.Asleep = true;
                    sleeping++;
                    Follow(e, false);
                }
                if (Stopwatch.GetTimestamp() > end) return;
            }
        }

        private static bool Visible(Entry e, Vector3 eye, float dot)
        {
            foreach (var r in e.RendererPtrs)
            {
                if (!Engine.Alive(r) || !Engine.Visible(r)) continue;
                Engine.Bounds(r, out var box);
                if (View.Pixels(Calc.Length(box.m_Extents) * 2f, Calc.Distance2(box.m_Center, eye)) >= dot) return true;
            }
            return false;
        }

        private void Wake(Entry e)
        {
            if (e.Animator != null) e.Animator.enabled = true;
            e.Asleep = false;
            sleeping--;
            Follow(e, true);
        }

        private static void Follow(Entry e, bool on)
        {
            for (int i = 0; i < e.Followers.Length; i++)
            {
                var f = e.Followers[i].Pointer;
                if (!Engine.Alive(f) || (on ? !e.Resting[i] : !Engine.BehaviourEnabled(f))) continue;
                Engine.SetBehaviourEnabled(f, on);
                e.Resting[i] = !on;
            }
            if (e.Walker == null || (on ? !e.Silenced : !e.Walker.ShouldCheckForFootsteps)) return;
            e.Walker.ShouldCheckForFootsteps = on;
            e.Silenced = !on;
        }

        private void WakeAll()
        {
            foreach (var e in entries) if (e.Asleep) Wake(e);
        }

        private void Forget(int index)
        {
            var e = entries[index];
            known.Remove(e.Id);
            if (e.Asleep) sleeping--;
            entries.RemoveAt(index);
        }

        private void Discover()
        {
            bool lost = false;
            if (Arrivals.Animators.Available && searched)
                while (Arrivals.Animators.Next(out var ptr, out lost))
                {
                    if (!Engine.Alive(ptr)) continue;
                    var a = new Animator(ptr);
                    if (known.Add(a.GetInstanceID())) found.Enqueue(a);
                }
            float now = Engine.Now;
            if (searched && !lost && (Arrivals.Animators.Available || now < nextDiscover)) return;
            searched = true;
            nextDiscover = now + 20f;
            foreach (var a in UnityEngine.Object.FindObjectsOfType<Animator>())
                if (known.Add(a.GetInstanceID())) found.Enqueue(a);
        }

        // New animators, a few per frame: looking through their children takes a while.
        private void Track(long end)
        {
            for (int i = 0; i < 8 && found.Count > 0 && Stopwatch.GetTimestamp() < end; i++)
            {
                var a = found.Dequeue();
                if (a == null) continue;
                if (a.GetComponentInParent<SableCharacterController>() != null || a.GetComponentInParent<Vehicle>() != null) continue;
                // Animators without renderers of their own drive light, sky or cameras: they must run (the night
                // sky stayed pale with them asleep).
                var renderers = a.GetComponentsInChildren<Renderer>(true);
                if (renderers == null || renderers.Length == 0) continue;
                var e = new Entry { Animator = a, Object = a.gameObject, Transform = a.transform, Id = a.GetInstanceID(), Renderers = renderers };
                e.Ptr = a.Pointer; e.ObjectPtr = e.Object.Pointer; e.TransformPtr = e.Transform.Pointer;
                e.RendererPtrs = Array.ConvertAll(e.Renderers, r => r.Pointer);
                var followers = new List<Behaviour>();
                foreach (var b in a.GetComponentsInChildren<DynamicBone>(true)) followers.Add(b);
                foreach (var k in a.GetComponentsInChildren<RootMotion.SolverManager>(true)) followers.Add(k);
                e.Followers = followers.ToArray();
                e.Resting = new bool[e.Followers.Length];
                e.Walker = a.GetComponentInParent<Character>();
                if (e.Walker != null && e.Walker._animator != a) e.Walker = null;
                entries.Add(e);
            }
        }
    }
}
