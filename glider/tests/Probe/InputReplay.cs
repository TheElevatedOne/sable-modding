using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using BepInEx;
using Picnic;
using UnityEngine;

namespace GliderProbe
{
    // Input replay (BepInEx/config/gliderprobe.inputreplay + gliderprobe.inputs.csv from a record-mode CSV):
    // plays the user's recorded controller input back through the virtual pad (tools/vpad.py) while recording
    // like record mode. On foot the input is played by time; on the bike it is played by position along the
    // recorded path (nearest recorded point ahead), with a small steering correction towards the path.
    internal sealed partial class Probe
    {
        private bool inputMode;
        private sealed class InRow { public float T; public Vector3 P; public bool Driving; public float Lx, Ly, Rx, Ry, Lt, Rt; public int Buttons; }
        private readonly List<InRow> inputs = new List<InRow>();
        private float inputStart = -1f, inputNextLog;
        private int inputIdx;
        private bool inputDone;

        private bool LoadInputs()
        {
            var file = Path.Combine(Paths.ConfigPath, "gliderprobe.inputs.csv");
            if (!File.Exists(file)) { Log("input replay: no " + file); return false; }
            foreach (var line in File.ReadLines(file).Skip(1))
            {
                var c = line.Split(',');
                float f(int i) => float.Parse(c[i], CultureInfo.InvariantCulture);
                inputs.Add(new InRow { T = f(0), P = new Vector3(f(1), f(2), f(3)), Driving = c[4] == "DrivingState", Lx = f(5), Ly = f(6), Rx = f(7), Ry = f(8), Lt = f(9), Rt = f(10), Buttons = int.Parse(c[11]) });
            }
            Log($"input replay: {inputs.Count} frames, {inputs[inputs.Count - 1].T:0} s");
            return inputs.Count > 100;
        }

        private void SendPadFull(InRow r, float lx)
        {
            try
            {
                pad ??= new System.Net.Sockets.UdpClient();
                var msg = System.Text.Encoding.ASCII.GetBytes(string.Format(CultureInfo.InvariantCulture, "{0:0.000} {1:0.000} {2:0.000} {3:0.000} {4:0.000} {5:0.000} {6}", lx, r.Ly, r.Rx, r.Ry, r.Lt, r.Rt, r.Buttons));
                pad.Send(msg, msg.Length, "127.0.0.1", 47777);
            }
            catch { pad = null; }
        }

        private void InputReplayUpdate()
        {
            if (inputDone || !recording || !Player.Exists) return;
            float now = Time.realtimeSinceStartup;
            if (inputStart < 0f)
            {
                if (inputs.Count == 0 && !LoadInputs()) { inputDone = true; return; }
                inputStart = now + 5f; // settle
                Cheats.UnlockExploration(); // as in the recorded session
                Control.KeepInputActiveInBackground();
                Log($"input replay starts in 5 s, player at {Player.Position}, recorded start {inputs[0].P}");
                return;
            }
            if (now < inputStart) return;
            QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
            float t = now - inputStart;
            if (replayFrame == 0) { replayFrame = Time.frameCount; FixCosts(1); }
            if (PicturesUpdate(t)) return;
            bool driving = Player.MovementState == "DrivingState";
            if (driving) drove = true;
            // The recording ends on foot, shortly after the ride: that part can't be repeated by time.
            else if (drove && !inputs[Math.Min(inputs.Count - 1, inputIdx + 120)].Driving) { FinishReplay(); return; }
            InRow row; float lx;
            if (driving)
            {
                var pos = Bike.Exists ? Bike.Position : Player.Position;
                int best = inputIdx; float bestD = float.MaxValue;
                for (int i = inputIdx; i < Math.Min(inputs.Count, inputIdx + 600); i++) { float d = Flat(inputs[i].P, pos); if (d < bestD) { bestD = d; best = i; } }
                if (bestD > 60f) for (int i = 0; i < inputs.Count; i += 4) { float d = Flat(inputs[i].P, pos); if (d < bestD) { bestD = d; best = i; } }
                inputIdx = best;
                row = inputs[inputIdx];
                int j = inputIdx; while (j < inputs.Count - 1 && Flat(inputs[j].P, pos) < 18f) j++;
                var to = inputs[j].P - pos; to.y = 0;
                var fwd = Bike.Exists ? Bike.Transform.forward : Player.Transform.forward; fwd.y = 0;
                float angle = Vector3.SignedAngle(fwd, to, Vector3.up);
                lx = Mathf.Clamp(0.5f * row.Lx + angle / 30f, -1f, 1f);
                if (now >= inputNextLog) { inputNextLog = now + 10f; Log($"  t={t:0} driving, recorded t={row.T:0}, off path {bestD:0} m, at {pos}"); }
            }
            else
            {
                int lo = 0, hi = inputs.Count - 1;
                while (hi - lo > 1) { int mid = (lo + hi) / 2; if (inputs[mid].T <= t) lo = mid; else hi = mid; }
                row = inputs[lo]; lx = row.Lx;
                if (lo > inputIdx) inputIdx = lo;
                if (now >= inputNextLog) { inputNextLog = now + 5f; Log($"  t={t:0} on foot ({Player.MovementState}), recorded t={row.T:0} {(row.Driving ? "driving" : "on foot")} at {row.P}, now at {Player.Position}, bike {(Bike.Exists ? Vector3.Distance(Bike.Position, Player.Position) : -1):0} m"); }
            }
            SendPadFull(row, lx);
            if (inputIdx >= inputs.Count - 2 || !row.Driving && drove && driving || t > 480f) FinishReplay();
        }

        private bool drove;
        private int replayFrame;

        private void FinishReplay()
        {
            inputDone = true;
            SendPadFull(new InRow(), 0f);
            Log("input replay done");
            Log("  " + FixStatus());
            Log("  cost of each fix, ms per frame: " + FixCosts(Time.frameCount - replayFrame));
            if (Lean) { WriteLean(); Log("DONE"); }
            quitting = true; quitStepAt = Time.realtimeSinceStartup + 1f;
        }
    }
}
