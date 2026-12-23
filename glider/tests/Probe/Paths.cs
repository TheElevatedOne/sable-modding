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
            foreach (var (name, bytes) in pathAssets.Select(p => (p.Key, p.Value)))
            {
                var content = new List<int>[4];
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
                string difference = null;
                for (int run = 1; run < 4 && difference == null; run++)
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
            fix.Enabled.Value = true; Wear(data, true);
            fix.Enabled.Value = false; Wear(data, false);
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
            var place = new Dictionary<IntPtr, int>();
            o.Add(graph.tileXCount); o.Add(graph.tileZCount); o.Add(Len(tiles));
            for (int k = 0; k < 16; k++) o.Add(BitConverter.SingleToInt32Bits(graph.transform.matrix[k]));
            for (int t = 0; t < Len(tiles); t++)
            {
                var tile = Ref(tiles, 0x20 + 8 * t);
                if (!place.TryAdd(tile, t)) continue;
                var nodes = Ref(tile, nodesAt);
                for (int i = 0; i < Len(nodes); i++) number[Ref(nodes, 0x20 + 8 * i)] = number.Count - 1;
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
            return o;
        }
    }
}
