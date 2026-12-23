using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace Glider.Fixes
{
    // Characters that the game's occlusion culling has hidden compare the bounds of all their renderers with their own
    // every tenth frame, to show the parts that stick out. Reading the bounds of a skinned mesh computes the pose of all
    // its bones there and then, on the main thread, and the higher the frame rate, the more often it happens (5% of the
    // main thread at 170 fps).
    //
    // Fix: six times a second, as at 60 fps, and less often while their animation rests (SleepInvisibleAnimators): then
    // nothing sticks out that didn't before. The game decides by (frame + offset of this character) % 10, so the offset is
    // pushed on by one whenever its turn comes too early.
    public sealed unsafe class NpcChecks : Optimization
    {
        public override string Category => "Rendering";
        public override string Name => "LimitNpcVisibilityChecks";
        public override string Description =>
            "Check the outline of hidden characters six times a second instead of every tenth frame.";
        public override string Status => $"{npcs.Count} characters";

        private const float Interval = 10f / 60f, RestingInterval = 1.5f;

        private sealed class Npc
        {
            public NpcController Controller;
            public int* Offset;
            public float Last;
            public Animator Animator;
        }

        private readonly List<Npc> npcs = new List<Npc>();
        private static NpcChecks instance;
        private static int field;
        private int added;

        protected internal override void Apply(GliderPlugin plugin)
        {
            instance = this;
            field = (int)IL2CPP.il2cpp_field_get_offset(IL2CPP.GetIl2CppField(Il2CppClassPointerStore<NpcController>.NativeClassPtr, nameof(NpcController.frameRandomOffset)));
            if (field < 0x10) throw new MissingFieldException(nameof(NpcController.frameRandomOffset));
            var harmony = new Harmony(GliderPlugin.Guid + ".npc");
            harmony.Patch(AccessTools.Method(typeof(NpcController), nameof(NpcController.OnEnable)), postfix: new HarmonyMethod(typeof(NpcChecks), nameof(Enabled_)));
            harmony.Patch(AccessTools.Method(typeof(NpcController), nameof(NpcController.OnDisable)), postfix: new HarmonyMethod(typeof(NpcChecks), nameof(Disabled_)));
            foreach (var n in UnityEngine.Object.FindObjectsOfType<NpcController>()) Add(n);
            GliderDriver.OnUpdate(this, Tick);
        }

        private static void Enabled_(NpcController __instance) => instance.Add(__instance);
        private static void Disabled_(NpcController __instance)
        {
            for (int i = instance.npcs.Count - 1; i >= 0; i--)
                if (instance.npcs[i].Controller.Pointer == __instance.Pointer) instance.npcs.RemoveAt(i);
        }

        private void Add(NpcController npc)
        {
            foreach (var n in npcs) if (n.Controller.Pointer == npc.Pointer) return;
            // The first check at another moment for each, so that they stay spread over the frames.
            float ago = Interval * (++added * 0.618f % 1f);
            npcs.Add(new Npc { Controller = npc, Offset = (int*)(npc.Pointer + field), Last = Engine.Now - ago });
        }

        private static bool Rests(Npc n)
        {
            n.Animator ??= n.Controller.Animator;
            return n.Animator is not null && Engine.Alive(n.Animator.Pointer) && !Engine.BehaviourEnabled(n.Animator.Pointer);
        }

        private void Tick()
        {
            int frame = Engine.Frame;
            float now = Engine.Now;
            foreach (var n in npcs)
            {
                if ((frame + *n.Offset) % 10 != 0) continue;
                if (now - n.Last < Interval || (now - n.Last < RestingInterval && Rests(n))) (*n.Offset)--;
                else n.Last = now;
            }
        }
    }
}
