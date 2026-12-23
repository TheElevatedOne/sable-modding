using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace GliderProbe
{
    // Does motion stay smooth (GLIDER_PROBE_SMOOTH=1)? Writes where the camera and the bike were in every frame, as they
    // were drawn, to smooth.csv; tools/smooth.py tells how much the speed on screen jumps from frame to frame.
    internal sealed unsafe partial class Probe
    {
        private static readonly bool WantSmooth = Environment.GetEnvironmentVariable("GLIDER_PROBE_SMOOTH") == "1";
        private struct SmoothRow { public long Stamp; public Vector3 Camera, Bike; public Quaternion Look; public float Step; }
        private static SmoothRow[] smoothRows;
        private static int smoothCount;

        private void SmoothStart()
        {
            if (!WantSmooth || smoothRows != null) return;
            smoothRows = new SmoothRow[200_000];
            // The last thing in a frame, after it was drawn.
            new Harmony("gliderprobe.smooth").Patch(AccessTools.Method(typeof(PhysicsTimeStep._UpdateEndOfFrame_d__8), "MoveNext"),
                prefix: new HarmonyMethod(typeof(Probe), nameof(SmoothFrame)));
        }

        private static void SmoothFrame()
        {
            var cam = Camera.main; var bike = SableGameManager.MainVehicle;
            if (cam == null || bike == null || smoothCount >= smoothRows.Length) return;
            ref var r = ref smoothRows[smoothCount++];
            var t = cam.transform;
            r.Stamp = Stopwatch.GetTimestamp(); r.Camera = t.position; r.Look = t.rotation; r.Bike = bike.transform.position; r.Step = Time.deltaTime;
        }

        private static void SmoothWrite()
        {
            if (smoothCount == 0) return;
            var c = CultureInfo.InvariantCulture;
            var s = new StringBuilder("ms,dt,cx,cy,cz,bx,by,bz,qx,qy,qz,qw\n", smoothCount * 110);
            double f = 1000.0 / Stopwatch.Frequency;
            for (int i = 0; i < smoothCount; i++)
            {
                ref var r = ref smoothRows[i];
                s.Append((r.Stamp * f).ToString("0.000", c));
                foreach (float v in new[] { r.Step * 1000f, r.Camera.x, r.Camera.y, r.Camera.z, r.Bike.x, r.Bike.y, r.Bike.z, r.Look.x, r.Look.y, r.Look.z, r.Look.w })
                    s.Append(',').Append(v.ToString("0.00000", c));
                s.Append('\n');
            }
            File.WriteAllText(Path.Combine(OutDir, "smooth.csv"), s.ToString());
            smoothCount = 0;
        }
    }
}
