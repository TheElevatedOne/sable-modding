using System;
using System.Runtime.InteropServices;

namespace Glider.Native
{
    // Replaces functions of UnityPlayer.dll with machine code of Glider's own. Every function is checked against the
    // exact bytes it was written for first, so that another version of the engine is left alone.
    internal static unsafe class EnginePatch
    {
        private const int JumpSize = 12;
        private const uint CommitReserve = 0x3000, ReadWrite = 0x04, ExecuteRead = 0x20, ExecuteReadWrite = 0x40;

        [DllImport("kernel32")] private static extern IntPtr GetModuleHandleW([MarshalAs(UnmanagedType.LPWStr)] string name);
        [DllImport("kernel32")] private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protect);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint protect, out uint old);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        // Address of an engine function, or an exception if its code is not what it should be (FNV-1a hash).
        internal static IntPtr Function(int rva, int size, ulong hash) => Module("UnityPlayer.dll", rva, size, hash) + rva;

        // Where a DLL is, or an exception if the code at `rva` in it is not what it should be.
        internal static IntPtr Module(string name, int rva, int size, ulong hash)
        {
            var module = GetModuleHandleW(name);
            if (module == IntPtr.Zero) throw new InvalidOperationException(name + " not found");
            var at = module + rva;
            ulong h = 0xcbf29ce484222325;
            for (int i = 0; i < size; i++) h = (h ^ ((byte*)at)[i]) * 0x100000001b3;
            if (h != hash) throw new InvalidOperationException($"unknown code at 0x{rva:X} of {name}");
            return module;
        }

        // Memory for code: write into it, then Seal it.
        internal static IntPtr Reserve(int size)
        {
            var at = VirtualAlloc(IntPtr.Zero, (UIntPtr)(uint)size, CommitReserve, ReadWrite);
            return at != IntPtr.Zero ? at : throw new OutOfMemoryException("no memory for code");
        }

        internal static void Seal(IntPtr at, int size)
        {
            if (!VirtualProtect(at, (UIntPtr)(uint)size, ExecuteRead, out _)) throw new InvalidOperationException("VirtualProtect failed");
            FlushInstructionCache(GetCurrentProcess(), at, (UIntPtr)(uint)size);
        }

        // jmp [rip+0] followed by the target: 14 bytes that change no register.
        internal static void WriteJump(IntPtr at, IntPtr to)
        {
            *(ushort*)at = 0x25FF;
            *(uint*)(at + 2) = 0;
            *(IntPtr*)(at + 6) = to;
        }

        // Sends every call of a function elsewhere. Returns the bytes that were there, for Restore.
        internal static byte[] Redirect(IntPtr function, IntPtr to)
        {
            var before = new byte[JumpSize];
            Marshal.Copy(function, before, 0, JumpSize);
            // mov rax, target; jmp rax. (No function expects anything in rax.)
            Write(function, () =>
            {
                *(ushort*)function = 0xB848;
                *(IntPtr*)(function + 2) = to;
                *(ushort*)(function + 10) = 0xE0FF;
            });
            return before;
        }

        internal static void Restore(IntPtr function, byte[] before) => Write(function, () => Marshal.Copy(before, 0, function, JumpSize));

        private static void Write(IntPtr at, Action write)
        {
            if (!VirtualProtect(at, (UIntPtr)JumpSize, ExecuteReadWrite, out uint old)) throw new InvalidOperationException("VirtualProtect failed");
            write();
            VirtualProtect(at, (UIntPtr)JumpSize, old, out _);
            FlushInstructionCache(GetCurrentProcess(), at, (UIntPtr)JumpSize);
        }

        // A copy of a function's first instructions (`size` bytes, position-independent) that carries on in the
        // function itself: the way to call it once it is redirected.
        internal const int EntrySize = 0x40;
        internal static void WriteEntry(IntPtr at, IntPtr function, int size)
        {
            Buffer.MemoryCopy((void*)function, (void*)at, EntrySize, size);
            WriteJump(at + size, function + size);
        }
    }
}
