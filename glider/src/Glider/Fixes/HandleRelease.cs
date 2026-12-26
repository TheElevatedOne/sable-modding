using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.Runtime;

namespace Glider.Fixes
{
    // Every time a mod looks at one of the game's objects, the mod loader (Il2CppInterop) wraps it and asks the game for a
    // handle that keeps it alive. When such a wrapper is no longer used, the runtime of the mods gives the handle back, and
    // it does so for thousands at a time, on a thread of its own. The game keeps all handles in one table behind one lock,
    // and the main thread needs that lock too, whenever a mod uses a wrapper: while the other thread is at it, the two take
    // turns, and every turn is a trip to the operating system. A frame in which that happens takes 100 to 200 ms instead of
    // 3; on a ride it happened about once in three minutes, with any mod.
    //
    // Here the handles are only collected on that thread, and given back by the main thread itself, a share of them every
    // frame: nobody else wants the lock then, and it costs 30 ns each.
    public sealed class HandleRelease : Optimization
    {
        public override string Category => "Systems";
        public override string Name => "ReleaseHandlesOnMainThread";
        public override string Description => "Give back the handles that mods hold on the game's objects a few at a time on the main thread, instead of thousands at once on another one, which froze the game for 100 to 200 ms now and then.";
        public override string Status => $"{released} given back, {most} at most in a frame ({mostMs:0.00} ms), {peak} at most waiting" + (waiting.IsEmpty ? "" : $", {waiting.Count} waiting");

        private const double LeastMs = 0.1, MostMs = 1.0, PerWaiting = 1.0 / 100000;    // of a frame; more when many wait

        private static readonly ConcurrentQueue<nint> waiting = new ConcurrentQueue<nint>();
        private static volatile bool on;
        private static AccessTools.FieldRef<Il2CppObjectBase, nint> handleOf;
        private static AccessTools.FieldRef<Il2CppObjectBase, IntPtr> pooledOf;
        private static Action<IntPtr> forget;
        private long released;
        private int most, peak;
        private double mostMs;

        protected internal override void Apply(GliderPlugin plugin)
        {
            // (written for Il2CppInterop 1.5: a wrapper's finalizer frees `myGcHandle` and takes `pooledPtr` out of the pool)
            var handle = AccessTools.Field(typeof(Il2CppObjectBase), "myGcHandle");
            var pooled = AccessTools.Field(typeof(Il2CppObjectBase), "pooledPtr");
            var remove = AccessTools.Method(typeof(Il2CppObjectPool), "Remove", new[] { typeof(IntPtr) });
            var finalize = AccessTools.Method(typeof(Il2CppObjectBase), "Finalize");
            if (handle?.FieldType != typeof(nint) || pooled?.FieldType != typeof(IntPtr) || remove == null || !remove.IsStatic || finalize == null)
                throw new InvalidOperationException("the mod loader's wrappers are not the ones this was written for");
            handleOf = AccessTools.FieldRefAccess<Il2CppObjectBase, nint>(handle);
            pooledOf = AccessTools.FieldRefAccess<Il2CppObjectBase, IntPtr>(pooled);
            forget = (Action<IntPtr>)Delegate.CreateDelegate(typeof(Action<IntPtr>), remove);
            plugin.Harmony.Patch(finalize, new HarmonyMethod(typeof(HandleRelease), nameof(Finalizing)));
            GliderDriver.OnUpdate(this, Tick);
        }

        protected override void Switched(bool enabled)
        {
            on = enabled;
            if (!enabled) Release(long.MaxValue);
        }

        // On the runtime's finalizer thread, instead of the wrapper's own finalizer.
        private static bool Finalizing(Il2CppObjectBase __instance)
        {
            if (!on) return true;
            var pooled = pooledOf(__instance);
            if (pooled != IntPtr.Zero) forget(pooled);
            nint handle = handleOf(__instance);
            if (handle != 0) waiting.Enqueue(handle);
            return false;
        }

        private void Tick()
        {
            if (waiting.IsEmpty) return;
            int count = waiting.Count;
            if (count > peak) peak = count;
            Release((long)(Math.Min(MostMs, LeastMs + count * PerWaiting) * Stopwatch.Frequency / 1000));
        }

        private void Release(long ticks)
        {
            long start = Stopwatch.GetTimestamp();
            int n = 0;
            while (waiting.TryDequeue(out nint handle))
            {
                IL2CPP.il2cpp_gchandle_free(handle);
                if ((++n & 63) == 0 && Stopwatch.GetTimestamp() - start > ticks) break;
            }
            released += n;
            if (n > most) { most = n; mostMs = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency; }
        }
    }
}
