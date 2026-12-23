using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using Picnic;
using UnityEngine;

namespace ScarfProbe
{
    // Step queue shared by the probes of Scarf and Unmasked: runs steps one per frame once the game is in the
    // world, writes results.txt (ends with DONE), takes screenshots and quits the game through its own menus.
    internal abstract class Runner
    {
        protected abstract string Folder { get; }
        protected abstract void Plan(string mode);
        // Modes that run on the title screen instead of in the world (the launcher must not load a save then).
        protected virtual bool AtTitle(string mode) => false;

        protected string OutDir => Path.Combine(Paths.BepInExRootPath, Folder);
        private readonly Queue<(string name, float wait, Func<bool> step)> steps = new Queue<(string, float, Func<bool>)>();
        private StreamWriter log;
        private float nextStepAt, stepStarted = -1;
        private bool started, finished;
        private int quitStep, shots, passed, failed;
        private float quitAt;

        internal void Start()
        {
            Application.runInBackground = true;
            Directory.CreateDirectory(OutDir);
            foreach (var f in Directory.GetFiles(OutDir)) File.Delete(f);
            log = new StreamWriter(Path.Combine(OutDir, "results.txt")) { AutoFlush = true };
            Log(Folder + " started");
        }

        // Puts the steps that plan adds right after the current one.
        protected void Insert(Action plan)
        {
            var rest = steps.ToArray();
            steps.Clear();
            if (rest.Length > 0) steps.Enqueue(rest[0]);
            plan();
            for (int i = 1; i < rest.Length; i++) steps.Enqueue(rest[i]);
        }

        internal void Update()
        {
            if (finished) { Quit(); return; }
            if (!started)
            {
                string mode = "default";
                foreach (var f in Directory.GetFiles(Paths.ConfigPath, Folder + ".*")) mode = Path.GetExtension(f).TrimStart('.');
                if (AtTitle(mode)) { if (Game.CurrentStateName != "TitleScreenState") return; }
                else
                {
                    if (!Game.InGameplay || !Player.Exists) return;
                    Cheats.AutoSaveEnabled = false;
                }
                started = true;
                Log("mode " + mode);
                Plan(mode);
                Do("finish", 0, () => { Log($"{passed} passed, {failed} failed"); Log("DONE"); finished = true; return true; });
                nextStepAt = Time.realtimeSinceStartup + 8f;
            }
            if (steps.Count == 0 || Time.realtimeSinceStartup < nextStepAt) return;
            var (name, wait, step) = steps.Peek();
            if (stepStarted < 0) { stepStarted = Time.realtimeSinceStartup; Log("step: " + name); }
            bool done;
            try { done = step(); }
            catch (Exception e) { Check(name, false, e.ToString()); done = true; }
            if (!done)
            {
                if (Time.realtimeSinceStartup - stepStarted < 30f || name == "manual") return;
                Check(name, false, "timed out");
            }
            steps.Dequeue();
            stepStarted = -1;
            nextStepAt = Time.realtimeSinceStartup + wait;
        }

        // Leaves through the game's own menus (never killed mid-save): pause menu -> title -> quit.
        private void Quit()
        {
            if (Time.realtimeSinceStartup < quitAt) return;
            quitAt = Time.realtimeSinceStartup + 1.5f;
            switch (quitStep)
            {
                case 0:
                    if (Game.CurrentStateName == "TitleScreenState") quitStep = 2;
                    else if (Menus.PauseMenuOpen) quitStep++;
                    else if (Game.InGameplay) Menus.OpenPauseMenu();
                    break;
                case 1: if (Menus.PauseMenuOpen) { Menus.QuitToTitle(); quitStep++; } break;
                case 2: if (Game.CurrentStateName == "TitleScreenState") { quitAt += 3f; Menus.QuitGame(); quitStep++; } break;
            }
        }

        protected void Do(string name, float waitAfter, Func<bool> step) => steps.Enqueue((name, waitAfter, step));
        protected void Do(string name, float waitAfter, Action step) => steps.Enqueue((name, waitAfter, () => { step(); return true; }));
        protected void Log(string line) => log.WriteLine(line);

        protected void Check(string name, bool ok, string detail = "")
        {
            if (ok) passed++; else failed++;
            Log($"{(ok ? "PASS" : "FAIL")} {name}{(string.IsNullOrEmpty(detail) ? "" : ": " + detail)}");
        }

        protected void Shot(string name)
        {
            Do("screenshot " + name, 0.7f, () => ScreenCapture.CaptureScreenshot(Path.Combine(OutDir, $"{++shots:00}-{name}.png")));
        }
    }
}
