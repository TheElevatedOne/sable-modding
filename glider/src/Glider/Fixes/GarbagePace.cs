using System;
using BepInEx.Configuration;
using Glider.Native;
using HarmonyLib;

namespace Glider.Fixes
{
    // The game allocates memory in every frame, and the collector goes through everything that is in use to find what is
    // not: some 3 ms of every frame while it is at it, and a frame that is 8 ms longer at the end. It starts whenever the
    // garbage since the last time amounts to a sixth of (roughly twice) the memory in use. On top of that the game does
    // collections of its own in frames that are 2 ms shorter than usual, and once it had none of those for 3600 frames, a
    // full one: everything stops for 120 to 180 ms.
    //
    // Fix: the collector (Boehm's, part of GameAssembly.dll) has a lower limit for the garbage, which is 1 byte. With a
    // sensible one it runs a few times less often, for that much more memory. The game's own collections are left out, for
    // the collector does the same in small steps.
    public sealed unsafe class GarbagePace : Optimization
    {
        public override string Category => "Systems";
        public override string Name => "CollectGarbageLess";
        public override string Description => "Let more garbage pile up in memory before the game collects it, and collect it in small steps only.";
        public override string Status => $"{Il2CppSystem.GC.CollectionCount(0)} collections so far";

        // The end of min_bytes_allocd(), which reads the limit, and the limit itself (GC_min_bytes_allocd_minimum).
        private const int RvaReads = 0x2C7E75, RvaLimit = 0x2DF0F60;

        // The same request also unloads unused assets (200 ms), 20 minutes after the last time. The game does that whenever
        // the pause menu opens as well, so that this one can wait a little longer (s).
        private const float UnloadAtLast = 3000f;

        private static bool on, traveling;

        private ConfigEntry<int> megabytes;
        private long* limit;

        protected override void BindSettings(ConfigFile config)
        {
            megabytes = config.Bind(Category, "GarbageLimitMB", 128, "How much garbage may pile up at least, in MB. The game needs up to this much more memory.");
            megabytes.SettingChanged += (_, __) => { if (Running) Switched(true); };
        }

        protected internal override void Apply(GliderPlugin plugin)
        {
            limit = (long*)(EnginePatch.Module("GameAssembly.dll", RvaReads, 0x4D, 0x4f3236023a21eb39) + RvaLimit);
            if (*limit != 1) throw new InvalidOperationException("unknown garbage collector");
            plugin.Harmony.Patch(AccessTools.Method(typeof(MemoryGuard), nameof(MemoryGuard.Collect)), new HarmonyMethod(typeof(GarbagePace), nameof(Asked)));
            plugin.Harmony.Patch(AccessTools.Method(typeof(MemoryGuard), nameof(MemoryGuard.UnloadUnusedAssets)), new HarmonyMethod(typeof(GarbagePace), nameof(Unload)));
            plugin.Harmony.Patch(AccessTools.Method(typeof(FastTravelLocations._FastTravelRoutine_d__9), nameof(FastTravelLocations._FastTravelRoutine_d__9.MoveNext)),
                                 new HarmonyMethod(typeof(GarbagePace), nameof(Travels)), new HarmonyMethod(typeof(GarbagePace), nameof(Traveled)));
        }

        // The limit is read whenever a collection is done: a change shows after the next one.
        protected override void Switched(bool on)
        {
            GarbagePace.on = on;
            *limit = on ? Math.Clamp(megabytes.Value, 0, 2048) * 1048576L + 1 : 1;
        }

        private static bool Asked() => !on || Engine.Now - MemoryGuard.instance.lastAssetsUnloadTime > UnloadAtLast;

        // A fast travel ends with unloading, too. That takes place a second later, when the picture is back, and stops it
        // for 200 ms. The map, where every fast travel begins, has just done it.
        private static void Travels() => traveling = true;
        private static void Traveled() => traveling = false;
        private static bool Unload() => !on || !traveling;
    }
}
