using System;
using System.Collections.Generic;
using GPUInstancer;
using HarmonyLib;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace Glider.Fixes
{
    // Rocks, plants and grass are drawn by GPU Instancer. For every kind of thing it runs a handful of compute shaders
    // and queues several draws per frame, which decide on the graphics card which instances can be seen: around a
    // hundred kinds, most of them with not one instance on screen or even within their drawing distance.
    //
    // This keeps rough groups of each kind's instances, and leaves a kind out for a frame when no group can be seen
    // or throw a shadow into view. What is drawn stays exactly the same: the test is wider than the one on the GPU.
    public sealed unsafe class InstancerSkip : Optimization
    {
        public override string Category => "Rendering";
        public override string Name => "SkipUnseenInstances";
        public override string Description => "Skip the graphics work for kinds of rocks and plants of which none can be seen.";
        public override string Status => $"{skipped} of {used} kinds skipped";

        private const float GroupSize = 64f;            // m
        private const float Slack = 5f;                 // m that things may move between two looks
        private const int InstancesPerFrame = 1500;     // looked at again per frame, a few looks per second for all

        private sealed class Kind
        {
            public GPUInstancerRuntimeData Data;
            public IntPtr Ptr;
            public int Count = -1;                      // when the groups were made
            public IntPtr Array;
            public readonly List<Vector4> Groups = new List<Vector4>();     // centre and radius
            public float Reach, ShadowReach;
            public bool Fades;
            public int LastSeen, Parked;
        }

        private static InstancerSkip instance;
        private static int offsetCount, offsetArray;

        private sealed class Manager
        {
            public List<Kind> Kinds;
            public float ListAt, Widest;                // when to look at the list again, and the largest margin in it
        }

        private readonly Dictionary<IntPtr, Manager> managers = new Dictionary<IntPtr, Manager>();
        private readonly Dictionary<(int, int, int), Vector4> groups = new Dictionary<(int, int, int), Vector4>();
        private readonly List<Kind> parked = new List<Kind>();
        private readonly Vector4[] planes = new Vector4[4];
        private int next, skipped, used;
        private int errors;

        protected internal override void Apply(GliderPlugin plugin)
        {
            instance = this;
            offsetCount = Offset("instanceCount");
            offsetArray = Offset("instanceDataArray");
            var update = AccessTools.Method(typeof(GPUInstancerManager), nameof(GPUInstancerManager.LateUpdate));
            plugin.Harmony.Patch(update, new HarmonyMethod(typeof(InstancerSkip), nameof(Before)), new HarmonyMethod(typeof(InstancerSkip), nameof(After)));
        }

        private static int Offset(string field) =>
            (int)IL2CPP.il2cpp_field_get_offset(IL2CPP.GetIl2CppField(Il2CppClassPointerStore<GPUInstancerRuntimeData>.NativeClassPtr, field));

        protected override void Switched(bool on) { managers.Clear(); skipped = used = 0; }

        // The manager leaves out kinds without instances, so for the time of its update the unseen ones have none.
        private static void Before(GPUInstancerManager __instance)
        {
            var self = instance;
            if (self == null || !self.Running) return;
            try
            {
                self.Unpark();          // (only if the last update threw)
                self.Park(__instance);
            }
            catch (Exception e) { self.Unpark(); if (++self.errors >= 3) self.Fail(e); }
        }

        private static void After() => instance?.Unpark();

        private void Unpark()
        {
            foreach (var k in parked) *(int*)(k.Ptr + offsetCount) = k.Parked;
            parked.Clear();
        }

        private void Park(GPUInstancerManager manager)
        {
            var cam = manager.cameraData?.mainCamera;
            if (cam == null || manager.runtimeDataList == null) return;
            if (!managers.TryGetValue(manager.Pointer, out var m) || m.Kinds.Count != Engine.Count(manager.runtimeDataList.Pointer) || Engine.Now >= m.ListAt) m = List(manager);
            var kinds = m.Kinds;
            Refresh(kinds);
            Planes(cam, m.Widest);
            var eye = cam.transform.position;
            skipped = used = 0;
            foreach (var k in kinds)
            {
                int count = *(int*)(k.Ptr + offsetCount);
                if (count <= 0) continue;
                used++;
                if (count != k.Count || *(IntPtr*)(k.Ptr + offsetArray) != k.Array || Needed(k, eye)) continue;
                k.Parked = count;
                parked.Add(k);
                *(int*)(k.Ptr + offsetCount) = 0;
                skipped++;
            }
        }

        // The kinds of a manager, once a second: they hardly ever change.
        private Manager List(GPUInstancerManager manager)
        {
            managers.TryGetValue(manager.Pointer, out var old);
            var kinds = new List<Kind>();
            float widest = 0f;
            float shadows = Math.Max(QualitySettings.shadowDistance, MiddenRenderPipelineCulling.Instance?.shadowDrawDistance ?? 0f);
            for (int i = 0; i < manager.runtimeDataList.Count; i++)
            {
                var data = manager.runtimeDataList[i];
                var proto = data?.prototype;
                if (proto == null) continue;
                var k = old?.Kinds.Find(x => x.Ptr == data.Pointer) ?? new Kind { Data = data, Ptr = data.Pointer };
                k.Reach = proto.maxDistance;
                // Unseen things can throw shadows into view, and near ones may be exempt from being left out.
                k.ShadowReach = Math.Max(proto.minCullingDistance, !proto.isShadowCasting ? 0f : proto.useCustomShadowDistance ? Math.Max(proto.shadowDistance, shadows) : shadows);
                k.Fades = proto.isLODCrossFade || !proto.isFrustumCulling;
                widest = Math.Max(widest, proto.frustumOffset);
                kinds.Add(k);
            }
            return managers[manager.Pointer] = new Manager { Kinds = kinds, ListAt = Engine.Now + 1f, Widest = widest };
        }

        // Looks at the instances of the next kinds again: a few looks per second for each.
        private void Refresh(List<Kind> kinds)
        {
            int left = InstancesPerFrame;
            for (int i = 0; i < kinds.Count && left > 0; i++)
            {
                if (++next >= kinds.Count) next = 0;
                var k = kinds[next];
                int count = *(int*)(k.Ptr + offsetCount);
                var array = *(IntPtr*)(k.Ptr + offsetArray);
                left -= count + 10;
                k.Count = count; k.Array = array;
                k.Groups.Clear();
                if (count <= 0 || array == IntPtr.Zero) { k.Count = -1; continue; }
                Group(k, (Matrix4x4*)(array + 4 * IntPtr.Size), Math.Min(count, (int)*(long*)(array + 3 * IntPtr.Size)));
            }
        }

        private void Group(Kind k, Matrix4x4* m, int count)
        {
            groups.Clear();
            var bounds = k.Data.instanceBounds;
            float size = Calc.Length(bounds.m_Extents) + Calc.Length(bounds.m_Center);
            for (int i = 0; i < count; i++, m++)
            {
                float s = Math.Max(m->m00 * m->m00 + m->m10 * m->m10 + m->m20 * m->m20, Math.Max(m->m01 * m->m01 + m->m11 * m->m11 + m->m21 * m->m21, m->m02 * m->m02 + m->m12 * m->m12 + m->m22 * m->m22));
                if (!(s > 0f)) continue;       // removed
                var at = ((int)MathF.Floor(m->m03 / GroupSize), (int)MathF.Floor(m->m13 / GroupSize), (int)MathF.Floor(m->m23 / GroupSize));
                float x = (at.Item1 + 0.5f) * GroupSize, y = (at.Item2 + 0.5f) * GroupSize, z = (at.Item3 + 0.5f) * GroupSize;
                float dx = m->m03 - x, dy = m->m13 - y, dz = m->m23 - z;
                float r = MathF.Sqrt(dx * dx + dy * dy + dz * dz) + size * MathF.Sqrt(s);
                if (!groups.TryGetValue(at, out var g)) g = new Vector4 { x = x, y = y, z = z };
                if (r > g.w) g.w = r;
                groups[at] = g;
            }
            foreach (var g in groups.Values) k.Groups.Add(new Vector4 { x = g.x, y = g.y, z = g.z, w = g.w + Slack });
        }

        // The sides of the view, widened as GPU Instancer does it, pointing inwards.
        private void Planes(Camera cam, float widest)
        {
            Engine.ViewProjection(cam.Pointer, out var m);
            Calc.Planes(m, 1f + Math.Max(0f, widest) + 0.05f, planes);
        }

        private bool Needed(Kind k, Vector3 eye)
        {
            int n = k.Groups.Count;
            if (n == 0) return false;
            // The one that was seen last time first: most of the time it still is.
            if (k.LastSeen >= n) k.LastSeen = 0;
            if (Needed(k, k.Groups[k.LastSeen], eye)) return true;
            for (int i = 0; i < n; i++) if (Needed(k, k.Groups[i], eye)) { k.LastSeen = i; return true; }
            return false;
        }

        private bool Needed(Kind k, Vector4 g, Vector3 eye)
        {
            float dx = g.x - eye.x, dy = g.y - eye.y, dz = g.z - eye.z;
            float distance = MathF.Sqrt(dx * dx + dy * dy + dz * dz) - g.w;
            if (distance > k.Reach) return false;
            if (k.Fades || distance < k.ShadowReach) return true;
            foreach (var p in planes) if (p.x * g.x + p.y * g.y + p.z * g.z + p.w < -g.w) return false;
            return true;
        }
    }
}
