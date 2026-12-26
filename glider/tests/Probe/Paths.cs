using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Glider;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Pathfinding;
using UnityEngine;

namespace GliderProbe
{
    // Test of FastPathLoading (--mode paths): loads every walking path asset the game loaded once more, by the game's own
    // routine and by Glider's, compares all triangles, neighbours and search trees, and says what each took. Without
    // Glider: only how many pieces of terrain the game can load before it runs out of numbers for them.
    internal sealed partial class Probe
    {
        private static readonly Dictionary<string, byte[]> pathAssets = new Dictionary<string, byte[]>();

        // From the start: most assets come with the world.
        internal static void WatchPaths() => new Harmony("gliderprobe.paths").Patch(
            AccessTools.GetDeclaredMethods(typeof(AbstractTerrainContainer)).First(m => m.Name.Contains("LoadNavMesh") && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(TextAsset)),
            new HarmonyMethod(typeof(Probe), nameof(KeepPaths)));

        private void PlanPaths()
        {
            bool done = false;
            phases.Add(new Phase { Name = "paths", Seconds = 20f, Apply = () =>
            {
                if (done || Time.realtimeSinceStartup - phaseStart < 6f) return;
                done = true;
                gliderThere ??= AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "Glider");
                try { if (gliderThere.Value) ComparePaths(); else Wear(AstarPath.active.data, false); }
                catch (Exception e) { Log("FAIL paths: " + e); }
            } });
        }

        private static void KeepPaths(TextAsset __0)
        {
            if (__0 != null && !pathAssets.ContainsKey(__0.name)) pathAssets[__0.name] = __0.bytes;
        }

