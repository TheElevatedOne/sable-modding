using System;
using System.Diagnostics;
using System.Linq;

namespace GliderProbe
{
    // How much the game's garbage collector has handed out: GC_arrays of the Boehm collector in this GameAssembly.dll,
    // found through il2cpp_gc_get_used_size (heap size at +0, bytes allocated before the last collection at +0x38 and
    // since then at +0x40).
    internal static unsafe class Garbage
    {
        private const int RvaArrays = 0x30D27C0;
        private static byte* arrays;

        internal static long Total
        {
            get
            {
                if (arrays == null)
                    arrays = (byte*)Process.GetCurrentProcess().Modules.Cast<ProcessModule>().First(m => m.ModuleName.Equals("GameAssembly.dll", StringComparison.OrdinalIgnoreCase)).BaseAddress + RvaArrays;
                return *(long*)(arrays + 0x38) + *(long*)(arrays + 0x40);
            }
        }

        internal static long Heap => Total < 0 ? 0 : *(long*)arrays;
    }
}
