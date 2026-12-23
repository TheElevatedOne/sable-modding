using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;

namespace Glider.Fixes
{
    // Unity 2020.3.35f1 / this UnityPlayer.dll only: every address is checked first.
    //
    // At the start of each frame the main thread calls GfxDeviceD3D11Base::WaitForLastPresentationAndGetTimestamp:
    //   1. waits++ (device+0x5BA8; presents++ is at +0x5BB0, in OnAfterPresent on the render thread)
    //   2. WaitForLastPresentation: acquires a semaphore (device+0x5C10). The render thread releases it in
    //      PushEventQuery, after it has waited for the GPU to finish the frame before the one it just presented.
    //   3. reads the present time.
    // The semaphore starts with maxQueuedFrames (2) tokens, but one release is always held back with the newest
    // event query, so the main thread can only start frame N+1 once frame N is presented: it is never more than
    // one frame ahead and sleeps ~1.6 ms of every ~6.6 ms frame, on any hardware. Sable issues its whole frame at
    // the very end, so that sleep overlaps nothing.
    //
    // Fix: put extra tokens into the semaphore, so the main thread may run that many frames further ahead.
    // Measured standing still, uncapped (frames counted by the engine's own present counter): 150 -> 200 fps
    // with one extra frame; a second one adds nothing. Steps 1 and 3 stay untouched: D3D11SwapChain::Adjust
    // (resolution changes) refuses to run unless waits == presents. (The first version of this fix skipped the
    // whole call and so broke every resolution switch.)
    public sealed unsafe class PresentWait : Optimization
    {
        public override string Category => "Rendering";
        public override string Name => "RunAheadOfPresent";
        public override string Description =>
            "Let the main thread start the next frame while the previous one is still being presented (Unity engine patch, D3D11 only).";
        public override string Status => installed ? $"{ExtraFrames} frame(s) ahead" : State;

        public static string State = "not installed";

        // Frames the main thread may run further ahead.
        public static volatile int ExtraFrames;
        public static volatile bool Measure;            // time the wait (two Stopwatch reads per frame)
        public static long Calls, TicksSemaphore;       // since the last ResetStats (Stopwatch ticks)
        public static void ResetStats() { Calls = TicksSemaphore = 0; }

        // waits and presents counted by the engine: presents per second is the real frame rate on screen.
        public static bool Counters(out long waits, out long presents)
        {
            waits = presents = 0;
            if (device == IntPtr.Zero) return false;
            waits = Volatile.Read(ref *(long*)(device + OffWaits));
            presents = Volatile.Read(ref *(long*)(device + OffPresents));
            return true;
        }

        private const int RvaGetGfxDevice = 0x8AB4D0, RvaClientThunk = 0x4FB900, RvaSemRelease = 0x101ECE0;
        private const int RvaWaitTimestamp = 0x447730, RvaWait = 0x4476D0;
        private const int SlotWaitTimestamp = 0x680, SlotWait = 0xB18;
        private const int RealDeviceOffset = 0x2508, OffWaits = 0x5BA8, OffPresents = 0x5BB0, OffSemaphore = 0x5C10;
        private const int RvaScreenManager = 0x19CF178, OffWaitable = 0x360;

        private static IntPtr device;
        private static delegate* unmanaged<IntPtr, void> origWait;
        private static delegate* unmanaged<IntPtr, uint, void> semRelease;
        private static int extraNow;                 // tokens released beyond the engine's own
        private static bool installed;
        private bool tried;
        private BepInEx.Configuration.ConfigEntry<int> extraFrames;

        [DllImport("kernel32")] private static extern IntPtr GetModuleHandleW([MarshalAs(UnmanagedType.LPWStr)] string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr addr, UIntPtr size, uint prot, out uint old);

