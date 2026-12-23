using System;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx;
using InControl;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Picnic
{
    // Passive diagnostics: one CSV line per frame (time, frame ms, player position, movement state, controller input,
    // loaded scenes), hitches over 25 ms marked. Reads only; nothing in the game is changed. With the input columns
    // a session can be played back by a test tool.
    public static class FrameLog
    {
        private static readonly (string name, InputControlType type)[] buttons =
        {
            ("A", InputControlType.Action1), ("B", InputControlType.Action2), ("X", InputControlType.Action3), ("Y", InputControlType.Action4),
            ("LB", InputControlType.LeftBumper), ("RB", InputControlType.RightBumper), ("LS", InputControlType.LeftStickButton), ("RS", InputControlType.RightStickButton),
            ("Up", InputControlType.DPadUp), ("Down", InputControlType.DPadDown), ("Left", InputControlType.DPadLeft), ("Right", InputControlType.DPadRight),
        };

        private static readonly StringBuilder line = new StringBuilder(256);
        private static StreamWriter writer;
        private static float start, lastSceneCheck;
        private static string scenes = "";

        internal static void Start()
        {
            var dir = Path.Combine(Paths.BepInExRootPath, "picnicframelog");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "frames-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".csv");
            writer = new StreamWriter(file);
            writer.WriteLine("t,frameMs,hitch,x,y,z,movement,lsx,lsy,rsx,rsy,lt,rt,buttons,scenes");
            start = Time.realtimeSinceStartup;
            PicnicLog.Info("FrameLog: " + file);
        }

        internal static void Tick()
        {
            if (writer == null) return;
            float now = Time.realtimeSinceStartup;
            float ms = Time.unscaledDeltaTime * 1000f;
            // Written out every two seconds, so a crash loses little and the disk isn't touched every frame.
            if (now - lastSceneCheck > 2f) { lastSceneCheck = now; scenes = SceneNames(); writer.Flush(); }
            var p = Player.Position;
            line.Clear();
            Add(now - start, "0.0000"); Add(ms, "0.00");
            line.Append(ms > 25f ? "1," : "0,");
            Add(p.x, "0.00"); Add(p.y, "0.00"); Add(p.z, "0.00");
            line.Append(Player.MovementState).Append(',');
            AddInput();
            line.Append('"').Append(scenes).Append('"');
            writer.WriteLine(line);
        }

        private static void Add(float value, string format) => line.Append(value.ToString(format, CultureInfo.InvariantCulture)).Append(',');

        private static void AddInput()
        {
            var device = InputManager.ActiveDevice;
            if (device == null) { line.Append(",,,,,,,"); return; }
            Add(device.GetControl(InputControlType.LeftStickX).Value, "0.00"); Add(device.GetControl(InputControlType.LeftStickY).Value, "0.00");
            Add(device.GetControl(InputControlType.RightStickX).Value, "0.00"); Add(device.GetControl(InputControlType.RightStickY).Value, "0.00");
            Add(device.GetControl(InputControlType.LeftTrigger).Value, "0.00"); Add(device.GetControl(InputControlType.RightTrigger).Value, "0.00");
            foreach (var (name, type) in buttons)
                if (device.GetControl(type).IsPressed) line.Append(name).Append(' ');
            line.Append(',');
        }

        private static string SceneNames()
        {
            var names = new StringBuilder();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (s.isLoaded) names.Append(s.name).Append(';');
            }
            return names.ToString();
        }
    }
}
