using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Picnic;
using UnityEngine;

namespace GliderProbe
{
    // Lean measuring (GLIDER_PROBE_LEAN=1): no timing hooks, no loop markers, nothing written while it runs. One row per
    // frame goes into arrays that exist from the start; frames.csv is written at the end. For comparing whole drives
    // (tools/frames.py), where the probe's own cost must not count.
    internal sealed partial class Probe
    {
        internal static readonly bool Lean = Environment.GetEnvironmentVariable("GLIDER_PROBE_LEAN") == "1";
        private const int LeanMax = 400_000;
        private struct LeanRow { public long Stamp, Allocated; public float X, Y, Z; public byte Gc, Driving; }
        private LeanRow[] leanRows;
        private int leanCount, leanGc;
        private bool leanWritten;

        // True once recording runs (the game is in the world).
        private bool LeanUpdate()
        {
            if (leanRows == null)
            {
                if (!Game.InGameplay || !Player.Exists) return false;
                leanRows = new LeanRow[LeanMax];
                recording = true;
                Application.runInBackground = true;
                LogSettings();
                DumpSymbols();
                leanGc = GcCount();
                SmoothStart();
                StallsStart();
                LocksStart();
                Log("lean recording");
                return true;
            }
            if (leanCount >= LeanMax) return true;
            if (locksOn) locksFrames++;
            ref var r = ref leanRows[leanCount++];
            r.Stamp = Stopwatch.GetTimestamp();
            r.Allocated = Garbage.Total;
            int gc = GcCount(); r.Gc = (byte)Math.Min(255, gc - leanGc); leanGc = gc;
            if (Player.Exists)
            {
                var p = Player.Position; r.X = p.x; r.Y = p.y; r.Z = p.z;
                r.Driving = (byte)(Player.MovementState == "DrivingState" ? 1 : 0);
            }
            return true;
        }

        private void WriteLean()
        {
            if (leanWritten || leanRows == null || leanCount < 2) return;
            leanWritten = true;
            var ci = CultureInfo.InvariantCulture;
            var s = new StringBuilder("t,ms,gc,x,y,z,driving,clock,garbage\n", leanCount * 60);
            double f = 1000.0 / Stopwatch.Frequency;
            float start = inputStart > 0f ? inputStart : 0f;
            for (int i = 1; i < leanCount; i++)
            {
                ref var r = ref leanRows[i];
                s.Append(((r.Stamp - leanRows[0].Stamp) * f / 1000).ToString("0.0000", ci)).Append(',').Append(((r.Stamp - leanRows[i - 1].Stamp) * f).ToString("0.000", ci)).Append(',')
                 .Append(r.Gc).Append(',').Append(r.X.ToString("0.0", ci)).Append(',').Append(r.Y.ToString("0.0", ci)).Append(',').Append(r.Z.ToString("0.0", ci)).Append(',').Append(r.Driving)
                 .Append(',').Append((r.Stamp * f).ToString("0.000", ci)).Append(',').Append(r.Allocated - leanRows[i - 1].Allocated).Append('\n');
            }
            File.WriteAllText(Path.Combine(OutDir, "frames.csv"), s.ToString());
            StallsWrite();
            LocksWrite();
            Log($"frames.csv: {leanCount} frames, {(leanRows[leanCount - 1].Allocated - leanRows[0].Allocated) / 1024.0 / leanCount:0.0} KB of garbage per frame, heap {Garbage.Heap >> 20} MB");
            SmoothWrite();
        }
    }
}
