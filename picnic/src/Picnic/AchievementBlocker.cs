using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using BepInEx;

namespace Picnic
{
    // Stops achievements and stats from reaching Steam, for testing and cheating without touching the account.
    //
    // steam_api64.dll's flat functions are 7-byte stubs that jump through the ISteamUserStats function table
    // (mov rax,[rcx]; jmp [rax+slot]), too small to patch safely. Instead the table entries themselves are swapped,
    // so every caller is covered. The interface only exists once the game has initialised Steam, so installing is
    // retried every frame until then. While blocked, the calls report success to the game and do nothing.
    internal static unsafe class AchievementBlocker
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate byte NameFn(IntPtr self, IntPtr name);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate byte ProgressFn(IntPtr self, IntPtr name, uint current, uint max);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate byte StatIntFn(IntPtr self, IntPtr name, int value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate byte StatFloatFn(IntPtr self, IntPtr name, float value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate byte AvgRateFn(IntPtr self, IntPtr name, float count, double length);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate byte SelfFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr GetInterfaceFn();

        [DllImport("kernel32.dll")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        private const uint PAGE_READWRITE = 0x04;

        private static readonly List<Delegate> keepAlive = new List<Delegate>();
        private static NameFn origSetAchievement;
        private static ProgressFn origIndicateProgress;
        private static StatIntFn origSetStatInt;
        private static StatFloatFn origSetStatFloat;
        private static AvgRateFn origUpdateAvgRate;
        private static SelfFn origStoreStats;

        private static IntPtr lib;
        private static GetInterfaceFn getInterface;
        private static bool failed;

        internal static bool Wanted { get; set; }
        internal static bool Installed { get; private set; }
        internal static int BlockedCalls { get; private set; }

        // Called every frame by PicnicDriver while blocking is wanted.
        internal static void Tick()
        {
            if (Wanted && !Installed && !failed) TryInstall();
        }

        internal static bool TryInstall()
        {
            if (Installed) return true;
            if (failed) return false;
            try
            {
                if (!TryLoad()) { Fail("steam_api64.dll not found"); return false; }
                var self = getInterface();
                if (self == IntPtr.Zero) return false; // Steam not initialised yet
                var table = *(IntPtr**)self;

                Swap(table, "SetAchievement", new NameFn(SetAchievement), out origSetAchievement);
                Swap(table, "IndicateAchievementProgress", new ProgressFn(IndicateProgress), out origIndicateProgress);
                Swap(table, "SetStatInt32", new StatIntFn(SetStatInt), out origSetStatInt);
                Swap(table, "SetStatFloat", new StatFloatFn(SetStatFloat), out origSetStatFloat);
                Swap(table, "UpdateAvgRateStat", new AvgRateFn(UpdateAvgRate), out origUpdateAvgRate);
                Swap(table, "StoreStats", new SelfFn(StoreStats), out origStoreStats);
            }
            catch (Exception e)
            {
                Fail(e.ToString());
                return false;
            }
            Installed = true;
            PicnicLog.Info("Achievement blocker installed: Steam achievements and stats are blocked");
            return true;
        }

        // The game is connected to Steam. False without Steam: then nothing can reach it anyway.
        internal static bool SteamRunning
        {
            get
            {
                if (Installed) return true;
                if (!TryLoad()) return false;
                try { return getInterface() != IntPtr.Zero; } catch { return false; }
            }
        }

        private static bool TryLoad()
        {
            if (lib != IntPtr.Zero) return true;
            var path = Path.Combine(Paths.GameRootPath, "Sable_Data", "Plugins", "x86_64", "steam_api64.dll");
            if (!NativeLibrary.TryLoad(path, out var found)) return false;
            getInterface = Marshal.GetDelegateForFunctionPointer<GetInterfaceFn>(NativeLibrary.GetExport(found, "SteamAPI_SteamUserStats_v012"));
            lib = found;
            return true;
        }

        private static void Fail(string why)
        {
            failed = true;
            PicnicLog.Error("Achievement blocker failed, Steam achievements are NOT blocked: " + why);
        }

        // Reads the table slot from the flat stub (48 8B 01 = mov rax,[rcx]; 48 FF 60 xx = jmp [rax+xx]) and
        // replaces that entry.
        private static void Swap<T>(IntPtr* table, string name, T replacement, out T original) where T : Delegate
        {
            byte* stub = (byte*)NativeLibrary.GetExport(lib, "SteamAPI_ISteamUserStats_" + name);
            int slot;
            if (stub[0] == 0x48 && stub[1] == 0x8B && stub[2] == 0x01 && stub[3] == 0x48 && stub[4] == 0xFF && stub[5] == 0x60) slot = stub[6];
            else if (stub[0] == 0x48 && stub[1] == 0x8B && stub[2] == 0x01 && stub[3] == 0x48 && stub[4] == 0xFF && stub[5] == 0xA0) slot = *(int*)(stub + 6);
            else throw new InvalidOperationException($"unexpected stub for {name}: {stub[0]:X2} {stub[1]:X2} {stub[2]:X2} {stub[3]:X2} {stub[4]:X2} {stub[5]:X2}");

            IntPtr* entry = (IntPtr*)((byte*)table + slot);
            original = Marshal.GetDelegateForFunctionPointer<T>(*entry);
            keepAlive.Add(replacement);
            keepAlive.Add(original);
            var fp = Marshal.GetFunctionPointerForDelegate(replacement);
            if (!VirtualProtect((IntPtr)entry, (UIntPtr)8, PAGE_READWRITE, out uint old)) throw new InvalidOperationException("VirtualProtect failed for " + name);
            *entry = fp;
            VirtualProtect((IntPtr)entry, (UIntPtr)8, old, out _);
        }

        private static bool Block(string what, IntPtr name)
        {
            if (!Wanted) return false;
            BlockedCalls++;
            string n = "";
            try { if (name != IntPtr.Zero) n = Marshal.PtrToStringUTF8(name); } catch { }
            PicnicLog.Info($"Achievement blocker: blocked {what}({n})");
            return true;
        }

        private static byte SetAchievement(IntPtr self, IntPtr name) => Block("SetAchievement", name) ? (byte)1 : origSetAchievement(self, name);
        private static byte IndicateProgress(IntPtr self, IntPtr name, uint c, uint m) => Block("IndicateAchievementProgress", name) ? (byte)1 : origIndicateProgress(self, name, c, m);
        private static byte SetStatInt(IntPtr self, IntPtr name, int v) => Block("SetStatInt32", name) ? (byte)1 : origSetStatInt(self, name, v);
        private static byte SetStatFloat(IntPtr self, IntPtr name, float v) => Block("SetStatFloat", name) ? (byte)1 : origSetStatFloat(self, name, v);
        private static byte UpdateAvgRate(IntPtr self, IntPtr name, float c, double l) => Block("UpdateAvgRateStat", name) ? (byte)1 : origUpdateAvgRate(self, name, c, l);
        private static byte StoreStats(IntPtr self) => Block("StoreStats", IntPtr.Zero) ? (byte)1 : origStoreStats(self);
    }
}