        private void ComparePaths()
        {
            var fix = GliderPlugin.All.First(o => o.Name == "FastPathLoading");
            var data = AstarPath.active.data;
            Log($"  {pathAssets.Count} assets, {data.graphs.Count(g => g != null)} graphs of {data.graphs.Length} places");
            double[] total = new double[2];
            int same = 0, triangles = 0;
            var smallest = pathAssets.OrderBy(p => p.Value.Length).First().Value;
            int slices = 0, sliced = 0;
            // Another piece of terrain comes and goes while one is being made.
            void Meanwhile()
            {
                var there = data.graphs.Where(g => g != null).Select(g => g.Pointer).ToHashSet();
                data.DeserializeGraphsAdditive(smallest);
                foreach (var g in data.graphs.Where(g => g != null && !there.Contains(g.Pointer)).ToArray()) data.RemoveGraph(g);
            }
            foreach (var (name, bytes) in pathAssets.Select(p => (p.Key, p.Value)))
            {
                var content = new List<int>[6];
                var time = new double[4];
                for (int run = 0; run < 4; run++)
                {
                    fix.Enabled.Value = run % 2 == 1;
                    var before = data.graphs.Where(g => g != null).Select(g => g.Pointer).ToHashSet();
                    long t0 = Stopwatch.GetTimestamp();
                    data.DeserializeGraphsAdditive(bytes);
                    time[run] = 1000.0 * (Stopwatch.GetTimestamp() - t0) / Stopwatch.Frequency;
                    var added = data.graphs.Where(g => g != null && !before.Contains(g.Pointer)).ToArray();
                    if (added.Length != 1) { Log($"FAIL paths {name}: {added.Length} graphs instead of 1"); return; }
                    var graph = added[0].Cast<NavmeshBase>();
                    if (data.graphs[(int)graph.graphIndex]?.Pointer != graph.Pointer) Log($"FAIL paths {name}: graph {graph.graphIndex} isn't at its place");
                    content[run] = Content(graph, out int n);
                    if (run == 0) triangles += n;
                    fix.Enabled.Value = run >= 2;
                    data.RemoveGraph(added[0]);
                }
                // Twice more over several frames' worth of slices: very short ones, and longer ones with another piece in between.
                fix.Enabled.Value = true;
                for (int run = 4; run < 6; run++)
                {
                    var before = data.graphs.Where(g => g != null).Select(g => g.Pointer).ToHashSet();
                    Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte> packed = bytes;
                    slices += Glider.Fixes.PathSpread.LoadForTest(data, packed, run == 4 ? 0.05 : 0.4, run == 4 ? null : Meanwhile, false);
                    sliced++;
                    var added = data.graphs.Where(g => g != null && !before.Contains(g.Pointer)).ToArray();
                    if (added.Length != 1) { Log($"FAIL paths {name}: {added.Length} graphs instead of 1 when made ahead"); return; }
                    content[run] = Content(added[0].Cast<NavmeshBase>(), out _);
                    data.RemoveGraph(added[0]);
                }
                string difference = null;
                for (int run = 1; run < 6 && difference == null; run++)
                {
                    if (content[run].Count != content[0].Count) { difference = $"{content[run].Count} numbers instead of {content[0].Count}"; break; }
                    for (int i = 0; i < content[0].Count; i++)
                        if (content[run][i] != content[0][i]) { difference = $"run {run}, number {i} of {content[0].Count}: {content[run][i]} instead of {content[0][i]}"; break; }
                }
                if (difference == null) same++; else Log($"FAIL paths {name}: {difference}");
                for (int run = 0; run < 4; run++) total[run % 2] += time[run] / 2;
                Log($"  {name}: {content[0].Count} numbers, the game {time[0]:0.0} / {time[2]:0.0} ms, Glider {time[1]:0.0} / {time[3]:0.0} ms");
            }
            fix.Enabled.Value = true;
            Log($"{(same == pathAssets.Count && same > 0 && fix.Error == null ? "PASS" : "FAIL")} paths: {same} of {pathAssets.Count} assets the same, {triangles} triangles, " +
                $"the game {total[0] / pathAssets.Count:0.00} ms each, Glider {total[1] / pathAssets.Count:0.00} ms");
            Log("  " + fix.Status);
            Log($"  made ahead: {sliced} pieces in {slices} slices");
            try
            {
                var largest = pathAssets.OrderByDescending(p => p.Value.Length).First().Value;
                var processor = AstarPath.active.pathProcessor;
                int Known() => processor.nextNodeIndex - processor.nodeIndexPool.Count;
                int known = Known(), graphs = data.graphs.Count(g => g != null);
                Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte> packed = largest;
                int given = Glider.Fixes.PathSpread.LoadForTest(data, packed, 0.4, null, true);
                Log($"{(Known() == known && data.graphs.Count(g => g != null) == graphs ? "PASS" : "FAIL")} paths, a piece given up after {given} slices: the pathfinder knows {Known()} triangles, {known} before");
                string trouble = null;
                int made = 0;
                for (; made < 100 && trouble == null; made++)
                {
                    var before = data.graphs.Where(g => g != null).Select(g => g.Pointer).ToHashSet();
                    Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte> small = smallest;
                    Glider.Fixes.PathSpread.LoadForTest(data, small, 0.1, made % 5 == 0 ? Meanwhile : null, false);
                    var added = data.graphs.Where(g => g != null && !before.Contains(g.Pointer)).ToArray();
                    if (added.Length != 1) { trouble = $"{added.Length} graphs were added"; break; }
                    var mesh = added[0].Cast<NavmeshBase>();
                    var node = mesh.tiles.First(t => t != null && t.nodes.Length > 0).nodes[0];
                    if (node.Graph?.Pointer != mesh.Pointer) trouble = $"a triangle of graph {mesh.graphIndex} says it belongs to {node.GraphIndex}";
                    data.RemoveGraph(added[0]);
                }
                Log($"{(trouble == null && Known() == known ? "PASS" : "FAIL")} paths, 100 pieces made ahead: {trouble ?? "all well"} after {made}, the pathfinder knows {Known()} triangles");
            }
            catch (Exception e) { Log("FAIL paths made ahead: " + e); }
            try { CallCosts(); } catch (Exception e) { Log("  call costs: " + e.Message); }
            if (CountLocks)
            {
                var largest = pathAssets.OrderByDescending(p => p.Value.Length).First().Value;
                foreach (bool glider in new[] { true, false, true })
                {
                    fix.Enabled.Value = glider;
                    var before = data.graphs.Where(g => g != null).Select(g => g.Pointer).ToHashSet();
                    LockSites($"a piece arrives, {(glider ? "Glider" : "the game")}", () => data.DeserializeGraphsAdditive(largest));
                    var added = data.graphs.Where(g => g != null && !before.Contains(g.Pointer)).ToArray();
                    if (added.Length == 1) LockSites($"a piece goes, {(glider ? "Glider" : "the game")}", () => data.RemoveGraph(added[0]));
                }
            }
            fix.Enabled.Value = true; Wear(data, true);
            fix.Enabled.Value = false; Wear(data, false);
        }

