using System;
using System.Runtime.InteropServices;

namespace Glider.Native
{
    // Tells which animators were switched on, which rigidbodies came into the world and which particle effects started, as
    // it happens. Without it a fix has to search the whole world for new ones every now and then, which takes milliseconds
    // and finds them late.
    internal static unsafe class Arrivals
    {
        private const int RvaAnimatorAdded = 0xE1250, RvaBodyAwake = 0x873200, RvaEffectAdded = 0x1B8EE0, RvaEffectPlay = 0x1C18C0;
        private const int RingItems = 8192, RingSize = 8 + RingItems * 4;

        internal static readonly Kind Animators = new Kind(), Bodies = new Kind(), Effects = new Kind();

        // Effects that started empty although they are set to start as if they had been running (see SpreadWarmUp).
        internal static readonly Kind Cold = new Kind();

        private static int* spread;

        // While this is on, effects of that kind start empty and are noted in Cold: whoever switches it on has to get them
        // to where the engine would have put them.
        internal static bool SpreadWarmUp
        {
            get => spread != null && *spread == 1;
            set { if (spread != null) *spread = value ? 1 : 0; }
        }

        internal sealed class Kind
        {
            internal IntPtr Ring;
            private uint read;

            internal bool Available => Ring != IntPtr.Zero;

            // The next one's script object. False when there is none left; `lost` if more came than could be noted.
            internal bool Next(out IntPtr obj, out bool lost)
            {
                obj = IntPtr.Zero; lost = false;
                if (Ring == IntPtr.Zero) return false;
                uint count = *(uint*)Ring;
                if (count - read > RingItems) { lost = true; read = count; return false; }
                if (count == read) return false;
                obj = Engine.Find(((int*)(Ring + 8))[read++ % RingItems]);
                return true;
            }
        }

        private static bool tried;

        // False if the engine is not the one this was written for.
        internal static bool Install()
        {
            if (tried) return Animators.Available;
            tried = true;
            IntPtr animator, body, effect;
            try
            {
                animator = EnginePatch.Function(RvaAnimatorAdded, 0x98, 0xc30d43f7a3ee4e57);
                body = EnginePatch.Function(RvaBodyAwake, 0x40, 0xaa51939aee3700d8);
                effect = EnginePatch.Function(RvaEffectAdded, 0xB8, 0x642776a33b39182);
            }
            catch (InvalidOperationException e) { GliderPlugin.Instance.Log.LogWarning("New objects are searched for instead: " + e.Message); return false; }
            var play = IntPtr.Zero;
            try { play = EnginePatch.Function(RvaEffectPlay, 0x130, 0x4aa5db2366d04556); }
            catch (InvalidOperationException e) { GliderPlugin.Instance.Log.LogWarning("Effects warm up the engine's way: " + e.Message); }

            int entries = (ArrivalsCode.Code.Length + 15) & ~15, size = entries + 4 * EnginePatch.EntrySize;
            var code = EnginePatch.Reserve(size);
            Marshal.Copy(ArrivalsCode.Code, 0, code, ArrivalsCode.Code.Length);
            var rings = EnginePatch.Reserve(4 * RingSize);
            // Whole instructions, none of which depends on where it is.
            EnginePatch.WriteEntry(code + entries, animator, 13);
            EnginePatch.WriteEntry(code + entries + EnginePatch.EntrySize, body, 14);
            EnginePatch.WriteEntry(code + entries + 2 * EnginePatch.EntrySize, effect, 13);
            *(IntPtr*)(code + ArrivalsCode.Animators) = rings;
            *(IntPtr*)(code + ArrivalsCode.Bodies) = rings + RingSize;
            *(IntPtr*)(code + ArrivalsCode.Effects) = rings + 2 * RingSize;
            *(IntPtr*)(code + ArrivalsCode.AnimatorInEngine) = code + entries;
            *(IntPtr*)(code + ArrivalsCode.BodyInEngine) = code + entries + EnginePatch.EntrySize;
            *(IntPtr*)(code + ArrivalsCode.EffectInEngine) = code + entries + 2 * EnginePatch.EntrySize;
            if (play != IntPtr.Zero)
            {
                // (The switch is the one thing that changes afterwards: it gets memory that stays writable.)
                spread = (int*)EnginePatch.Reserve(sizeof(int));
                *(IntPtr*)(code + ArrivalsCode.Spread) = (IntPtr)spread;
                EnginePatch.WriteEntry(code + entries + 3 * EnginePatch.EntrySize, play, 13);
                *(IntPtr*)(code + ArrivalsCode.Cold) = rings + 3 * RingSize;
                *(IntPtr*)(code + ArrivalsCode.PlayInEngine) = code + entries + 3 * EnginePatch.EntrySize;
            }
            EnginePatch.Seal(code, size);
            EnginePatch.Redirect(animator, code + ArrivalsCode.AnimatorAdded);
            EnginePatch.Redirect(body, code + ArrivalsCode.BodyAwake);
            EnginePatch.Redirect(effect, code + ArrivalsCode.EffectAdded);
            Animators.Ring = rings;
            Bodies.Ring = rings + RingSize;
            Effects.Ring = rings + 2 * RingSize;
            if (play != IntPtr.Zero)
            {
                EnginePatch.Redirect(play, code + ArrivalsCode.EffectPlay);
                Cold.Ring = rings + 3 * RingSize;
            }
            return true;
        }
    }
}
