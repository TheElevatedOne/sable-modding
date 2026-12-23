using System;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using Glider.Native;

namespace Glider.Fixes
{
    // From a hill above a town 4500 renderers are in view, and two thirds of them are smaller than three pixels: the
    // 24 parts of each of the 56 birds above another town 1.5 km away, pots, ropes, pebbles. The game leaves them out only
    // where a designer thought of it, and each costs its place in every pass of the frame, seen or not.
    //
    // Fix: at the end of every culling job Unity asks an optional filter which renderers to leave out, and the game sets
    // none. This puts one there (native/tiny.c) that drops meshes whose box measures less than `TinyPixels` from corner to
    // corner, in the picture and among the things that cast shadows into it. It goes by the camera of that very frame, so
    // nothing is late when the camera cuts or zooms. What is dropped is out of view for the engine: its animation rests.
    public sealed unsafe class TinyThings : Optimization
    {
        public override string Category => "Rendering";
        public override string Name => "SkipTinyThings";
        public override string Description => "Don't draw things that are smaller than a pixel or two on the screen, like birds a kilometre away.";
        public override string Status => $"{PerFrame()} left out per frame";

        // ScriptableRenderContext::SetCullingPostprocessing, and the two places that call the filter: the end of the
        // job that culls for a camera and of the one that culls for its shadows.
        private const int RvaSetFilter = 0x73A680, RvaCameraJob = 0x5D7F14, RvaShadowJob = 0x5D8B68;

        private ConfigEntry<float> pixels;
        private IntPtr shared;              // what tiny.c reads and writes: float strength, uint dropped
        private uint droppedBefore;
        private int frameBefore, perFrame;

        protected override void BindSettings(ConfigFile config)
        {
            pixels = config.Bind(Category, "TinyPixels", 3f, "Things that measure fewer pixels than this from corner to corner aren't drawn. Up to 3 can't be seen; from about 6 on, far details come and go.");
        }

        protected internal override void Apply(GliderPlugin plugin)
        {
            var setter = EnginePatch.Function(RvaSetFilter, 0x1D, 0x24017d1e0cb0639a);
            EnginePatch.Function(RvaCameraJob, 0x23, 0xd52a2ee9d8c47815);
            EnginePatch.Function(RvaShadowJob, 0x27, 0x85901eb700f947b2);
            shared = EnginePatch.Reserve(8);
            var code = EnginePatch.Reserve(TinyCode.Code.Length);
            Marshal.Copy(TinyCode.Code, 0, code, TinyCode.Code.Length);
            *(IntPtr*)(code + TinyCode.Shared) = shared;
            EnginePatch.Seal(code, TinyCode.Code.Length);
            EnginePatch.Redirect(setter, code + TinyCode.SetFilter);
            GliderDriver.OnUpdate(this, () => Strength(pixels.Value));
        }

        protected override void Switched(bool on) => Strength(on ? pixels.Value : 0f);

        private void Strength(float smallest) => *(float*)shared = smallest > 0f ? 1f / (smallest * smallest) : 0f;

        private int PerFrame()
        {
            if (shared == IntPtr.Zero) return 0;
            uint dropped = *(uint*)(shared + 4);
            int frame = Engine.Frame, frames = frame - frameBefore;
            if (frames <= 0) return perFrame;
            perFrame = (int)((dropped - droppedBefore) / (uint)frames);
            droppedBefore = dropped; frameBefore = frame;
            return perFrame;
        }
    }
}