        // What a call from here into the game costs, and what creating a triangle costs of that.
        private unsafe void CallCosts()
        {
            const int N = 5000;
            var astar = AstarPath.active;
            var nodeClass = Il2CppClassPointerStore<TriangleMeshNode>.NativeClassPtr;
            var construct = IL2CPP.il2cpp_class_get_method_from_name(nodeClass, ".ctor", 1);
            var destroy = IL2CPP.il2cpp_class_get_method_from_name(Il2CppClassPointerStore<GraphNode>.NativeClassPtr, "Destroy", 0);
            var index = IL2CPP.il2cpp_class_get_method_from_name(Il2CppClassPointerStore<GraphNode>.NativeClassPtr, "get_NodeIndex", 0);
            var plain = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, void>)(*(IntPtr*)construct);
            var quick = (delegate* unmanaged[Cdecl, SuppressGCTransition]<IntPtr, IntPtr, IntPtr, void>)(*(IntPtr*)construct);
            var plainIndex = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, int>)(*(IntPtr*)index);
            var quickIndex = (delegate* unmanaged[Cdecl, SuppressGCTransition]<IntPtr, IntPtr, int>)(*(IntPtr*)index);
            var drop = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)(*(IntPtr*)destroy);
            var made = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<TriangleMeshNode>(N);
            var item = (IntPtr*)((byte*)made.Pointer + 0x20);
            double Ms(long t0) => 1e9 * (Stopwatch.GetTimestamp() - t0) / Stopwatch.Frequency / N;
            var results = new List<string>();
            var hold = astar.PausePathfinding();
            try
            {
                // The parts of a constructor, one by one.
                var queue = astar.pathProcessor.queue;
                var blockedMethod = IL2CPP.il2cpp_class_get_method_from_name(IL2CPP.il2cpp_object_get_class(queue.Pointer), "get_AllReceiversBlocked", 0);
                var blocked = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, byte>)(*(IntPtr*)blockedMethod);
                long s0 = Stopwatch.GetTimestamp();
                int yes = 0;
                for (int i = 0; i < N; i++) yes += blocked(queue.Pointer, blockedMethod);
                double lockCheck = Ms(s0);
                var monitor = IL2CPP.GetIl2CppClass("mscorlib.dll", "System.Threading", "Monitor");
                var enterMethod = IL2CPP.il2cpp_class_get_method_from_name(monitor, "Enter", 1);
                var exitMethod = IL2CPP.il2cpp_class_get_method_from_name(monitor, "Exit", 1);
                var enter = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)(*(IntPtr*)enterMethod);
                var exit = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)(*(IntPtr*)exitMethod);
                var fresh = new Il2CppSystem.Object();
                s0 = Stopwatch.GetTimestamp();
                for (int i = 0; i < N; i++) { enter(fresh.Pointer, enterMethod); exit(fresh.Pointer, exitMethod); }
                double freshLock = Ms(s0);
                var dirtyMethod = IL2CPP.il2cpp_class_get_method_from_name(IL2CPP.il2cpp_object_get_class(astar.hierarchicalGraph.Pointer), "AddDirtyNode", 1);
                results.Add($"asking whether the pathfinder waits {lockCheck:0} ns ({yes} yes), locking a new object {freshLock:0} ns, AddDirtyNode there: {dirtyMethod != IntPtr.Zero}");
                var lockObject = queue.lockObj;
                for (int round = 0; round < 4; round++)
                {
                    bool fast = round % 2 == 1, held = round >= 2;
                    if (held) IL2CPP.il2cpp_monitor_enter(lockObject.Pointer);
                    long t0 = Stopwatch.GetTimestamp();
                    for (int i = 0; i < N; i++) item[i] = IL2CPP.il2cpp_object_new(nodeClass);
                    double create = Ms(t0);
                    t0 = Stopwatch.GetTimestamp();
                    if (fast) for (int i = 0; i < N; i++) quick(item[i], astar.Pointer, construct);
                    else for (int i = 0; i < N; i++) plain(item[i], astar.Pointer, construct);
                    double build = Ms(t0);
                    t0 = Stopwatch.GetTimestamp();
                    int sum = 0;
                    if (fast) for (int i = 0; i < N; i++) sum += quickIndex(item[i], index);
                    else for (int i = 0; i < N; i++) sum += plainIndex(item[i], index);
                    double ask = Ms(t0);
                    t0 = Stopwatch.GetTimestamp();
                    for (int i = 0; i < N; i++) drop(item[i], destroy);
                    double gone = Ms(t0);
                    for (int i = 0; i < N; i++) item[i] = IntPtr.Zero;
                    if (held) IL2CPP.il2cpp_monitor_exit(lockObject.Pointer);
                    results.Add($"{(held ? "holding the lock, " : "")}{(fast ? "without" : "with")} the change of mode: new {create:0} ns, constructor {build:0} ns, a number {ask:0} ns, destroy {gone:0} ns");
                }
            }
            finally { hold.Release(); }
            int threads = 0;
            try { threads = astar.pathProcessor.pathHandlers.Length; } catch { }
            Log($"  call costs, {N} triangles, {threads} pathfinding threads: " + string.Join("; ", results));
        }

        // 300 pieces of terrain that come and go: do the triangles of the last one still know where they are?
        private void Wear(AstarData data, bool glider)
        {
            string who = glider ? "with Glider" : "the game alone", trouble = null;
            var bytes = pathAssets.OrderBy(p => p.Value.Length).First().Value;
            int run = 0;
            for (; run < 300 && trouble == null; run++)
            {
                var before = data.graphs.Where(g => g != null).Select(g => g.Pointer).ToHashSet();
                data.DeserializeGraphsAdditive(bytes);
                var added = data.graphs.Where(g => g != null && !before.Contains(g.Pointer)).ToArray();
                var kept = data.graphs.Count(g => g != null) - added.Length;
                if (added.Length != 1 || kept != before.Count) { trouble = $"{added.Length} graphs were added, {kept} of {before.Count} others are left"; break; }
                var mesh = added[0].Cast<NavmeshBase>();
                var node = mesh.tiles.First(t => t != null && t.nodes.Length > 0).nodes[0];
                if (node.Graph?.Pointer != mesh.Pointer) trouble = $"a triangle of graph {mesh.graphIndex} says it belongs to {node.GraphIndex}";
                data.RemoveGraph(added[0]);
            }
            int left = data.graphs.Count(g => g != null);
            Log($"{(glider ? trouble == null ? "PASS" : "FAIL" : "INFO")} paths, 300 pieces, {who}: {trouble ?? "all well"} after {run}, {left} graphs in {data.graphs.Length} places");
        }

        // Everything a graph is made of, as numbers. What belongs to the session (indices of nodes) is left out.
        private static unsafe List<int> Content(NavmeshBase graph, out int triangles)
        {
            static int Off<T>(string field) => (int)IL2CPP.il2cpp_field_get_offset(IL2CPP.GetIl2CppField(Il2CppClassPointerStore<T>.NativeClassPtr, field));
            static int Len(IntPtr a) => a == IntPtr.Zero ? -1 : *(int*)(a + 0x18);
            static IntPtr Ref(IntPtr o, int at) => *(IntPtr*)(o + at);
            var o = new List<int>();
            void Ints(IntPtr array, int per) { int n = Len(array); o.Add(n); for (int i = 0; i < n * per; i++) o.Add(((int*)(array + 0x20))[i]); }
            int nodesAt = Off<NavmeshTile>("nodes"), tree = Off<NavmeshTile>("bbTree"), flags = Off<GraphNode>("flags"), penalty = Off<GraphNode>("penalty"),
                position = Off<GraphNode>("position"), corners = Off<TriangleMeshNode>("v0"), connections = Off<MeshNode>("connections");
            var tiles = graph.tiles.Pointer;
            var number = new Dictionary<IntPtr, int> { [IntPtr.Zero] = -1 };
            var order = new List<IntPtr>();
            var place = new Dictionary<IntPtr, int>();
            o.Add(graph.tileXCount); o.Add(graph.tileZCount); o.Add(Len(tiles));
            for (int k = 0; k < 16; k++) o.Add(BitConverter.SingleToInt32Bits(graph.transform.matrix[k]));
            for (int t = 0; t < Len(tiles); t++)
            {
                var tile = Ref(tiles, 0x20 + 8 * t);
                if (!place.TryAdd(tile, t)) continue;
                var nodes = Ref(tile, nodesAt);
                for (int i = 0; i < Len(nodes); i++) { number[Ref(nodes, 0x20 + 8 * i)] = number.Count - 1; order.Add(Ref(nodes, 0x20 + 8 * i)); }
            }
            triangles = number.Count - 1;
            for (int t = 0; t < Len(tiles); t++)
            {
                var tile = Ref(tiles, 0x20 + 8 * t);
                o.Add(place[tile]);
                if (place[tile] != t) continue;
                for (int i = 0; i < 4; i++) o.Add(((int*)(tile + 0x28))[i]);
                o.Add(Ref(tile, Off<NavmeshTile>("graph")) == graph.Pointer ? 1 : 0);
                Ints(Ref(tile, 0x10), 1); Ints(Ref(tile, 0x18), 3); Ints(Ref(tile, 0x20), 3);
                var nodes = Ref(tile, nodesAt);
                o.Add(Len(nodes));
                for (int i = 0; i < Len(nodes); i++)
                {
                    var node = Ref(nodes, 0x20 + 8 * i);
                    uint f = *(uint*)(node + flags);
                    o.Add((int)(f & 0xFFFFFF & ~0x7FFFEu)); o.Add(f >> 24 == graph.graphIndex ? 1 : 0);
                    o.Add(*(int*)(node + penalty));
                    for (int k = 0; k < 3; k++) { o.Add(((int*)(node + position))[k]); o.Add(((int*)(node + corners))[k]); }
                    var list = Ref(node, connections);
                    o.Add(Len(list));
                    for (int c = 0; c < Len(list); c++)
                    {
                        var entry = list + 0x20 + 16 * c;
                        o.Add(number.TryGetValue(*(IntPtr*)entry, out int other) ? other : -2);
                        o.Add(*(int*)(entry + 8)); o.Add(*(byte*)(entry + 12));
                    }
                }
                var boxes = Ref(tile, tree);
                int used = *(int*)(boxes + 0x20);
                o.Add(used); o.Add(*(int*)(boxes + 0x24));
                for (int i = 0; i < used * 7; i++) o.Add(((int*)(Ref(boxes, 0x10) + 0x20))[i]);
                var lookup = Ref(boxes, 0x18);
                for (int i = 0; i < *(int*)(boxes + 0x24) * 4; i++) o.Add(i < Len(lookup) && number.TryGetValue(Ref(lookup, 0x20 + 8 * i), out int n) ? n : -3);
            }
            // Which triangles can reach each other (the areas' own numbers belong to the session).
            var areas = new Dictionary<uint, int>();
            foreach (var node in order)
            {
                uint area = new TriangleMeshNode(node).Area;
                if (!areas.TryGetValue(area, out int id)) areas[area] = id = areas.Count;
                o.Add(id);
            }
            return o;
        }
    }
}
