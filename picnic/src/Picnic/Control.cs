using System;
using System.Collections.Generic;
using HarmonyLib;
using InControl;
using UnityEngine;

namespace Picnic
{
    // Drives the game's own input actions from code, as if a controller were used: movement, camera, sprint,
    // jump, use, calling and riding the bike... Values are committed right after InControl has read the real
    // devices each tick, so the game can't tell them apart from a player (and real input still works for
    // everything not overridden).
    //
    // Action names are the game's: on foot (PlayerActions) e.g. Up, Down, Left, Right, Sprint, Walk, Jump, Use,
    // CallBike, Map, CameraLeft, CameraRight, CameraUp, CameraDown; on the bike (VehicleActions) e.g.
    // VehicleAccelerator, SteerLeft, SteerRight, PitchForwards, PitchBackwards, VehicleModeSwitch. Control.ActionNames
    // lists them all; a name the game doesn't have is reported in the log.
    public static class Control
    {
        private sealed class Hold { public float Value; public int FramesLeft; } // FramesLeft < 0: until released

        private static readonly Dictionary<string, Hold> holds = new Dictionary<string, Hold>(StringComparer.OrdinalIgnoreCase);

        public static bool Active => holds.Count > 0;

        // Keeps the game and its input system running without window focus (InControl normally stops updating
        // input in the background, so code-driven input would be ignored).
        public static void KeepInputActiveInBackground()
        {
            EnsureHooks();
            Application.runInBackground = true;
            InputManager.SuspendInBackground = false;
            InputManager.applicationIsFocused = true;
        }

        // Holds an action at a value (buttons: 1 = pressed; axes 0..1) until Release.
        public static void Press(string action, float value = 1f) { KeepInputActiveInBackground(); CheckName(action); holds[action] = new Hold { Value = value, FramesLeft = -1 }; }

        // Presses an action for a few input ticks, like a quick button tap.
        public static void Tap(string action, int ticks = 3) { KeepInputActiveInBackground(); CheckName(action); holds[action] = new Hold { Value = 1f, FramesLeft = ticks }; }

        public static void Release(string action) => holds.Remove(action);

        // Makes Unity's legacy Input.anyKeyDown / Input.anyKey report a key for a few frames (the game's
        // "Press any button" screen and other GameFlow AnyKey conditions read those, not InControl).
        public static void TapAnyKey(int frames = 3) { EnsureHooks(); anyKeyFrames = frames; anyKeyDownFrame = Time.frameCount; }
        private static int anyKeyFrames, anyKeyDownFrame = -1;
        public static void ReleaseAll() => holds.Clear();

        // Walking/running direction relative to the camera: x = right, y = forward, each -1..1.
        public static void Move(Vector2 dir)
        {
            Axis("Right", "Left", dir.x);
            Axis("Up", "Down", dir.y);
        }

        // Camera turn speed, like a gamepad stick: x = right, y = up, each -1..1.
        public static void Look(Vector2 speed)
        {
            Axis("CameraRight", "CameraLeft", speed.x);
            Axis("CameraUp", "CameraDown", speed.y);
        }

        // On the bike: throttle 0..1, steering -1 (left) .. 1 (right).
        public static void Drive(float throttle, float steer)
        {
            if (throttle > 0f) Press("VehicleAccelerator", Mathf.Clamp01(throttle)); else Release("VehicleAccelerator");
            Axis("SteerRight", "SteerLeft", steer);
        }

        private static void Axis(string positive, string negative, float v)
        {
            if (v > 0.001f) { Press(positive, Mathf.Clamp01(v)); Release(negative); }
            else if (v < -0.001f) { Press(negative, Mathf.Clamp01(-v)); Release(positive); }
            else { Release(positive); Release(negative); }
        }

        public static IEnumerable<string> ActionNames
        {
            get
            {
                foreach (var set in Sets())
                {
                    var actions = set.Actions;
                    for (int i = 0; i < actions.Count; i++) yield return $"{set.GetIl2CppType().Name}.{actions[i].Name}";
                }
            }
        }

