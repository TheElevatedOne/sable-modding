using System;
using System.Collections.Generic;
using FMODUnity;
using HarmonyLib;
using UnityEngine;

namespace Glider.Fixes
{
    // Every frame the sound system measures how far the camera is from each of its hundreds of sound emitters, to
    // start the ones in range and stop the others: the costliest single script of the game. A few times a second is
    // plenty. This hands it a part of the list per frame, so that each emitter still has its turn 8 times a second.
    public sealed unsafe class SoundRange : Optimization
    {
        public override string Category => "Systems";
        public override string Name => "LimitSoundRangeChecks";
        public override string Description => "Check which sounds are in range 8 times a second instead of every frame.";
        public override string Status => $"{part} of {total} sounds per frame";

        private const float ChecksPerSecond = 8f;
        private const int OffsetItems = 0x10, OffsetSize = 0x18, OffsetVersion = 0x1C, FirstItem = 4 * 8;      // List<T> and arrays of IL2CPP

        private static SoundRange instance;
        private static int offsetEmitters;

        private Il2CppSystem.Collections.Generic.List<StudioEventEmitter> real, slice;
        private IntPtr[] handed = new IntPtr[64];
        private IntPtr manager;
        private int next, part, total, room, errors;

        protected internal override void Apply(GliderPlugin plugin)
        {
            instance = this;
            offsetEmitters = (int)Il2CppInterop.Runtime.IL2CPP.il2cpp_field_get_offset(
                Il2CppInterop.Runtime.IL2CPP.GetIl2CppField(Il2CppInterop.Runtime.Il2CppClassPointerStore<RuntimeManager>.NativeClassPtr, "activeEmitters"));
            var update = AccessTools.Method(typeof(RuntimeManager), "Update");
            plugin.Harmony.Patch(update, new HarmonyMethod(typeof(SoundRange), nameof(Before)), new HarmonyMethod(typeof(SoundRange), nameof(After)));
        }

        private static void Before(RuntimeManager __instance)
        {
            var self = instance;
            if (self == null || !self.Running) return;
            try
            {
                self.SwapBack();        // (only if the last update threw)
                self.Swap(__instance);
            }
            catch (Exception e) { if (++self.errors >= 3) self.Fail(e); }
        }

        private static void After() => instance?.SwapBack();

        private void Swap(RuntimeManager m)
        {
            real = m.activeEmitters;
            if (real == null) return;
            total = *(int*)(real.Pointer + OffsetSize);
            part = Math.Max(8, (int)MathF.Ceiling(total * Math.Min(Engine.Delta, 0.1f) * ChecksPerSecond));
            if (part >= total) { part = total; real = null; return; }
            // The list has room for all, so that filling it never allocates.
            if (slice == null || room < total) slice = new Il2CppSystem.Collections.Generic.List<StudioEventEmitter>(room = total * 2);
            if (handed.Length < part) handed = new IntPtr[part * 2];
            var from = (IntPtr*)(*(byte**)(real.Pointer + OffsetItems) + FirstItem);
            var to = (IntPtr*)(*(byte**)(slice.Pointer + OffsetItems) + FirstItem);
            for (int i = 0; i < part; i++)
            {
                if (++next >= total) next = 0;
                to[i] = handed[i] = from[next];
            }
            *(int*)(slice.Pointer + OffsetSize) = part;
            *(int*)(slice.Pointer + OffsetVersion) = 0;
            manager = m.Pointer;
            *(IntPtr*)(manager + offsetEmitters) = slice.Pointer;
        }

        private void SwapBack()
        {
            if (real == null || manager == IntPtr.Zero) return;
            *(IntPtr*)(manager + offsetEmitters) = real.Pointer;
            // Emitters that play only once take themselves off the list when they are done, and others may join: the
            // same goes for the real list then.
            if (*(int*)(slice.Pointer + OffsetVersion) != 0)
            {
                var now = new HashSet<IntPtr>();
                for (int i = 0; i < slice.Count; i++) now.Add(slice[i].Pointer);
                var before = new HashSet<IntPtr>();
                for (int i = 0; i < part; i++) before.Add(handed[i]);
                for (int i = real.Count - 1; i >= 0; i--) if (before.Contains(real[i].Pointer) && !now.Contains(real[i].Pointer)) real.RemoveAt(i);
                for (int i = 0; i < slice.Count; i++) if (!before.Contains(slice[i].Pointer) && !real.Contains(slice[i])) real.Add(slice[i]);
            }
            manager = IntPtr.Zero;
            real = null;
        }
    }
}
