using GPUInstancer;
using HarmonyLib;
using Settings;
using UnityEngine;

namespace Glider.Fixes
{
    // Every piece of scenery that finishes loading makes the game apply its level-of-detail setting again, and for that
    // it searches all objects of the loaded world for GPU Instancer's one manager: a few milliseconds each time, in
    // frames that are busy loading already. The manager stays the same, so it is remembered instead.
    public sealed class SceneSearch : Optimization
    {
        public override string Category => "Streaming";
        public override string Name => "SkipSceneSearches";
        public override string Description => "Remember an object that the game searches the whole world for whenever a piece of scenery is loaded.";
        public override string Status => $"{skipped} searches saved";

        private static bool active;
        private static int skipped;
        private static GPUInstancerManager manager;

        protected internal override void Apply(GliderPlugin plugin) =>
            plugin.Harmony.Patch(AccessTools.Method(typeof(QualityManager), nameof(QualityManager.ApplyLodBias)), new HarmonyMethod(typeof(SceneSearch), nameof(Prefix)));

        protected override void Switched(bool on) { active = on; manager = null; }

        // The same as the game's method, but for where the manager comes from. (Only an active one counts, as in a search.)
        private static bool Prefix(QualityManager __instance)
        {
            if (!active) return true;
            var level = __instance.currentQualityLevel;
            var settings = SingletonAsset.Instance<SettingsManager>();
            if (level == null || settings == null) return true;
            if (manager == null || !manager.isActiveAndEnabled) manager = Object.FindObjectOfType<GPUInstancerManager>();
            else skipped++;
            if (manager == null) return false;
            float bias = settings.LodBias switch
            {
                LodBiasOption.Low => level.lowLodBias,
                LodBiasOption.High => level.highLodBias,
                _ => level.defaultLodBias,
            };
            GPUInstancerAPI.SetLODBias(manager, bias, null);
            return false;
        }
    }
}
