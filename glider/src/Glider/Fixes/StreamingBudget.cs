using BepInEx.Configuration;
using UnityEngine;

namespace Glider.Fixes
{
    // The game streams terrain and pooled prefabs in small work items (WorkerPromise). After each item it keeps
    // going while the time since the frame started is below 70-90% of FrameTimer's *average frame time*. That
    // average includes the streaming itself: streaming makes frames longer, the average grows, the budget grows,
    // frames grow further. While anything streams, the game fills most of every frame with it, whatever the
    // hardware - which is why faster PCs don't run it much better.
    //
    // Fix: right before coroutines run each frame, clamp FrameTimer's average to a fixed frame time (the display's
    // refresh interval by default). Streaming still makes progress every frame (at least one item), but can no
    // longer stretch frames beyond that.
    public sealed class StreamingBudget : Optimization
    {
        public override string Category => "Streaming";
        public override string Name => "FixStreamingBudget";
        public override string Description =>
            "Stop terrain/prefab streaming from using a budget based on the (inflated) average frame time, which makes it eat most of every frame while moving.";

        private ConfigEntry<float> frameTimeMs;

        // Lets test tools switch the fix off and on at runtime.
        public static bool Active = true;

        protected override void BindSettings(ConfigFile config)
        {
            frameTimeMs = config.Bind(Category, "StreamingFrameTimeMs", 0f,
                "Frame time (ms) streaming may fill up to (it stops at 70-90% of this, counted from the frame start). " +
                "0 = the display refresh interval (6.9 ms at 144 Hz, 16.7 ms at 60 Hz). Higher = faster streaming, more stutter.");
        }

        private float LimitSeconds
        {
            get
            {
                if (frameTimeMs.Value > 0f) return frameTimeMs.Value / 1000f;
                int hz = Screen.currentResolution.refreshRate;
                return 1f / (hz > 0 ? hz : 60);
            }
        }

        protected internal override void Apply(GliderPlugin plugin)
        {
            GliderDriver.OnUpdate(Clamp);
        }

        private void Clamp()
        {
            if (!Active) return;
            var timer = FrameTimer.instance;
            if (timer == null) return;
            float limit = LimitSeconds;
            if (timer.averageDelta > limit) timer.averageDelta = limit;
        }
    }
}
