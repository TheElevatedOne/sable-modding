using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Glider.Fixes
{
    // Floating rocks, lamps and machines tremble (NoiseShake): up to 150 objects get a new position in every physics
    // step, wherever they are. Moving them is cheap, but the engine then updates their renderers, colliders and the
    // physics scene as well. The script rests for those that nobody can see trembling: out of sight, or so far away that
    // it is less than a pixel.
    public sealed class ShakeSkip : Optimization
    {
        public override string Category => "Scripts";
        public override string Name => "SkipUnseenShaking";
        public override string Description => "Trembling rocks and machines keep still while they are out of sight.";
        public override string Status => $"{shakers.Count - resting} of {shakers.Count} moving";

        private const float Near = 40f;         // m: the player may be standing on it
        private const float Smallest = 0.5f;    // pixels: less movement than this can't be seen

        private sealed class Shaker
        {
            public NoiseShake Script;
            public Transform Place;
            public IntPtr Ptr, Transform;
            public Renderer[] Renderers;        // null until it was looked at
            public float Reach;                 // m that it moves at most
            public bool Resting;                // switched off by Glider
        }

        private static readonly List<Shaker> shakers = new List<Shaker>();
        private int cursor, resting;

        protected internal override void Apply(GliderPlugin plugin)
        {
            plugin.Harmony.Patch(AccessTools.Method(typeof(NoiseShake), "Awake"), postfix: new HarmonyMethod(typeof(ShakeSkip), nameof(Appeared)));
            GliderDriver.OnUpdate(this, Look);
        }

        protected override void Switched(bool on)
        {
            if (on) return;
            foreach (var s in shakers) if (s.Resting && Engine.Alive(s.Ptr)) Rest(s, false);
        }

        private static void Appeared(NoiseShake __instance)
        {
            var s = new Shaker { Script = __instance, Ptr = __instance.Pointer, Place = __instance.transform };
            s.Transform = s.Place.Pointer;
            shakers.Add(s);
        }

        // Each of them about ten times a second.
        private void Look()
        {
            if (Engine.TimeScale == 0f || shakers.Count == 0 || !View.Exists) return;     // (no physics steps while paused either)
            var eye = View.Eye;
            int n = Math.Min(shakers.Count, Math.Max(2, (int)(shakers.Count * Engine.Delta * 10f) + 1));
            for (int k = 0; k < n && shakers.Count > 0; k++)
            {
                if (--cursor < 0 || cursor >= shakers.Count) cursor = shakers.Count - 1;
                var s = shakers[cursor];
                if (!Engine.Alive(s.Ptr))
                {
                    if (s.Resting) resting--;
                    shakers[cursor] = shakers[shakers.Count - 1];
                    shakers.RemoveAt(shakers.Count - 1);
                    continue;
                }
                bool on = Engine.BehaviourEnabled(s.Ptr);
                if (s.Resting && on) { s.Resting = false; resting--; }      // the game switched it on itself
                if (!s.Resting && !on) continue;                            // the game switched it off
                bool wanted = Wanted(s, eye);
                if (wanted == s.Resting) Rest(s, !wanted);
            }
        }

        private void Rest(Shaker s, bool rest)
        {
            Engine.SetBehaviourEnabled(s.Ptr, !rest);
            s.Resting = rest;
            resting += rest ? 1 : -1;
        }

        private static bool Wanted(Shaker s, Vector3 eye)
        {
            if (s.Renderers == null)
            {
                s.Renderers = s.Script.GetComponentsInChildren<Renderer>(true);
                var parent = s.Place.parent;
                var scale = parent != null ? parent.lossyScale : Vector3.one;
                s.Reach = 2f * Math.Abs(s.Script.Amplitude) * Math.Max(Math.Abs(scale.x), Math.Max(Math.Abs(scale.y), Math.Abs(scale.z)));
            }
            float away = Calc.Distance2(Engine.Position(s.Transform), eye);
            if (away < Near * Near) return true;
            if (View.Pixels(s.Reach, away) < Smallest) return false;
            foreach (var r in s.Renderers) if (r is not null && Engine.Alive(r.Pointer) && Engine.Visible(r.Pointer)) return true;
            return false;
        }
    }
}