        // A name the game doesn't have would do nothing without a word. (The names are known once there is a player and a
        // bike; until then nothing is said.)
        private static readonly HashSet<string> known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static float nextNameCheck;

        private static void CheckName(string action)
        {
            if (known.Contains(action) || Time.realtimeSinceStartup < nextNameCheck) return;
            nextNameCheck = Time.realtimeSinceStartup + 1f;
            int sets = 0;
            foreach (var set in Sets())
            {
                sets++;
                for (int i = 0; i < set.Actions.Count; i++) known.Add(set.Actions[i].Name);
            }
            if (sets == 2 && known.Add(action)) PicnicLog.Warn($"Control: the game has no action called \"{action}\"");
        }

        private static IEnumerable<PlayerActionSet> Sets()
        {
            var pi = UnityEngine.Object.FindObjectOfType<PlayerInput>();
            if (pi?.Actions != null) yield return pi.Actions;
            var vi = UnityEngine.Object.FindObjectOfType<VehicleControllerInput>();
            if (vi?.Actions != null) yield return vi.Actions;
        }

        // Harmony postfix on PlayerActionSet.Update: apply the overrides after the devices were read.
        internal static void AfterSetUpdate(PlayerActionSet set, ulong tick, float dt)
        {
            if (holds.Count == 0 || set == null) return;
            bool any = false;
            var actions = set.Actions;
            for (int i = 0; i < actions.Count; i++)
            {
                var a = actions[i];
                if (!holds.TryGetValue(a.Name, out var h)) continue;
                a.CommitWithValue(Mathf.Max(h.Value, a.RawValue), tick, dt);
                any = true;
            }
            if (!any) return;
            foreach (var one in set.oneAxisActions) one.Update(tick, dt);
            foreach (var two in set.twoAxisActions) two.Update(tick, dt);
        }

        // Counts down taps once per frame (called by PicnicDriver).
        internal static void Tick()
        {
            if (anyKeyFrames > 0) anyKeyFrames--;
            if (holds.Count == 0) return;
            List<string> done = null;
            foreach (var kv in holds)
                if (kv.Value.FramesLeft > 0 && --kv.Value.FramesLeft == 0) (done ??= new List<string>()).Add(kv.Key);
            if (done != null) foreach (var k in done) holds.Remove(k);
        }

        // Hooks are installed on first use (like R2API's lazy SetHooks): mods that never drive input cost nothing.
        public static bool Loaded { get; private set; }

        private static void EnsureHooks()
        {
            var plugin = PicnicPlugin.Instance;
            if (Loaded || plugin == null) return;
            Loaded = true;
            try { Patch(plugin.Harmony); }
            catch (System.Exception e) { PicnicLog.Error("Control input hook failed: " + e.Message); }
        }

        private static void Patch(Harmony harmony)
        {
            var target = AccessTools.Method(typeof(PlayerActionSet), "Update", new[] { typeof(ulong), typeof(float) });
            harmony.Patch(target, postfix: new HarmonyMethod(typeof(Control), nameof(Postfix)));
            harmony.Patch(AccessTools.PropertyGetter(typeof(Input), nameof(Input.anyKeyDown)), postfix: new HarmonyMethod(typeof(Control), nameof(AnyKeyDownPostfix)));
            harmony.Patch(AccessTools.PropertyGetter(typeof(Input), nameof(Input.anyKey)), postfix: new HarmonyMethod(typeof(Control), nameof(AnyKeyPostfix)));
        }

        // anyKeyDown: true only in the first frame of a tap, like a real key; anyKey: for the whole tap.
        private static void AnyKeyDownPostfix(ref bool __result) { if (anyKeyFrames > 0 && Time.frameCount <= anyKeyDownFrame + 1) __result = true; }
        private static void AnyKeyPostfix(ref bool __result) { if (anyKeyFrames > 0) __result = true; }

        private static void Postfix(PlayerActionSet __instance, ulong __0, float __1)
        {
            try { AfterSetUpdate(__instance, __0, __1); }
            catch (Exception e) { PicnicLog.Error("Control: " + e.Message); holds.Clear(); }
        }
    }
}
