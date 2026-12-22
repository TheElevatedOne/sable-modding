using UnityEngine;

namespace GliderProbe
{
    // Bench (BepInEx/config/gliderprobe.bench): standing still, uncapped; QualitySettings.maxQueuedFrames 1/2/3
    // (how far the CPU may run ahead of the GPU/present) and job worker count, 15 s each.
    internal sealed partial class Probe
    {
        private void PlanBench()
        {
            int q0 = QualitySettings.maxQueuedFrames;
            int w0 = Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount;
            Log($"bench: maxQueuedFrames={q0} jobWorkers={w0} (max {Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerMaximumCount}) cpus={SystemInfo.processorCount}");
            void Q(int q, int workers) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; if (QualitySettings.maxQueuedFrames != q) QualitySettings.maxQueuedFrames = q; if (Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount != workers) Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount = workers; }
            foreach (var (q, w) in new[] { (q0, w0), (1, w0), (2, w0), (3, w0), (q0, w0 / 2), (q0, w0) })
                phases.Add(new Phase { Name = $"bench maxQueuedFrames={q} jobWorkers={w}", Seconds = 15f, Apply = () => Q(q, w) });
        }
    }
}
