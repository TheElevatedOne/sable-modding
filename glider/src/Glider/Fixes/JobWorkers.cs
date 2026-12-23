using System;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;

namespace Glider.Fixes
{
    // Unity starts one job worker thread per logical processor: 15 on a CPU with 16 threads. The game's jobs are many
    // and small (animation, culling, sorting draw calls, particles): with that many workers most wake-ups find
    // nothing left to do, and the workers that share a core with the main or the render thread slow those down.
    //
    // Fix: only as many workers as there are physical cores beside the main thread's, and at most seven. A processor with
    // four threads gets two: there the render thread and the graphics driver need the others (4 % faster than three).
    public sealed class JobWorkers : Optimization
    {
        public override string Category => "Threads";
        public override string Name => "LimitJobWorkers";
        public override string Description =>
            "Use fewer worker threads than Unity would (it starts one per logical processor, most of which only get in the way).";
        public override string Status => $"{JobsUtility.JobWorkerCount} of {JobsUtility.JobWorkerMaximumCount} workers";

        private ConfigEntry<int> count;

        protected override void BindSettings(ConfigFile config)
        {
            count = config.Bind(Category, "JobWorkerCount", 0, "Number of worker threads. 0 = choose by the number of physical cores.");
            count.SettingChanged += (_, __) => { if (Running) Set(Wanted()); };
        }

        protected internal override void Apply(GliderPlugin plugin) { }

        protected override void Switched(bool on) => Set(on ? Wanted() : JobsUtility.JobWorkerMaximumCount);

        private static void Set(int workers)
        {
            workers = Math.Clamp(workers, 1, JobsUtility.JobWorkerMaximumCount);
            if (JobsUtility.JobWorkerCount != workers) JobsUtility.JobWorkerCount = workers;
        }

        private int Wanted()
        {
            if (count.Value > 0) return count.Value;
            int logical = SystemInfo.processorCount, cores = PhysicalCores();
            if (cores <= 0) cores = logical > 8 ? logical / 2 : logical;
            return Math.Min(logical <= 4 ? 2 : 7, cores - 1);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessorInfo { public UIntPtr Mask; public int Relationship; public ulong A, B; }

        [DllImport("kernel32")] private static extern bool GetLogicalProcessorInformation([Out] ProcessorInfo[] buffer, ref uint length);

        private static int PhysicalCores()
        {
            uint length = 0;
            GetLogicalProcessorInformation(null, ref length);
            int size = Marshal.SizeOf<ProcessorInfo>();
            if (length == 0) return 0;
            var info = new ProcessorInfo[length / size];
            if (!GetLogicalProcessorInformation(info, ref length)) return 0;
            int cores = 0;
            foreach (var i in info) if (i.Relationship == 0) cores++;      // RelationProcessorCore
            return cores;
        }
    }
}
