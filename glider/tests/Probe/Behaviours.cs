using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace GliderProbe
{
    // Behaviour timing (GLIDER_PROBE_BEHAVIOURS=1): the cost of every script's Update, LateUpdate and FixedUpdate, by
    // class. Unity calls these through the method table entry of each class (MethodInfo.methodPointer); that entry is
    // pointed at one timing function, which costs ~50 ns per call, far less than a Harmony patch per class.
    // Reported every 20 s: calls per frame (= running instances) and time per frame.
    internal sealed unsafe partial class Probe
    {
        private static readonly bool WantBehaviours = Environment.GetEnvironmentVariable("GLIDER_PROBE_BEHAVIOURS") == "1";
        private const int HashSize = 1 << 14;
        private static readonly IntPtr[] hashKey = new IntPtr[HashSize];
        private static readonly int[] hashVal = new int[HashSize];
        private static readonly List<string> timedNames = new List<string>();
        private static IntPtr[] timedOrig = new IntPtr[4096];
        private static readonly long[] timedTicks = new long[4096];
        private static readonly int[] timedCalls = new int[4096];
        private static int timedDepth;
        private bool behavioursOn;
        private float behavioursNext;
        private int behavioursFrames;

        private static int Slot(IntPtr key)
        {
            int i = (int)(((ulong)key >> 4) * 11400714819323198485UL >> 50) & (HashSize - 1);
            while (hashKey[i] != IntPtr.Zero && hashKey[i] != key) i = (i + 1) & (HashSize - 1);
            return i;
        }

        [UnmanagedCallersOnly]
        private static void TimedCall(IntPtr self, IntPtr method)
        {
            int k = hashVal[Slot(method)];
            long t0 = Stopwatch.GetTimestamp();
            ((delegate* unmanaged<IntPtr, IntPtr, void>)timedOrig[k])(self, method);
            timedTicks[k] += Stopwatch.GetTimestamp() - t0;
            timedCalls[k]++;
        }

        private void StartBehaviours()
        {
            behavioursOn = true;
            var hook = (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, void>)&TimedCall;
            var mono = Il2CppClassPointerStore<MonoBehaviour>.NativeClassPtr;
            uint n = 0;
            var asms = IL2CPP.il2cpp_domain_get_assemblies(IL2CPP.il2cpp_domain_get(), ref n);
            for (uint a = 0; a < n; a++)
            {
                var image = IL2CPP.il2cpp_assembly_get_image(asms[a]);
                uint count = IL2CPP.il2cpp_image_get_class_count(image);
                for (uint c = 0; c < count; c++)
                {
                    var klass = IL2CPP.il2cpp_image_get_class(image, c);
                    if (IL2CPP.il2cpp_class_is_generic(klass) || !IL2CPP.il2cpp_class_is_subclass_of(klass, mono, false)) continue;
                    IntPtr iter = IntPtr.Zero, m;
                    while ((m = IL2CPP.il2cpp_class_get_methods(klass, ref iter)) != IntPtr.Zero)
                    {
                        if (IL2CPP.il2cpp_method_get_param_count(m) != 0) continue;
                        string name = Marshal.PtrToStringAnsi(IL2CPP.il2cpp_method_get_name(m));
                        if (name != "Update" && name != "LateUpdate" && name != "FixedUpdate") continue;
                        var code = *(IntPtr*)m;
                        if (code == IntPtr.Zero || timedNames.Count >= 4090) continue;
                        int s = Slot(m);
                        if (hashKey[s] == m) continue;
                        hashVal[s] = timedNames.Count; timedOrig[timedNames.Count] = code; hashKey[s] = m;
                        timedNames.Add(Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_name(klass)) + "." + name);
                        *(IntPtr*)m = hook;
                    }
                }
            }
            Log($"behaviour timing on: {timedNames.Count} methods");
        }

        private void BehavioursUpdate()
        {
            if (!WantBehaviours) return;
            if (!behavioursOn) { StartBehaviours(); behavioursNext = Time.realtimeSinceStartup + 5f; return; }
            behavioursFrames++;
            float now = Time.realtimeSinceStartup;
            if (now < behavioursNext) return;
            behavioursNext = now + 20f;
            double f = 1000.0 / Stopwatch.Frequency / behavioursFrames;
            var order = Enumerable.Range(0, timedNames.Count).Where(i => timedCalls[i] > 0).OrderByDescending(i => timedTicks[i]).ToList();
            Log($"behaviours at t={now:0}: {behavioursFrames} frames, {order.Sum(i => timedTicks[i]) * f:0.000} ms/frame in {order.Sum(i => (long)timedCalls[i]) / (float)behavioursFrames:0} calls/frame");
            foreach (var i in order.Take(45)) Log($"  {timedTicks[i] * f:0.0000} ms  {timedCalls[i] / (float)behavioursFrames,8:0.0} calls  {timedNames[i]}");
            Log("  most calls: " + string.Join(", ", order.OrderByDescending(i => timedCalls[i]).Take(16).Select(i => $"{timedNames[i]} {timedCalls[i] / (float)behavioursFrames:0}")));
            Array.Clear(timedTicks, 0, timedTicks.Length); Array.Clear(timedCalls, 0, timedCalls.Length);
            behavioursFrames = 0;
        }
    }
}
