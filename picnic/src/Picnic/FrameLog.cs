using System;
using System.IO;
using BepInEx;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Picnic
{
    // Passive diagnostics: writes one CSV line per frame (time, frame ms, player position, movement state, loaded
    // scenes) and a marker line for every hitch over 25 ms. Reads only; nothing in the game is changed.
    public static class FrameLog
    {
        private static StreamWriter writer;
        private static float start;
        private static float lastSceneCheck;
        private static string scenes = "";

        internal static void Start()
        {
            var dir = Path.Combine(Paths.BepInExRootPath, "picnicframelog");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "frames-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".csv");
            writer = new StreamWriter(file) { AutoFlush = true };
            writer.WriteLine("t,frameMs,hitch,x,y,z,movement,scenes");
            start = Time.realtimeSinceStartup;
            PicnicLog.Info("FrameLog: " + file);
        }

        internal static void Tick()
        {
            if (writer == null) return;
            float now = Time.realtimeSinceStartup;
            float ms = Time.unscaledDeltaTime * 1000f;
            if (now - lastSceneCheck > 2f) { lastSceneCheck = now; scenes = SceneNames(); }
            var p = Player.Exists ? Player.Position : Vector3.zero;
            string move = Player.Exists ? Player.MovementState.ToString() : "";
            bool hitch = ms > 25f;
            writer.WriteLine($"{now - start:0.000},{ms:0.0},{(hitch ? 1 : 0)},{p.x:0.0},{p.y:0.0},{p.z:0.0},{move},\"{scenes}\"");
        }

        private static string SceneNames()
        {
            var names = new System.Text.StringBuilder();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (s.isLoaded) names.Append(s.name).Append(';');
            }
            return names.ToString();
        }
    }
}
