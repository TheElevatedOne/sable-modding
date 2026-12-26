using System;
using System.Collections.Generic;
using System.Linq;

namespace Glider
{
    internal static class Optimizations
    {
        // Every optimization, in apply order. Add new ones here.
        private static readonly List<Optimization> all = new List<Optimization>
        {
            new Fixes.JobWorkers(),
            new Fixes.StreamingBudget(),
            new Fixes.StreamingFrameCap(),
            new Fixes.SceneSearch(),
            new Fixes.PathLoading(),
            new Fixes.PathSpread(),
            new Fixes.PhysicsRate(),
            new Fixes.DistantColliders(),
            new Fixes.IdleTriggers(),
            new Fixes.ShakeSkip(),
            new Fixes.FarTurning(),
            new Fixes.InstancerSkip(),
            new Fixes.TinyThings(),
            new Fixes.NpcChecks(),
            new Fixes.AnimatorSleep(),
            new Fixes.ClothSleep(),
            new Fixes.EffectWarmUp(),
            new Fixes.ParticlePause(),
            new Fixes.MoveLookup(),
            new Fixes.GarbagePace(),
            new Fixes.HandleRelease(),
            new Fixes.SoundRange(),
            new Fixes.MouseRest(),
            new Fixes.PresentWait(),
            new Fixes.ShadowMap(),
        };

        internal static IReadOnlyList<Optimization> All => all;
        internal static int RunningCount => all.Count(o => o.Running);

        internal static Optimization Find(string name) =>
            all.Find(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase) || string.Equals(o.GetType().Name, name, StringComparison.OrdinalIgnoreCase));

        internal static void LoadAll(GliderPlugin plugin)
        {
            foreach (var o in all) o.Bind(plugin);
            foreach (var o in all) o.Switch(o.Enabled.Value);
        }
    }
}
