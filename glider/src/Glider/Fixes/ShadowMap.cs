using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace Glider.Fixes
{
    // The sun's shadow map is as large as the graphics card allows (4096 x 4096 at 1080p, 8192 at 4K), whatever the
    // game's own shadow setting says, and filling it is the largest part of the GPU's work. This makes it smaller.
    // Changes the picture a little (shadow edges are less sharp), so it's off by default.
    public sealed class ShadowMap : Optimization
    {
        public override string Category => "Rendering";
        public override string Name => "SmallerShadowMap";
        public override string Description => "Draw shadows at a lower resolution. For slow graphics cards: shadow edges get a little softer.";
        public override bool EnabledByDefault => false;
        public override string Status => $"{1 << steps.Value}x smaller each way";

        private static ConfigEntry<int> steps;
        private static bool active;

        protected override void BindSettings(ConfigFile config) =>
            steps = config.Bind(Category, "ShadowMapSteps", 1, new ConfigDescription("How often the shadow map's size is halved.", new AcceptableValueRange<int>(1, 3)));

        protected internal override void Apply(GliderPlugin plugin) =>
            plugin.Harmony.Patch(AccessTools.PropertyGetter(typeof(QualityManager), nameof(QualityManager.ShadowResolution)), postfix: new HarmonyMethod(typeof(ShadowMap), nameof(Postfix)));

        protected override void Switched(bool on) => active = on;

        private static void Postfix(ref ShadowResolution __result)
        {
            if (active) __result = (ShadowResolution)System.Math.Max(0, (int)__result - steps.Value);
        }
    }
}
