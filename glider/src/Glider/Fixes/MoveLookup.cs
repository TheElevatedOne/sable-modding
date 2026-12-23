using System;
using System.Runtime.InteropServices;
using Glider.Native;

namespace Glider.Fixes
{
    // Several times a frame the engine asks which objects have moved: for the renderers, the colliders, the particles.
    // It keeps the answer as bits, one word per object, and collects them by walking the chain of all objects under the
    // same root, even if only one of them moved. The scenes of Sable have thousands of objects under one root, and
    // something always moves in them: that walk took 6 % of the main thread.
    //
    // The replacement (native/hierarchy.c) reports the same objects but looks through the words directly, eight at a
    // time. For that the words of unused places have to be zero, which the engine doesn't see to: the functions that
    // create a root and free places do now.
    public sealed unsafe class MoveLookup : Optimization
    {
        public override string Category => "Systems";
        public override string Name => "FastMovedObjectLookup";
        public override string Description => "Find out which objects moved with a faster routine in place of the engine's.";
        public override string Status => state;

        private const int RvaCollect = 0x806F40, RvaFree = 0x812AB0, RvaCreate = 0x8121A0;
        private const int CreateEntry = 15;      // bytes: the first three instructions

        private string state = "";
        private IntPtr collect, replacement;
        private byte[] engineCollect;

        protected internal override void Apply(GliderPlugin plugin)
        {
            collect = EnginePatch.Function(RvaCollect, 0x1EF, 0x67cbf9dafd94f0d7);
            var free = EnginePatch.Function(RvaFree, 0x21, 0xbcb19f5e84b6d6f2);
            var create = EnginePatch.Function(RvaCreate, 0x2D, 0x7cf6faa98a99aff8);

            int entry = (HierarchyCode.Code.Length + 15) & ~15, size = entry + EnginePatch.EntrySize;
            var code = EnginePatch.Reserve(size);
            Marshal.Copy(HierarchyCode.Code, 0, code, HierarchyCode.Code.Length);
            EnginePatch.WriteEntry(code + entry, create, CreateEntry);
            *(IntPtr*)(code + HierarchyCode.CreateInEngine) = code + entry;
            EnginePatch.Seal(code, size);
            replacement = code + HierarchyCode.CollectMoved;

            // These two stay for good: they only keep unused places clean.
            EnginePatch.Redirect(free, code + HierarchyCode.FreeSlots);
            EnginePatch.Redirect(create, code + HierarchyCode.CreateHierarchy);
            Switched(true);
        }

        protected override void Switched(bool on)
        {
            if (replacement == IntPtr.Zero) return;
            if (on && engineCollect == null) engineCollect = EnginePatch.Redirect(collect, replacement);
            else if (!on && engineCollect != null) { EnginePatch.Restore(collect, engineCollect); engineCollect = null; }
            state = on ? "in place" : "engine's own";
        }
    }
}
