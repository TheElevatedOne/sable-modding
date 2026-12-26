using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace GliderProbe
{
    // How often the game gives back a lock (GLIDER_PROBE_LOCKS=1): its runtime asks the system to reset a signal every time
    // (see PathGraphs in Glider), through one entry of GameAssembly's import table. That entry is pointed at a counter here.
    internal sealed unsafe partial class Probe
    {
        private static readonly bool CountLocks = Environment.GetEnvironmentVariable("GLIDER_PROBE_LOCKS") == "1";
        private const int RvaResetEventImport = 0x257B158;
        private static delegate* unmanaged<IntPtr, int> realReset;
        private static long lockResets, lockResetsMain, lockTicksMain;
        private static int lockMainThread;
        private static long locksStarted, locksFrames;
        private static bool locksOn, lockSites;
        private static long lockFrom, lockTo;
        private static readonly Dictionary<string, int> lockCallers = new Dictionary<string, int>();

        [DllImport("kernel32")] private static extern int VirtualProtect(void* address, nuint size, uint protect, uint* old);

        [UnmanagedCallersOnly]
        private static int CountedReset(IntPtr handle)
        {
            if (Environment.CurrentManagedThreadId == lockMainThread)
            {
                if (lockSites) NoteCaller();
                long t0 = Stopwatch.GetTimestamp();
                int result = realReset(handle);
                lockTicksMain += Stopwatch.GetTimestamp() - t0;
                lockResetsMain++;
                return result;
            }
            Interlocked.Increment(ref lockResets);
            return realReset(handle);
        }

        // Who gives the lock back: the first addresses on the stack that lie behind a call in the game's code.
        private static void NoteCaller()
        {
            long* sp = stackalloc long[1];
            var chain = new System.Text.StringBuilder();
            for (int i = 1, found = 0; i < 600 && found < 7; i++)
            {
                long value = sp[i];
                if (value < lockFrom + 0x1000 || value >= lockTo) continue;
                byte* code = (byte*)value;
                bool call = code[-5] == 0xE8 || code[-6] == 0xFF && (code[-5] & 0x38) == 0x10 || code[-2] == 0xFF && (code[-1] & 0x38) == 0x10
                            || code[-3] == 0xFF && (code[-2] & 0x38) == 0x10 || code[-7] == 0xFF && (code[-6] & 0x38) == 0x10 || code[-4] == 0xFF && (code[-3] & 0x38) == 0x10;
                if (!call) continue;
                if (found++ > 0) chain.Append(' ');
                chain.Append((value - lockFrom).ToString("x"));
            }
            string key = chain.ToString();
            lockCallers[key] = lockCallers.TryGetValue(key, out int n) ? n + 1 : 1;
        }

        // Counts what `work` gives back, and says where from.
        internal void LockSites(string what, Action work)
        {
            if (!CountLocks) { work(); return; }
            LocksStart();
            if (!locksOn) { work(); return; }
            lockCallers.Clear();
            long before = lockResetsMain, t0 = Stopwatch.GetTimestamp();
            lockSites = true;
            try { work(); } finally { lockSites = false; }
            Log($"  locks, {what}: {lockResetsMain - before} given back in {1000.0 * (Stopwatch.GetTimestamp() - t0) / Stopwatch.Frequency:0.00} ms");
            foreach (var site in lockCallers.OrderByDescending(s => s.Value).Take(12)) Log($"    locksite {site.Value} {site.Key}");
        }

        // On the main thread, when recording begins.
        private void LocksStart()
        {
            if (!CountLocks || locksOn) return;
            try
            {
                IntPtr module = IntPtr.Zero;
                foreach (ProcessModule m in Process.GetCurrentProcess().Modules)
                    if (string.Equals(m.ModuleName, "GameAssembly.dll", StringComparison.OrdinalIgnoreCase)) { module = m.BaseAddress; lockFrom = (long)m.BaseAddress; lockTo = lockFrom + m.ModuleMemorySize; }
                var kernel = NativeLibrary.Load("kernel32");
                var known = NativeLibrary.GetExport(kernel, "ResetEvent");
                var slot = (IntPtr*)(module + RvaResetEventImport);
                if (module == IntPtr.Zero || *slot != known) { Log($"locks: the import isn't where it was ({(module == IntPtr.Zero ? 0 : (long)*slot):x} instead of {(long)known:x})"); return; }
                realReset = (delegate* unmanaged<IntPtr, int>)*slot;
                lockMainThread = Environment.CurrentManagedThreadId;
                uint old;
                if (VirtualProtect(slot, 8, 0x04, &old) == 0) { Log("locks: the import table can't be written"); return; }
                *slot = (IntPtr)(delegate* unmanaged<IntPtr, int>)&CountedReset;
                VirtualProtect(slot, 8, old, &old);
                locksOn = true; locksStarted = Stopwatch.GetTimestamp();
                Log("locks: counting");
            }
            catch (Exception e) { Log("locks: " + e.Message); }
        }

        private void LocksWrite()
        {
            if (!locksOn || locksFrames == 0) return;
            double seconds = (Stopwatch.GetTimestamp() - locksStarted) / (double)Stopwatch.Frequency;
            Log($"locks: {lockResetsMain / (double)locksFrames:0} given back per frame on the main thread, {1e6 * lockTicksMain / Stopwatch.Frequency / locksFrames:0} microseconds per frame in the system for it "
                + $"({(lockResetsMain == 0 ? 0 : 1e9 * lockTicksMain / Stopwatch.Frequency / lockResetsMain):0} ns each); {lockResets / seconds:0} a second on other threads; {locksFrames} frames in {seconds:0} s");
        }
    }
}
