using System;
using System.IO;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;

namespace GliderProbe
{
    // Type dump (GLIDER_PROBE_TYPES=1), input for tools/decompile.sh: every class with its parent and field offsets
    // (gameassembly.types) and every method with its signature (gameassembly.methods).
    internal sealed unsafe partial class Probe
    {
        private static readonly bool WantTypes = Environment.GetEnvironmentVariable("GLIDER_PROBE_TYPES") == "1";
        private bool typesDone;

        private static string S(IntPtr p) => Marshal.PtrToStringAnsi(p) ?? "";

        private static string ClassName(IntPtr klass)
        {
            if (klass == IntPtr.Zero) return "";
            var decl = IL2CPP.il2cpp_class_get_declaring_type(klass);
            string name = S(IL2CPP.il2cpp_class_get_name(klass));
            if (decl != IntPtr.Zero) return ClassName(decl) + "." + name;
            string ns = S(IL2CPP.il2cpp_class_get_namespace(klass));
            return ns.Length > 0 ? ns + "." + name : name;
        }

        private void DumpTypes()
        {
            var ga = NativeLibrary.Load("GameAssembly.dll");
            using var types = new StreamWriter(Path.Combine(OutDir, "gameassembly.types"));
            using var methods = new StreamWriter(Path.Combine(OutDir, "gameassembly.methods"));
            uint n = 0; int nc = 0, nm = 0;
            var asms = IL2CPP.il2cpp_domain_get_assemblies(IL2CPP.il2cpp_domain_get(), ref n);
            for (uint a = 0; a < n; a++)
            {
                var image = IL2CPP.il2cpp_assembly_get_image(asms[a]);
                uint count = IL2CPP.il2cpp_image_get_class_count(image);
                for (uint c = 0; c < count; c++)
                {
                    var klass = IL2CPP.il2cpp_image_get_class(image, c);
                    string cname = ClassName(klass);
                    types.WriteLine($"C {cname}|{ClassName(IL2CPP.il2cpp_class_get_parent(klass))}|{(IL2CPP.il2cpp_class_is_valuetype(klass) ? "V" : "R")}{IL2CPP.il2cpp_class_instance_size(klass):x}|{S(IL2CPP.il2cpp_image_get_name(image))}");
                    nc++;
                    IntPtr iter = IntPtr.Zero, f;
                    while ((f = IL2CPP.il2cpp_class_get_fields(klass, ref iter)) != IntPtr.Zero)
                        types.WriteLine($"F {IL2CPP.il2cpp_field_get_offset(f):x}|{((IL2CPP.il2cpp_field_get_flags(f) & 0x10) != 0 ? "S" : "I")}|{S(IL2CPP.il2cpp_type_get_name(IL2CPP.il2cpp_field_get_type(f)))}|{S(IL2CPP.il2cpp_field_get_name(f))}");
                    iter = IntPtr.Zero;
                    IntPtr m;
                    while ((m = IL2CPP.il2cpp_class_get_methods(klass, ref iter)) != IntPtr.Zero)
                    {
                        var code = *(IntPtr*)m;
                        if (code == IntPtr.Zero) continue;
                        long rva = (long)code - (long)ga;
                        if (rva <= 0 || rva > 0x10000000) continue;
                        uint impl = 0, flags = IL2CPP.il2cpp_method_get_flags(m, ref impl);
                        var args = new System.Text.StringBuilder();
                        uint pc = IL2CPP.il2cpp_method_get_param_count(m);
                        for (uint i = 0; i < pc; i++)
                            args.Append(i > 0 ? ";" : "").Append(S(IL2CPP.il2cpp_type_get_name(IL2CPP.il2cpp_method_get_param(m, i)))).Append(' ').Append(S(IL2CPP.il2cpp_method_get_param_name(m, i)));
                        methods.WriteLine($"{rva:x}|{cname}|{S(IL2CPP.il2cpp_method_get_name(m))}|{((flags & 0x10) != 0 ? "S" : "I")}|{S(IL2CPP.il2cpp_type_get_name(IL2CPP.il2cpp_method_get_return_type(m)))}|{args}");
                        nm++;
                    }
                }
            }
            Log($"types: {nc} classes, {nm} methods");
        }
    }
}
