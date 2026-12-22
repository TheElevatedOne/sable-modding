using System.Collections.Generic;
using System.Linq;

namespace Glider
{
    internal static class Optimizations
    {
        // Every optimization, in apply order. Add new ones here.
        private static readonly List<Optimization> all = new List<Optimization>
        {
            new Glider.Fixes.StreamingBudget(),
            new Glider.Fixes.StreamingFrameCap(),
            new Glider.Fixes.PhysicsRate(),
            new Glider.Fixes.DistantColliders(),
            new Glider.Fixes.SleepingTriggers(),
            new Glider.Fixes.MeshMerge(),
            new Glider.Fixes.AnimatorSleep(),
            new Glider.Fixes.PresentWait(),
        };

        internal static int Count => all.Count;
        internal static int EnabledCount => all.Count(o => o.Applied);

        internal static void LoadAll(GliderPlugin plugin)
        {
            foreach (var o in all) o.Bind(plugin.Config);
            foreach (var o in all) o.TryApply(plugin);
        }
    }
}
