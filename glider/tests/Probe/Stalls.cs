using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace GliderProbe
{
    // What a long frame is busy with (GLIDER_PROBE_STALLS=<ms>): a second thread watches how long the frame has been going
    // on. Past the limit it stops the main thread for a moment every few milliseconds and copies where it is and the top of
    // its stack; whatever on that stack points behind a call into one of the game's libraries is written to stalls.txt at
    // the end, for tools/stalls.py to put names to. A profiler sees more, but needs a whole ride recorded to catch a frame
    // that comes once in two rides.
    internal sealed unsafe partial class Probe
    {
        private static readonly int StallMs = int.TryParse(Environment.GetEnvironmentVariable("GLIDER_PROBE_STALLS"), out int ms) ? ms : 0;
        private const int StallStack = 96 * 1024, StallMost = 6000, StallAFrame = 100, StallWords = 120, StallRow = 4 + StallWords;
        private const float StallFrom = 30f;        // seconds of recording before it begins: the first frames are the probe's own
        private const int ContextBytes = 1232, ContextFlags = 0x30, ContextRsp = 0x98, ContextRip = 0xF8;
        private const uint ContextControlInteger = 0x100003;

        private struct StallModule { public ulong From, To; public string Name; }
        private sealed class StallThread { public uint Id; public IntPtr Handle; public ulong Top; public string Name; }
        private const int OthersMost = 6000, OtherWords = 28, OtherRow = 5 + OtherWords, OtherStack = 24 * 1024;
        private static System.Collections.Generic.List<StallThread> stallThreads = new System.Collections.Generic.List<StallThread>();
        private static ulong* otherRows;            // per sample of another thread: clock, frame, thread, where it is, how many, the words
        private static int otherCount;
        private static long threadsListed;

        private static long stallFrame;             // when the frame began, for the watcher
        private static Thread stallWatcher;
        private static volatile bool stallStop;
        private static IntPtr stallMain;
        private static ulong stallTop;              // where the main thread's stack ends
        private static StallModule[] stallModules = Array.Empty<StallModule>();
        private static ulong* stallRows;            // per sample: clock (ticks), ms into the frame, where it is, how many, the words
        private static ulong* stallCopy;
        private static byte* stallContext;
        private static int stallCount, stallInFrame;
        private static long stallLast, stallSince;

        private static delegate* unmanaged<IntPtr, uint> stallSuspend, stallResume;
        private static delegate* unmanaged<IntPtr, void*, int> stallGetContext;

        [DllImport("kernel32")] private static extern IntPtr OpenThread(uint access, int inherit, uint id);
        [DllImport("kernel32")] private static extern uint GetCurrentThreadId();
        [DllImport("kernel32")] private static extern nuint VirtualQuery(void* address, void* info, nuint length);
        [DllImport("kernel32")] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint process);
        [DllImport("kernel32")] private static extern int Thread32First(IntPtr snapshot, void* entry);
        [DllImport("kernel32")] private static extern int Thread32Next(IntPtr snapshot, void* entry);
        [DllImport("kernel32")] private static extern int CloseHandle(IntPtr handle);
        [DllImport("kernel32")] private static extern uint GetCurrentProcessId();
        [DllImport("kernelbase")] private static extern int GetThreadDescription(IntPtr thread, char** name);
        [DllImport("kernel32")] private static extern IntPtr LocalFree(IntPtr memory);

        // Where memory that was reserved in one piece ends, from an address in it.
        private static ulong StallsEnd(ulong at)
        {
            byte* info = stackalloc byte[48];
            ulong reserved = 0, end = 0;
            for (int i = 0; i < 64; i++)
            {
                if (VirtualQuery((void*)at, info, 48) == 0) break;
                ulong start = *(ulong*)info, allocation = *(ulong*)(info + 8), size = *(ulong*)(info + 24);
                if (reserved == 0) reserved = allocation;
                if (allocation != reserved || allocation == 0) break;
                end = start + size;
                at = end;
            }
            return end;
        }

        // The other threads of the game, now and then: which there are, what they are called, where their stacks end.
        private static void StallsListThreads()
        {
            uint me = GetCurrentThreadId(), process = GetCurrentProcessId();
            var known = stallThreads.ToDictionary(k => k.Id);
            var list = new System.Collections.Generic.List<StallThread>();
            var snapshot = CreateToolhelp32Snapshot(4, 0);
            if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1)) return;
            byte* entry = stackalloc byte[28];
            *(uint*)entry = 28;
            for (int more = Thread32First(snapshot, entry); more != 0; more = Thread32Next(snapshot, entry))
            {
                uint id = *(uint*)(entry + 8);
                if (*(uint*)(entry + 12) != process || id == me) continue;
                if (!known.TryGetValue(id, out var thread))
                {
                    var handle = OpenThread(0x0002 | 0x0008 | 0x0040 | 0x0800, 0, id);
                    if (handle == IntPtr.Zero) continue;
                    thread = new StallThread { Id = id, Handle = handle, Name = "" };
                    char* name = null;
                    if (GetThreadDescription(handle, &name) >= 0 && name != null) { thread.Name = new string(name); LocalFree((IntPtr)name); }
                    if (handle == stallMain || stallSuspend(handle) != uint.MaxValue)
                    {
                        byte* context = (byte*)NativeMemory.AlignedAlloc(ContextBytes, 16);
                        new Span<byte>(context, ContextBytes).Clear();
                        *(uint*)(context + ContextFlags) = ContextControlInteger;
                        ulong rsp = stallGetContext(handle, context) != 0 ? *(ulong*)(context + ContextRsp) : 0;
                        stallResume(handle);
                        NativeMemory.AlignedFree(context);
                        if (rsp != 0) thread.Top = StallsEnd(rsp);
                    }
                }
                list.Add(thread);
            }
            CloseHandle(snapshot);
            foreach (var gone in known.Values.Where(k => !list.Contains(k))) CloseHandle(gone.Handle);
            stallThreads = list;
        }

        // On the main thread, when recording begins.
        private void StallsStart()
        {
            if (StallMs <= 0 || stallWatcher != null) return;
            try
            {
                var kernel = NativeLibrary.Load("kernel32");
                stallSuspend = (delegate* unmanaged<IntPtr, uint>)NativeLibrary.GetExport(kernel, "SuspendThread");
                stallResume = (delegate* unmanaged<IntPtr, uint>)NativeLibrary.GetExport(kernel, "ResumeThread");
                stallGetContext = (delegate* unmanaged<IntPtr, void*, int>)NativeLibrary.GetExport(kernel, "GetThreadContext");
                stallMain = OpenThread(0x0002 | 0x0008 | 0x0040, 0, GetCurrentThreadId());      // suspend, get context, query
                if (stallMain == IntPtr.Zero) { Log("stalls: the main thread can't be opened"); return; }
                // The stack ends where the memory that was reserved for it ends.
                byte* here = stackalloc byte[8];
                stallTop = StallsEnd((ulong)here);
                stallRows = (ulong*)NativeMemory.AllocZeroed((nuint)(StallMost * StallRow * 8));
                otherRows = (ulong*)NativeMemory.AllocZeroed((nuint)(OthersMost * OtherRow * 8));
                stallCopy = (ulong*)NativeMemory.Alloc(StallStack);
                stallContext = (byte*)NativeMemory.AlignedAlloc(ContextBytes, 16);
                stallModules = Process.GetCurrentProcess().Modules.Cast<ProcessModule>()
                    .Select(m => new StallModule { From = (ulong)m.BaseAddress, To = (ulong)m.BaseAddress + (ulong)m.ModuleMemorySize, Name = m.ModuleName })
                    .OrderBy(m => m.From).ToArray();
                Volatile.Write(ref stallFrame, Stopwatch.GetTimestamp());
                stallSince = Stopwatch.GetTimestamp() + (long)(StallFrom * Stopwatch.Frequency);
                stallWatcher = new Thread(StallsWatch) { IsBackground = true, Name = "probe stalls", Priority = ThreadPriority.AboveNormal };
                stallWatcher.Start();
                Log($"stalls: watching for frames over {StallMs} ms, {stallModules.Length} libraries, stack up to {stallTop:x}");
            }
            catch (Exception e) { Log("stalls: " + e.Message); }
        }

        private static void StallsWatch()
        {
            long limit = StallMs * Stopwatch.Frequency / 1000;
            // Everything the sampling needs is made ready while the main thread runs: once it is stopped, nothing may be.
            StallsSample(0, 0, true);
            stallResume(stallMain);
            stallGetContext(stallMain, stallContext);
            StallsOther(null, 0, 0, true);
            while (!stallStop)
            {
                Thread.Sleep(2);
                long began = Volatile.Read(ref stallFrame), now = Stopwatch.GetTimestamp();
                if (began == 0 || now - began < limit)
                {
                    if (now - threadsListed > 2 * Stopwatch.Frequency) { try { StallsListThreads(); } catch { } threadsListed = Stopwatch.GetTimestamp(); }
                    continue;
                }
                if (now < stallSince || stallCount >= StallMost) continue;
                if (began != stallLast) { stallLast = began; stallInFrame = 0; }
                if (stallInFrame++ >= StallAFrame) continue;
                StallsSample(now, began, false);
                // And twice in a frame that goes on, what all the others are doing.
                if ((stallInFrame == 8 || stallInFrame == 24) && now - began > 2 * limit)
                    foreach (var other in stallThreads) if (other.Top != 0 && otherCount < OthersMost) StallsOther(other, now, began, false);
            }
        }

        // Nothing in here may wait for anything the main thread could hold: no allocation, no call into the runtime.
        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
        private static void StallsSample(long now, long began, bool dry)
        {
            ulong* row = stallRows + (long)stallCount * StallRow, copy = stallCopy;
            byte* context = stallContext;
            for (int i = 0; i < ContextBytes / 8; i++) ((ulong*)context)[i] = 0;
            *(uint*)(context + ContextFlags) = ContextControlInteger;
            if (dry) return;
            ulong top = stallTop, rip = 0, rsp = 0;
            int words = 0;
            if (stallSuspend(stallMain) == uint.MaxValue) return;
            if (stallGetContext(stallMain, context) != 0)
            {
                rip = *(ulong*)(context + ContextRip); rsp = *(ulong*)(context + ContextRsp) & ~7UL;
                if (rsp != 0 && rsp < top && top - rsp < 16UL << 20)
                {
                    ulong all = (top - rsp) / 8;
                    words = all < StallStack / 8 ? (int)all : StallStack / 8;
                    ulong* from = (ulong*)rsp;
                    for (int i = 0; i < words; i++) copy[i] = from[i];
                }
            }
            stallResume(stallMain);

            // Afterwards: what on the stack is the address behind a call in one of the libraries.
            row[0] = (ulong)now; row[1] = (ulong)began; row[2] = rip;
            int found = 0;
            var modules = stallModules;
            for (int i = 0; i < words && found < StallWords; i++)
            {
                ulong value = copy[i];
                if (value < 0x10000 || !StallsInside(modules, value)) continue;
                byte* code = (byte*)value;
                bool call = code[-5] == 0xE8 || code[-6] == 0xFF && (code[-5] & 0x38) == 0x10 || code[-2] == 0xFF && (code[-1] & 0x38) == 0x10
                            || code[-3] == 0xFF && (code[-2] & 0x38) == 0x10 || code[-7] == 0xFF && (code[-6] & 0x38) == 0x10 || code[-4] == 0xFF && (code[-3] & 0x38) == 0x10;
                if (call) row[4 + found++] = value;
            }
            row[3] = (ulong)found;
            stallCount++;
        }

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
        private static void StallsOther(StallThread thread, long now, long began, bool dry)
        {
            ulong* row = otherRows + (long)otherCount * OtherRow, copy = stallCopy;
            byte* context = stallContext;
            for (int i = 0; i < ContextBytes / 8; i++) ((ulong*)context)[i] = 0;
            *(uint*)(context + ContextFlags) = ContextControlInteger;
            if (dry) return;
            ulong top = thread.Top, rip = 0, rsp = 0;
            IntPtr handle = thread.Handle;
            int words = 0;
            if (stallSuspend(handle) == uint.MaxValue) return;
            if (stallGetContext(handle, context) != 0)
            {
                rip = *(ulong*)(context + ContextRip); rsp = *(ulong*)(context + ContextRsp) & ~7UL;
                if (rsp != 0 && rsp < top && top - rsp < 16UL << 20)
                {
                    ulong all = (top - rsp) / 8;
                    words = all < OtherStack / 8 ? (int)all : OtherStack / 8;
                    ulong* from = (ulong*)rsp;
                    for (int i = 0; i < words; i++) copy[i] = from[i];
                }
            }
            stallResume(handle);
            row[0] = (ulong)now; row[1] = (ulong)began; row[2] = thread.Id; row[3] = rip;
            int found = 0;
            var modules = stallModules;
            for (int i = 0; i < words && found < OtherWords; i++)
            {
                ulong value = copy[i];
                if (value < 0x10000 || !StallsInside(modules, value)) continue;
                byte* code = (byte*)value;
                bool call = code[-5] == 0xE8 || code[-6] == 0xFF && (code[-5] & 0x38) == 0x10 || code[-2] == 0xFF && (code[-1] & 0x38) == 0x10
                            || code[-3] == 0xFF && (code[-2] & 0x38) == 0x10 || code[-7] == 0xFF && (code[-6] & 0x38) == 0x10 || code[-4] == 0xFF && (code[-3] & 0x38) == 0x10;
                if (call) row[5 + found++] = value;
            }
            row[4] = (ulong)found;
            otherCount++;
        }

        private static bool StallsInside(StallModule[] modules, ulong value)
        {
            int low = 0, high = modules.Length - 1;
            while (low <= high)
            {
                int middle = (low + high) / 2;
                if (value < modules[middle].From) high = middle - 1;
                else if (value >= modules[middle].To) low = middle + 1;
                else return value - modules[middle].From >= 0x1000 + 8;         // (not in the header)
            }
            return false;
        }

        private void StallsWrite()
        {
            if (stallWatcher == null) return;
            stallStop = true;
            stallWatcher.Join(200);
            var ci = CultureInfo.InvariantCulture;
            var s = new StringBuilder();
            foreach (var m in stallModules) s.Append("module ").Append(m.From.ToString("x")).Append(' ').Append(m.To.ToString("x")).Append(' ').Append(m.Name).Append('\n');
            double f = 1000.0 / Stopwatch.Frequency;
            for (int i = 0; i < stallCount; i++)
            {
                ulong* row = stallRows + (long)i * StallRow;
                s.Append("sample ").Append(((long)row[0] * f).ToString("0.000", ci)).Append(' ').Append(((long)row[1] * f).ToString("0.000", ci)).Append(' ').Append(row[2].ToString("x"));
                for (int k = 0; k < (int)row[3]; k++) s.Append(' ').Append(row[4 + k].ToString("x"));
                s.Append('\n');
            }
            var names = stallThreads.ToDictionary(k => (ulong)k.Id, k => k.Name);
            foreach (var k in stallThreads) s.Append("thread ").Append(k.Id).Append(' ').Append(k.Name.Replace(' ', '_')).Append('\n');
            for (int i = 0; i < otherCount; i++)
            {
                ulong* row = otherRows + (long)i * OtherRow;
                s.Append("other ").Append(((long)row[0] * f).ToString("0.000", ci)).Append(' ').Append(((long)row[1] * f).ToString("0.000", ci)).Append(' ').Append(row[2]).Append(' ').Append(row[3].ToString("x"));
                for (int k = 0; k < (int)row[4]; k++) s.Append(' ').Append(row[5 + k].ToString("x"));
                s.Append('\n');
            }
            File.WriteAllText(Path.Combine(OutDir, "stalls.txt"), s.ToString());
            Log($"stalls.txt: {stallCount} samples, {otherCount} of {stallThreads.Count} other threads");
        }
    }
}