        protected override void BindSettings(BepInEx.Configuration.ConfigFile config)
        {
            extraFrames = config.Bind(Category, "RunAheadFrames", 1, "Frames the main thread may run further ahead (1-2). One is enough; each adds one frame of input delay at most.");
            extraFrames.SettingChanged += (_, __) => { if (installed && Running) ExtraFrames = Wanted; };
        }

        protected internal override void Apply(GliderPlugin plugin)
        {
            GliderDriver.OnUpdate(this, () =>
            {
                // Once, from the main thread, when gameplay is up: nothing to gain on the title screen.
                if (tried || SableGameManager.MainCharacter == null) return;
                tried = true;
                if (Install()) ExtraFrames = Wanted;
                plugin.Log.LogInfo("RunAheadOfPresent: " + State);
            });
        }

        private int Wanted => Math.Clamp(extraFrames.Value, 1, 2);

        protected override void Switched(bool on)
        {
            if (installed) ExtraFrames = on ? Wanted : 0;
        }

        // Main thread only. Safe to call again.
        public static bool Install()
        {
            if (installed) return true;
            IntPtr mod = GetModuleHandleW("UnityPlayer.dll");
            if (mod == IntPtr.Zero) { State = "UnityPlayer.dll not found"; return false; }
            try
            {
                Native.EnginePatch.Function(RvaGetGfxDevice, 8, 0x2e797fc4fbc80c8);
                Native.EnginePatch.Function(RvaWait, 0x20, 0x6493819974f690dc);
                Native.EnginePatch.Function(RvaSemRelease, 0x10, 0x573c5f319eec4753);
            }
            catch (InvalidOperationException e) { State = e.Message; return false; }
            var client = ((delegate* unmanaged<IntPtr>)(mod + RvaGetGfxDevice))();
            if (client == IntPtr.Zero) { State = "no gfx device"; return false; }
            if (Marshal.ReadIntPtr(Marshal.ReadIntPtr(client) + SlotWaitTimestamp) != mod + RvaClientThunk) { State = "not the threaded D3D11 client device of this Unity build"; return false; }
            var real = Marshal.ReadIntPtr(client + RealDeviceOffset);
            var vtable = Marshal.ReadIntPtr(real);
            if (Marshal.ReadIntPtr(vtable + SlotWaitTimestamp) != mod + RvaWaitTimestamp || Marshal.ReadIntPtr(vtable + SlotWait) != mod + RvaWait)
            { State = "unexpected D3D11 wait methods"; return false; }
            var screen = Marshal.ReadIntPtr(mod + RvaScreenManager);
            if (screen != IntPtr.Zero && Marshal.ReadByte(screen + OffWaitable) != 0) { State = "waitable swap chain in use: nothing to do"; return false; }
            origWait = (delegate* unmanaged<IntPtr, void>)(mod + RvaWait);
            semRelease = (delegate* unmanaged<IntPtr, uint, void>)(mod + RvaSemRelease);
            device = real;
            IntPtr slot = vtable + SlotWait;
            if (!VirtualProtect(slot, (UIntPtr)8, 0x04, out uint old)) { State = "VirtualProtect failed"; return false; }
            Marshal.WriteIntPtr(slot, (IntPtr)(delegate* unmanaged<IntPtr, void>)&HookWait);
            VirtualProtect(slot, (UIntPtr)8, old, out _);
            installed = true;
            State = "installed";
            return true;
        }

        [UnmanagedCallersOnly]
        private static void HookWait(IntPtr self)
        {
            long t0 = Measure ? Stopwatch.GetTimestamp() : 0;
            if (self == device)
            {
                int want = ExtraFrames;
                if (want > extraNow) { semRelease(Marshal.ReadIntPtr(self + OffSemaphore), (uint)(want - extraNow)); extraNow = want; }
                // Taking a token back is one more wait: for the frame that is still on its way.
                for (; want < extraNow; extraNow--) origWait(self);
            }
            origWait(self);
            if (Measure) { TicksSemaphore += Stopwatch.GetTimestamp() - t0; Calls++; }
        }
    }
}
