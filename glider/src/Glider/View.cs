using System;
using UnityEngine;

namespace Glider
{
    // Where the main camera is, looked up once per frame for all fixes: finding it takes longer than most of what they
    // do with it.
    internal static class View
    {
        internal static bool Exists { get; private set; }
        internal static Vector3 Eye { get; private set; }

        // The camera jumped this frame: a cut, a fast travel. What it sees is new.
        internal static bool Jumped { get; private set; }

        private static Camera camera;
        private static Transform place;
        private static float nextLook;

        internal static void Update()
        {
            float now = Engine.Now;
            if (now >= nextLook || !Usable()) { nextLook = now + 0.25f; camera = Camera.main; place = camera != null ? camera.transform : null; }
            Exists = place is not null && Engine.Alive(place.Pointer);
            if (!Exists) return;
            var eye = Engine.Position(place.Pointer);
            Jumped = Calc.Distance2(eye, Eye) > 20f * 20f;
            Eye = eye;
        }

        // Whether any part of a box can be in the picture (or is within a metre of it). Tells for certain what is not.
        internal static bool Sees(Vector3 center, Vector3 extents)
        {
            if (planesOf != Engine.Frame) Planes();
            for (int i = 0; i < planes.Length; i++)
            {
                ref var p = ref planes[i];
                if (p.x * center.x + p.y * center.y + p.z * center.z + p.w + Math.Abs(p.x) * extents.x + Math.Abs(p.y) * extents.y + Math.Abs(p.z) * extents.z < -1f) return false;
            }
            return true;
        }

        // How many pixels high something is on the screen that measures this much (m) and is this far away (squared).
        internal static float Pixels(float size, float distanceSquared)
        {
            if (planesOf != Engine.Frame) Planes();
            return distanceSquared < 1f ? float.MaxValue : size * pixels / (float)Math.Sqrt(distanceSquared);
        }

        private static readonly Vector4[] planes = new Vector4[6];
        private static int planesOf = -1;
        private static float pixels;        // of 1 m at 1 m

        private static void Planes()
        {
            planesOf = Engine.Frame;
            Engine.CullingMatrix(camera.Pointer, out var m);
            pixels = MathF.Sqrt(m.m10 * m.m10 + m.m11 * m.m11 + m.m12 * m.m12) * Engine.ScreenHeight * 0.5f;
            Calc.Planes(m, 1f, planes);
        }

        private static bool Usable() => camera is not null && Engine.Alive(camera.Pointer) && Engine.BehaviourEnabled(camera.Pointer);
    }
}
