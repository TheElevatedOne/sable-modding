using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace Glider.Fixes
{
    // The game sets Time.fixedDeltaTime to the last frame's time at the end of every frame (PhysicsTimeStep), so
    // physics and every FixedUpdate run once per rendered frame: 144 times a second at 144 fps, ~1.6 ms per frame
    // with ~15000 colliders. Measured: stepping every other frame 130 -> 148 fps.
    //
    // Option: cap the physics rate. Above the cap, physics steps every n-th frame with an n-frame time step
    // (the same total simulated time). The player's and the bike's rigidbodies are set to interpolate so their
    // motion stays smooth between steps. Off by default: needs a feel test on the bike.
    public sealed class PhysicsRate : Optimization
    {
        public override string Category => "Physics";
        public override string Name => "CapPhysicsRate";
        public override string Description =>
            "Run physics at most PhysicsMaxRate times per second instead of once every rendered frame (experimental).";
        public override bool EnabledByDefault => false;

        private static ConfigEntry<float> maxRate;
        public static bool Active = true;
        private static float nextInterpCheck;

        protected override void BindSettings(ConfigFile config)
        {
            maxRate = config.Bind(Category, "PhysicsMaxRate", 72f, "Physics steps per second at most (the game normally steps once per frame).");
        }

        protected internal override void Apply(GliderPlugin plugin)
        {
            var m = AccessTools.Method(typeof(PhysicsTimeStep._UpdateEndOfFrame_d__8), "MoveNext");
            plugin.Harmony.Patch(m, postfix: new HarmonyMethod(typeof(PhysicsRate), nameof(Postfix)));
            GliderDriver.OnUpdate(Interpolate);
        }

        // Runs right after the game set fixedDeltaTime for the next frame.
        private static void Postfix()
        {
            if (!Active || maxRate.Value <= 0f) return;
            float dt = Time.fixedDeltaTime, min = 1f / maxRate.Value;
            if (dt <= 0f || dt >= min) return;
            int n = Mathf.Max(1, Mathf.FloorToInt(min / dt + 0.5f));
            Time.fixedDeltaTime = Mathf.Min(dt * n, 0.05f);
        }

        private static void Interpolate()
        {
            if (!Active || Time.realtimeSinceStartup < nextInterpCheck) return;
            nextInterpCheck = Time.realtimeSinceStartup + 2f;
            var main = SableGameManager.MainVehicle;
            if (main != null) { var rb = main.GetComponent<Rigidbody>(); if (rb != null && rb.interpolation == RigidbodyInterpolation.None) rb.interpolation = RigidbodyInterpolation.Interpolate; }
            var player = Object.FindObjectOfType<SableCharacterController>();
            if (player != null) { var rb = player.GetComponent<Rigidbody>(); if (rb != null && rb.interpolation == RigidbodyInterpolation.None) rb.interpolation = RigidbodyInterpolation.Interpolate; }
        }
    }
}
