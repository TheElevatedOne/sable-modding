using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;

namespace GliderProbe
{
    // Writes gliderprobe/gameassembly.sym ("rva Namespace.Class::Method" for every IL2CPP method with code) and
    // the module bases of GameAssembly/UnityPlayer, so perf samples of the Wine process can be named.
    internal sealed partial class Probe
    {
        private unsafe void DumpSymbols()
        {
            var ga = NativeLibrary.Load("GameAssembly.dll");
            var up = NativeLibrary.Load("UnityPlayer.dll");
            Log($"modules: GameAssembly 0x{(long)ga:X} UnityPlayer 0x{(long)up:X}");
            try { foreach (System.Diagnostics.ProcessModule m in System.Diagnostics.Process.GetCurrentProcess().Modules) Log($"module {m.ModuleName} 0x{(long)m.BaseAddress:X} 0x{m.ModuleMemorySize:X}"); } catch (Exception e) { Log("module list failed: " + e.Message); }
            var lines = new List<(long, string)>();
            uint n = 0;
            var asms = IL2CPP.il2cpp_domain_get_assemblies(IL2CPP.il2cpp_domain_get(), ref n);
            for (uint a = 0; a < n; a++)
            {
                var image = IL2CPP.il2cpp_assembly_get_image(asms[a]);
                uint count = IL2CPP.il2cpp_image_get_class_count(image);
                for (uint c = 0; c < count; c++)
                {
                    var klass = IL2CPP.il2cpp_image_get_class(image, c);
                    string cname = Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_namespace(klass)) + "." + Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_name(klass));
                    var decl = IL2CPP.il2cpp_class_get_declaring_type(klass);
                    if (decl != IntPtr.Zero) cname = Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_name(decl)) + "/" + cname.TrimStart('.');
                    IntPtr iter = IntPtr.Zero, m;
                    while ((m = IL2CPP.il2cpp_class_get_methods(klass, ref iter)) != IntPtr.Zero)
                    {
                        var code = *(IntPtr*)m;
                        if (code == IntPtr.Zero) continue;
                        long rva = (long)code - (long)ga;
                        if (rva <= 0 || rva > 0x10000000) continue;
                        lines.Add((rva, cname + "::" + Marshal.PtrToStringAnsi(IL2CPP.il2cpp_method_get_name(m))));
                    }
                }
            }
            lines.Sort((x, y) => x.Item1.CompareTo(y.Item1));
            using var w = new StreamWriter(Path.Combine(OutDir, "gameassembly.sym"));
            foreach (var (rva, name) in lines) w.WriteLine($"{rva:x} {name}");
            Log($"symbols: {lines.Count} GameAssembly methods");
        }
    }
}
