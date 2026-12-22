using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Playables;

namespace Glider.Fixes
{
    // The open world keeps ~1000 Animators enabled (birds, plants, props, machines...), of which only a few dozen
    // are on screen. Unity still builds and walks every Animator's playable graph each frame on the job workers
    // (PreOrderPlayableTraverser::Traverse was the hottest function in the whole process), and the main thread
    // waits for those jobs. Disabling the invisible ones in a test cut ~0.9 ms per frame (117 -> 131 fps).
    //
    // Fix: Animators of objects that are neither visible nor near the camera are put to sleep (disabled, keeping
    // their state) and woken the moment they become visible or the camera comes close. Sable, her bike and every
    // Animator wake up while a cutscene (PlayableDirector) plays.
    public sealed class AnimatorSleep : Optimization
    {
        public override string Category => "Animation";
        public override string Name => "SleepInvisibleAnimators";
        public override string Description =>
            "Pause Animators of objects that are off screen and far from the camera (the game runs ~1000 of them every frame).";

        private ConfigEntry<float> wakeDistance;

        public static bool Active = true;
        // Test switch: keep the Animator's state (and playable graph) alive while asleep.
        public static bool KeepState = true;
        public static int Sleeping, Tracked;

        private sealed class Entry
        {
            public Animator Animator;
            public int Id;
            public Renderer[] Renderers;
            public bool SleptByUs;
        }

        private readonly List<Entry> entries = new List<Entry>();
        private readonly HashSet<int> known = new HashSet<int>();
        private readonly List<PlayableDirector> directors = new List<PlayableDirector>();
        private float nextDiscover, nextDirectorCheck;
        private int lastSceneCount = -1;
        private int cursor, skipped, lastSkipped = -1;
        private bool cutscene;
        private GliderPlugin plugin;

        protected override void BindSettings(ConfigFile config)
        {
            wakeDistance = config.Bind(Category, "AnimatorWakeDistance", 40f,
                "Animators within this distance (m) of the camera always run, visible or not.");
        }

        protected internal override void Apply(GliderPlugin plugin)
        {
            this.plugin = plugin;
            GliderDriver.OnUpdate(Tick);
        }

        private void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (now >= nextDirectorCheck) { nextDirectorCheck = now + 0.25f; cutscene = AnyDirectorPlaying(); }
            if (!Active || cutscene) { WakeAll(); if (!Active) return; }
            int scenes = UnityEngine.SceneManagement.SceneManager.sceneCount;
            if (now >= nextDiscover || scenes != lastSceneCount) { nextDiscover = now + 20f; lastSceneCount = scenes; Discover(); }
            if (cutscene) return;
            var cam = Camera.main;
            if (cam == null || entries.Count == 0) return;
            Vector3 camPos = cam.transform.position;
            float wake2 = wakeDistance.Value * wakeDistance.Value;
            // A slice per frame: every Animator is looked at about every 60 frames (~0.5 s).
            int n = Mathf.Max(16, entries.Count / 60);
            for (int k = 0; k < n && entries.Count > 0; k++)
            {
                if (cursor >= entries.Count) cursor = 0;
                var e = entries[cursor];
                if (e.Animator == null) { known.Remove(e.Id); if (e.SleptByUs) Sleeping--; entries.RemoveAt(cursor); continue; }
                bool wanted = Visible(e) || (e.Animator.transform.position - camPos).sqrMagnitude < wake2;
                if (e.SleptByUs)
                {
                    if (e.Animator.enabled) e.SleptByUs = false; // the game switched it on itself
                    else if (wanted || !e.Animator.gameObject.activeInHierarchy) Wake(e);
                }
                else if (!wanted && e.Animator.enabled && e.Animator.gameObject.activeInHierarchy)
                {
                    e.Animator.keepAnimatorControllerStateOnDisable = KeepState;
                    e.Animator.enabled = false;
                    e.SleptByUs = true;
                    Sleeping++;
                }
                cursor++;
            }
        }

        private static bool Visible(Entry e)
        {
            foreach (var r in e.Renderers) if (r != null && r.isVisible) return true;
            return false;
        }

        private void Wake(Entry e)
        {
            if (e.Animator != null) e.Animator.enabled = true;
            e.SleptByUs = false;
            Sleeping--;
        }

        private void WakeAll()
        {
            foreach (var e in entries) if (e.SleptByUs) Wake(e);
        }

        private bool AnyDirectorPlaying()
        {
            foreach (var d in directors)
                if (d != null && d.state == PlayState.Playing) return true;
            return false;
        }

        private void Discover()
        {
            entries.RemoveAll(e => e.Animator == null);
            directors.Clear();
            directors.AddRange(Object.FindObjectsOfType<PlayableDirector>());
            foreach (var a in Object.FindObjectsOfType<Animator>())
            {
                if (!known.Add(a.GetInstanceID())) continue;
                // Never touch the player character or the bike.
                if (a.GetComponentInParent<SableCharacterController>() != null || a.GetComponentInParent<Vehicle>() != null) continue;
                var renderers = a.GetComponentsInChildren<Renderer>(true);
                // Animators without renderers drive lighting, sky colours, cameras or scripts, not something on
                // screen we could test for visibility: putting the day/night one to sleep left the sky white all
                // night. Leave them alone.
                if (renderers == null || renderers.Length == 0) { skipped++; continue; }
                entries.Add(new Entry { Animator = a, Id = a.GetInstanceID(), Renderers = renderers });
            }
            Tracked = entries.Count;
            if (skipped != lastSkipped) { lastSkipped = skipped; plugin.Log.LogInfo($"AnimatorSleep: tracking {entries.Count} animators, {skipped} without renderers left awake"); }
        }
    }
}
