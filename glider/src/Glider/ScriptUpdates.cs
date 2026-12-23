using System;
using System.Runtime.InteropServices;
using Glider.Native;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace Glider
{
    // Takes a script's Update away from Unity.
    //
    // Unity asks each script class once for a method called "Update" and then calls it on every enabled instance, every
    // frame, through a slow general-purpose path. Without the method in its table Unity never registers the instances: a
    // script that rarely has something to do costs nothing, and the fix that took it calls the method itself when there
    // is something to do.
    //
    // Has to happen before the first object with that script is loaded, which Load() of a plugin is.
    internal static unsafe class ScriptUpdates
    {
        // MethodInfo: methodPointer, invoker_method, name, ... (IL2CPP metadata 27, Unity 2020.3)
        private const int NameOffset = 0x10;

        // MonoBehaviour::AddBehaviourCallbacksToManagers, and where it finds things in a MonoBehaviour: the table of the
        // class's methods, and the link that ties an instance to the list of those whose Update is called.
        private const int RvaRegister = 0x8E5E80, TableOffset = 0xF8, TableSize = 15, UpdateLinkOffset = 0x80;

        // Throws if the method can't be taken, so that the fix that needs it is switched off. Classes that inherit the
        // method have tables of their own.
        internal static void Take(Type script, string method, params Type[] derived)
        {
            var klass = Il2CppClassPointerStore.GetNativeClassPointer(script);
            if (klass == IntPtr.Zero) throw new InvalidOperationException($"no IL2CPP class for {script.Name}");
            var info = IL2CPP.il2cpp_class_get_method_from_name(klass, method, 0);
            if (info == IntPtr.Zero) throw new InvalidOperationException($"{script.Name} has no {method}");
            if (IL2CPP.il2cpp_method_get_class(info) != klass) throw new InvalidOperationException($"{script.Name}.{method} is inherited");
            EnginePatch.Function(RvaRegister, 0x40, 0xfd60feca27c6ecec);
            var name = IL2CPP.il2cpp_method_get_name(info);
            var slot = (IntPtr*)(info + NameOffset);
            if (*slot != name) throw new InvalidOperationException("unexpected IL2CPP method layout");

            // For tables that are still to be made: under another name the method isn't found.
            *slot = Marshal.StringToHGlobalAnsi("Glider" + method);
            // The one that exists: Unity makes it when it first sees the script's asset, which is before any plugin is
            // loaded. All instances share it, so one that never wakes up is enough to get at it.
            var host = new GameObject("Glider");
            try
            {
                host.SetActive(false);
                Forget(host, script, info);
                foreach (var d in derived) Forget(host, d, info);
            }
            catch { *slot = name; throw; }
            finally { UnityEngine.Object.Destroy(host); }
        }

        private static void Forget(GameObject host, Type script, IntPtr info)
        {
            var instance = host.AddComponent(Il2CppType.From(script));
            var table = instance == null ? null : *(IntPtr**)(Native(instance.Pointer) + TableOffset);
            if (table == null) throw new InvalidOperationException($"{script.Name}: no method table");
            for (int i = 0; i < TableSize; i++) if (table[i] == info) table[i] = IntPtr.Zero;
        }

        // Whether Unity calls Update on this instance.
        internal static bool Called(IntPtr script) => Engine.Alive(script) && *(IntPtr*)(Native(script) + UpdateLinkOffset) != IntPtr.Zero;

        private static IntPtr Native(IntPtr obj) => *(IntPtr*)(obj + 0x10);
    }
}
