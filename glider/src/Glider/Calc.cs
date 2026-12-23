using System;
using UnityEngine;

namespace Glider
{
    // Arithmetic that stays in .NET. Il2CppInterop runs even the operators of Vector3, Mathf and the parts of Bounds through
    // the game's runtime, which boxes every result: 0.2 µs and 32 bytes of garbage each. A few hundred of them per frame
    // made the game collect its garbage twice as often, and every collection is a frame that takes 8 ms longer. (Fields
    // are read directly; constructors with arguments are calls, too.)
    internal static class Calc
    {
        internal static float Distance2(in Vector3 a, in Vector3 b)
        {
            float x = a.x - b.x, y = a.y - b.y, z = a.z - b.z;
            return x * x + y * y + z * z;
        }

        internal static float Distance(in Vector3 a, in Vector3 b) => MathF.Sqrt(Distance2(a, b));

        internal static float Length(in Vector3 v) => MathF.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);

        internal static bool Zero(in Vector3 v) => v.x == 0f && v.y == 0f && v.z == 0f;

        internal static Vector3 Cube(float size) => new Vector3 { x = size, y = size, z = size };

        internal static Vector4 Row(in Matrix4x4 m, int row) => row switch
        {
            0 => new Vector4 { x = m.m00, y = m.m01, z = m.m02, w = m.m03 },
            1 => new Vector4 { x = m.m10, y = m.m11, z = m.m12, w = m.m13 },
            2 => new Vector4 { x = m.m20, y = m.m21, z = m.m22, w = m.m23 },
            _ => new Vector4 { x = m.m30, y = m.m31, z = m.m32, w = m.m33 },
        };

        // The sides of a view, pointing inwards, from the matrix that takes the world to the screen: left, right, bottom,
        // top, and with six of them near and far. `wide`: 1 is the picture itself, 1.1 has a tenth more on every side.
        internal static void Planes(in Matrix4x4 m, float wide, Vector4[] planes)
        {
            var w = Row(m, 3);
            for (int i = 0; i < planes.Length; i++)
            {
                float sign = (i & 1) == 0 ? 1f : -1f;
                var r = Row(m, i / 2);
                float x = w.x * wide + sign * r.x, y = w.y * wide + sign * r.y, z = w.z * wide + sign * r.z, d = w.w * wide + sign * r.w;
                float length = 1f / MathF.Sqrt(x * x + y * y + z * z);
                planes[i] = new Vector4 { x = x * length, y = y * length, z = z * length, w = d * length };
            }
        }

        internal static unsafe void Multiply(in Matrix4x4 a, in Matrix4x4 b, out Matrix4x4 product)
        {
            fixed (Matrix4x4* pa = &a, pb = &b, pp = &product)
            {
                float* x = (float*)pa, y = (float*)pb, z = (float*)pp;      // column by column
                for (int c = 0; c < 4; c++)
                    for (int r = 0; r < 4; r++)
                        z[4 * c + r] = x[r] * y[4 * c] + x[4 + r] * y[4 * c + 1] + x[8 + r] * y[4 * c + 2] + x[12 + r] * y[4 * c + 3];
            }
        }
    }
}
