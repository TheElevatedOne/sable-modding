using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Glider.Fixes
{
    // Some rocks and machines turn slowly all the time (AutoMoveAndRotate), a few degrees per second. The largest carry
    // hundreds of renderers and colliders, and all of them are moved in every physics step, two kilometres away and behind
    // the player as well.
    //
    // Fix: far from the player Glider turns them. Out of sight they stand still, and turn by what they have missed before
    // they come into view. In view they turn whenever that makes a difference on the screen.
    public sealed class FarTurning : Optimization
    {
        public override string Category => "Scripts";
        public override string Name => "RestFarTurningRocks";
        public override string Description => "Large rocks and machines that turn slowly stand still while they are far away and out of sight, and catch up before they are seen.";
        public override string Status => $"{far} of {turners.Count} far away";

        private const float Near = 250f;        // m from its outermost part: nothing can touch it from there
        private const float Step = 0.2f;        // pixels: less movement than this can't be seen

        private sealed class Turner
        {
            public AutoMoveAndRotate Script;
            public Transform Place;
            public IntPtr Ptr, Object, Transform;
            public Vector3 Speed;               // degrees per second, around one axis
            public float Radians;               // the same
            public Space Space;
            public float Reach = -1f;           // m from its axis to the outermost part, -1 until it was looked at
            public bool Taken;                  // switched off by Glider, which turns it
            public float Turned;                // Time.time up to which it has turned
        }

        private static readonly List<Turner> turners = new List<Turner>();
        private int far;

        protected internal override void Apply(GliderPlugin plugin)
        {
            Cutscene.Watch();
            plugin.Harmony.Patch(AccessTools.Method(typeof(AutoMoveAndRotate), "Start"), postfix: new HarmonyMethod(typeof(FarTurning), nameof(Appeared)));
            GliderDriver.OnUpdate(this, Tick);
        }

        protected override void Switched(bool on)
        {
            if (on) return;
            foreach (var t in turners) if (t.Taken && Engine.Alive(t.Ptr)) GiveBack(t);
            far = 0;
        }

        // Only those that turn around one axis and don't move: for them one large turn is the same as many small ones.
        private static void Appeared(AutoMoveAndRotate __instance)
        {
            var speed = __instance.rotateDegreesPerSecond.value;
            int axes = (speed.x != 0f ? 1 : 0) + (speed.y != 0f ? 1 : 0) + (speed.z != 0f ? 1 : 0);
            if (axes != 1 || !Calc.Zero(__instance.moveUnitsPerSecond.value) || __instance.ignoreTimescale) return;
            var t = new Turner
            {
                Script = __instance, Ptr = __instance.Pointer, Place = __instance.transform, Object = __instance.gameObject.Pointer,
                Speed = speed, Radians = Calc.Length(speed) * (MathF.PI / 180f), Space = __instance.moveUnitsPerSecond.space,     // (the script uses this one for both)
            };
            t.Transform = t.Place.Pointer;
            turners.Add(t);
        }

        private void Tick()
        {
            if (Engine.TimeScale == 0f || turners.Count == 0 || !View.Exists) return;
            var eye = View.Eye;
            bool all = Cutscene.Playing;        // cutscenes have cameras anywhere
            far = 0;
            for (int i = turners.Count - 1; i >= 0; i--)
            {
                var t = turners[i];
                if (!Engine.Alive(t.Ptr)) { turners.RemoveAt(i); continue; }
                bool on = Engine.BehaviourEnabled(t.Ptr);
                if (t.Taken && on) t.Taken = false;             // the game switched it on itself
                if (!t.Taken && !on) continue;                  // the game switched it off
                if (!Engine.Active(t.Object)) { if (t.Taken) t.Turned = Engine.GameTime; continue; }      // (doesn't turn then either)
                if (t.Reach < 0f) t.Reach = Reach(t);

                var place = Engine.Position(t.Transform);
                float away = Calc.Distance2(place, eye), near = Near + t.Reach;
                if (all || away < near * near) { if (t.Taken) GiveBack(t); continue; }
                far++;
                if (!t.Taken)
                {
                    Engine.SetBehaviourEnabled(t.Ptr, false);
                    t.Taken = true;
                    t.Turned = Engine.GameTime;
                }
                // Looked at a bit wider than the picture, so that it has turned before the camera gets there.
                float wide = t.Reach + 0.35f * MathF.Sqrt(away);
                if (!View.Sees(place, Calc.Cube(wide))) continue;
                float angle = (Engine.GameTime - t.Turned) * t.Radians;
                if (View.Pixels(angle * t.Reach, away) >= Step) Turn(t);
            }
        }

        private static void Turn(Turner t)
        {
            float now = Engine.GameTime;
            t.Place.Rotate(t.Speed * (now - t.Turned), t.Space);
            t.Turned = now;
        }

        private static void GiveBack(Turner t)
        {
            Turn(t);
            t.Taken = false;
            Engine.SetBehaviourEnabled(t.Ptr, true);
        }

        private static float Reach(Turner t)
        {
            var place = t.Place.position;
            float reach = 5f;
            foreach (var r in t.Script.GetComponentsInChildren<Renderer>(true))
            {
                var box = r.bounds;
                if (!Calc.Zero(box.m_Extents)) reach = Math.Max(reach, Calc.Distance(box.m_Center, place) + Calc.Length(box.m_Extents));
            }
            return reach;
        }
    }
}
