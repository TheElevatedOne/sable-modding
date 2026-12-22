using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Picnic
{
    // Story events waiting for the world object that reacts to them.
    //
    // A conversation tells the world to do something with a tag (#chum_lair_first_door); the door, machine or
    // cutscene that listens registers a handler for it while it is loaded. A skipped scene's tags are kept here,
    // per save file, until their handler exists (which can be when the player gets near that place, in a later
    // session), then run once.
    public static class WorldEvents
    {
        private static readonly List<(string Save, string Tag)> waiting = new List<(string, string)>();
        private static bool loaded;
        private static float nextTry;

        private static string StorePath => Path.Combine(BepInEx.Paths.ConfigPath, "com.elevated.picnic.worldevents.txt");

        // Events of the current save that have not run yet.
        public static IEnumerable<string> Waiting
        {
            get
            {
                Load();
                string save = CurrentSave;
                foreach (var w in waiting) if (w.Save == save) yield return w.Tag;
            }
        }

        // Queues a story tag for the current save. It runs as soon as something listens for it.
        public static void Add(string tag)
        {
            Load();
            string save = CurrentSave;
            if (string.IsNullOrEmpty(tag) || waiting.Contains((save, tag))) return;
            waiting.Add((save, tag));
            Store();
        }

        private static string CurrentSave => Saves.Manager?.CurrentSaveFileID ?? "";

        internal static void Tick()
        {
            if (!loaded) Load();
            if (waiting.Count == 0 || !Game.InGameplay || Time.unscaledTime < nextTry) return;
            nextTry = Time.unscaledTime + 1f;
            string save = CurrentSave;
            for (int i = 0; i < waiting.Count; i++)
            {
                if (waiting[i].Save != save) continue;
                string tag = waiting[i].Tag;
                bool ran = false;
                try { ran = Fire(tag); }
                catch (Exception e) { PicnicLog.Warn("world event " + tag + ": " + e.Message); ran = true; }
                if (!ran) continue;
                PicnicLog.Info("World event " + tag + " ran");
                waiting.RemoveAt(i--);
                Store();
                return;     // one per try: they may start cutscenes
            }
        }

        // Runs the tag's handler the way the conversation would. False if nothing listens for it right now.
        private static bool Fire(string tag)
        {
            int colon = tag.IndexOf(':');
            if (colon >= 0)
            {
                var commands = InkContainer.CommandTagHandlers;
                string command = tag.Substring(0, colon).Trim();
                if (commands == null || !commands.TryGetValue(command, out var handler) || handler == null) return false;
                handler.Invoke(tag.Substring(colon + 1).Trim());
                return true;
            }
            var handlers = InkContainer.TagHandlers;
            if (handlers == null || !handlers.TryGetValue(tag, out var action) || action == null) return false;
            action.Invoke();
            return true;
        }

        private static void Load()
        {
            if (loaded) return;
            loaded = true;
            try
            {
                if (!File.Exists(StorePath)) return;
                foreach (var line in File.ReadAllLines(StorePath))
                {
                    int tab = line.IndexOf('\t');
                    if (tab > 0) waiting.Add((line.Substring(0, tab), line.Substring(tab + 1)));
                }
            }
            catch (Exception e) { PicnicLog.Warn("world events file: " + e.Message); }
        }

        private static void Store()
        {
            try
            {
                var lines = new List<string>();
                foreach (var w in waiting) lines.Add(w.Save + "\t" + w.Tag);
                File.WriteAllLines(StorePath, lines);
            }
            catch (Exception e) { PicnicLog.Warn("world events file: " + e.Message); }
        }
    }
}
