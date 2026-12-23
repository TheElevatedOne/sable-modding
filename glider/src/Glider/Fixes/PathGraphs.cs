using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Pathfinding;
using Pathfinding.Serialization;
using Pathfinding.Util;
using MemoryStream = Il2CppSystem.IO.MemoryStream;

namespace Glider.Fixes
{
    // The second half of loading walking paths, for PathLoading: from unpacked bytes to triangles that know their neighbours.
    //
    // The game (A* Pathfinding Project 4.3) reads every number through a BinaryReader, asks for the corners of every
    // triangle by way of the whole graph, and then tells all triangles of all pieces of terrain that are loaded which graph
    // they belong to, although only the last one is new. That blocks the main thread for some 8 ms, three or four frames
    // in a row. This gives the same objects with the same contents in half the time. Whatever looks unfamiliar
    // is left to the game's own code before anything was changed.
    internal static unsafe class PathGraphs
    {
        private const int ArrayLength = 0x18, ArrayStart = 0x20, NodeBytes = 20, ConnectionBytes = 9;
        private const int GraphShift = 24, TileShift = 12, VertexMask = (1 << TileShift) - 1;
        private const uint Hierarchy = 0x7FFFE;         // the part of a node's flags that isn't loaded but belongs to the session

        private static IntPtr nodeClass, connectionArrayClass, construct;
        private static int offFlags, offPenalty, offPosition, offCorners, offConnections, offNode, offCost, offEdge, connectionSize;
        private static delegate* unmanaged[Cdecl, SuppressGCTransition]<IntPtr, void*, IntPtr, void> set;

        internal static void Prepare()
        {
            nodeClass = Il2CppClassPointerStore<TriangleMeshNode>.NativeClassPtr;
            construct = IL2CPP.il2cpp_class_get_method_from_name(nodeClass, ".ctor", 1);
            if (construct == IntPtr.Zero) throw new InvalidOperationException("no constructor of TriangleMeshNode");
            var connection = Il2CppClassPointerStore<Connection>.NativeClassPtr;
            connectionArrayClass = IL2CPP.il2cpp_array_class_get(connection, 1);
            uint align = 0;
            connectionSize = IL2CPP.il2cpp_class_value_size(connection, ref align);
            offFlags = Offset<GraphNode>("flags"); offPenalty = Offset<GraphNode>("penalty"); offPosition = Offset<GraphNode>("position");
            offCorners = Offset<TriangleMeshNode>("v0"); offConnections = Offset<MeshNode>("connections");
            if (Offset<TriangleMeshNode>("v1") != offCorners + 4 || Offset<TriangleMeshNode>("v2") != offCorners + 8) throw new InvalidOperationException("unknown triangles");
            // (of values, the offsets include the header they have when they are boxed)
            offNode = Offset<Connection>("node") - 0x10; offCost = Offset<Connection>("cost") - 0x10; offEdge = Offset<Connection>("shapeEdge") - 0x10;
            set = (delegate* unmanaged[Cdecl, SuppressGCTransition]<IntPtr, void*, IntPtr, void>)NativeLibrary.GetExport(NativeLibrary.Load("GameAssembly"), "il2cpp_gc_wbarrier_set_field");
        }

        internal static int Offset<T>(string field) =>
            (int)IL2CPP.il2cpp_field_get_offset(IL2CPP.GetIl2CppField(Il2CppClassPointerStore<T>.NativeClassPtr, field));

        // Where a stream made for reading stands, and its end.
        private static MemoryStream Open(Il2CppSystem.IO.BinaryReader reader, out byte* at, out byte* end)
        {
            at = end = null;
            var stream = reader?.BaseStream?.TryCast<MemoryStream>();
            if (stream == null) return null;
            byte* data = (byte*)stream._buffer.Pointer + ArrayStart;
            at = data + stream._position; end = data + stream._length;
            return stream;
        }

        // ---- NavmeshBase.DeserializeExtraInfo: the tiles of a graph and their triangles

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        internal static bool Tiles(NavmeshBase graph, GraphSerializationContext ctx)
        {
            var stream = Open(ctx.reader, out byte* p, out byte* end);
            var active = graph.active;
            if (stream == null || active == null || ctx.meta.version._Major < 4 || !Familiar(p, end)) return false;

            byte* start = p;
            int width = Next(ref p), depth = Next(ref p);
            uint graphIndex = ctx.graphIndex;
            graph.tileXCount = width;
            graph.tileZCount = depth;
            graph.transform = graph.CalculateTransform();
            var tiles = new Il2CppReferenceArray<NavmeshTile>(width * depth);
            graph.tiles = tiles;
            TriangleMeshNode.SetNavmeshHolder((int)graphIndex, graph.Cast<INavmeshHolder>());
            var constructor = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, void>)(*(IntPtr*)construct);

            for (int z = 0; z < depth; z++)
                for (int x = 0; x < width; x++)
                {
                    int index = x + z * width, tx = Next(ref p), tz = Next(ref p);
                    if (tx != x || tz != z) { tiles[index] = tiles[tz * width + tx]; continue; }       // part of a larger tile
                    var tile = new NavmeshTile();
                    tile.x = tx; tile.z = tz; tile.w = Next(ref p); tile.d = Next(ref p);
                    tile.bbTree = ObjectPool<BBTree>.Claim();
                    tile.graph = graph;
                    tiles[index] = tile;

                    var corners = new Il2CppStructArray<int>(Next(ref p));
                    int* corner = (int*)((byte*)corners.Pointer + ArrayStart);
                    Copy(ref p, corner, corners.Length * 4);
                    tile.tris = corners;
                    var places = new Il2CppStructArray<Int3>(Next(ref p));
                    int* place = (int*)((byte*)places.Pointer + ArrayStart);
                    Copy(ref p, place, places.Length * 12);
                    tile.verts = places;
                    var local = new Il2CppStructArray<Int3>(Next(ref p));
                    Copy(ref p, (byte*)local.Pointer + ArrayStart, local.Length * 12);
                    tile.vertsInGraphSpace = local;

                    int count = Next(ref p), high = index << TileShift;
                    Reserve(count);
                    var nodes = new Il2CppReferenceArray<TriangleMeshNode>(count);
                    tile.nodes = nodes;
                    var item = (IntPtr*)((byte*)nodes.Pointer + ArrayStart);
                    for (int i = 0; i < count; i++, p += NodeBytes, corner += 3)
                    {
                        var node = IL2CPP.il2cpp_object_new(nodeClass);
                        constructor(node, active.Pointer, construct);
                        set(nodes.Pointer, item + i, node);
                        *(uint*)(node + offPenalty) = *(uint*)p;
                        uint* flags = (uint*)(node + offFlags);
                        *flags = graphIndex << GraphShift | (((*flags & Hierarchy) | (*(uint*)(p + 4) & ~Hierarchy)) & 0xFFFFFF);
                        int* own = (int*)(node + offCorners), at = (int*)(node + offPosition);
                        own[0] = corner[0] | high; own[1] = corner[1] | high; own[2] = corner[2] | high;
                        int* a = place + 3 * (corner[0] & VertexMask), b = place + 3 * (corner[1] & VertexMask), c = place + 3 * (corner[2] & VertexMask);
                        at[0] = Third(a[0] + b[0] + c[0]); at[1] = Third(a[1] + b[1] + c[1]); at[2] = Third(a[2] + b[2] + c[2]);
                        middles[2 * i] = at[2]; middles[2 * i + 1] = at[0];
                        int* rect = bounds + 4 * i;
                        rect[0] = Math.Min(a[0], Math.Min(b[0], c[0])); rect[1] = Math.Min(a[2], Math.Min(b[2], c[2]));
                        rect[2] = Math.Max(a[0], Math.Max(b[0], c[0])); rect[3] = Math.Max(a[2], Math.Max(b[2], c[2]));
                        order[i] = i;
                    }
                    Plant(tile.bbTree, item, count);
                }
            stream._position += (int)(p - start);
            return true;
        }

        // ---- BBTree.RebuildFrom: boxes around ever smaller groups of triangles, up to four in a leaf

        private const int BoxInts = 7, LeafSize = 4;
        private static int reserved, boxes, leaves;
        private static int* bounds, middles, order, box, leaf;      // per triangle: x and z from-to, middle (z, x), index; the tree; its leaves

        private static void Reserve(int triangles)
        {
            if (triangles <= reserved) return;
            NativeMemory.Free(bounds);
            reserved = Math.Max(triangles * 2, 4096);
            // A split leaves neither side empty: fewer than two boxes per triangle, and at most one leaf.
            bounds = (int*)NativeMemory.Alloc((nuint)reserved * (4 + 2 + 1 + 2 * BoxInts + LeafSize) * 4);
            middles = bounds + 4 * reserved; order = middles + 2 * reserved; box = order + reserved; leaf = box + 2 * BoxInts * reserved;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void Plant(BBTree tree, IntPtr* nodes, int count)
        {
            tree.Clear();
            if (count == 0) return;
            boxes = leaves = 0;
            Split(0, count, 0);
            tree.EnsureCapacity(Math.Max(boxes, (int)MathF.Ceiling(count * 2.1f)));
            tree.EnsureNodeCapacity(Math.Max(leaves * LeafSize, (int)MathF.Ceiling(count * 1.1f)));
            Buffer.MemoryCopy(box, (byte*)tree.tree.Pointer + ArrayStart, boxes * BoxInts * 4L, boxes * BoxInts * 4L);
            var lookup = tree.nodeLookup.Pointer;
            var slot = (IntPtr*)((byte*)lookup + ArrayStart);
            for (int i = leaves * LeafSize - 1; i >= 0; i--) set(lookup, slot + i, leaf[i] < 0 ? IntPtr.Zero : nodes[leaf[i]]);
            tree.count = boxes;
            tree.leafNodes = leaves;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static int Split(int from, int to, int axis)
        {
            int me = boxes++;
            int* b = box + me * BoxInts, first = bounds + 4 * order[from];
            int x0 = first[0], z0 = first[1], x1 = first[2], z1 = first[3];
            for (int i = from + 1; i < to; i++)
            {
                int* r = bounds + 4 * order[i];
                x0 = Math.Min(x0, r[0]); z0 = Math.Min(z0, r[1]); x1 = Math.Max(x1, r[2]); z1 = Math.Max(z1, r[3]);
            }
            b[0] = x0; b[1] = z0; b[2] = x1; b[3] = z1;
            b[4] = b[5] = b[6] = -1;
            if (to - from <= LeafSize)
            {
                b[4] = leaves * LeafSize;
                int* l = leaf + LeafSize * leaves++;
                for (int i = 0; i < LeafSize; i++) l[i] = from + i < to ? order[from + i] : -1;
                return me;
            }
            int zMiddle = (z0 + z1) / 2, xMiddle = (x0 + x1) / 2;
            int at = Part(from, to, axis, axis == 0 ? zMiddle : xMiddle);
            if (at == from || at == to) at = Part(from, to, 1 - axis, axis == 0 ? xMiddle : zMiddle);
            if (at == from || at == to) at = (from + to) / 2;
            b[5] = Split(from, at, 1 - axis);
            b[6] = Split(at, to, 1 - axis);
            return me;
        }

        // Moves the triangles beyond the middle to the end; returns where they begin.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static int Part(int from, int to, int axis, int middle)
        {
            for (int i = from; i < to;)
            {
                int me = order[i];
                if (middles[2 * me + axis] <= middle) { i++; continue; }
                order[i] = order[--to];
                order[to] = me;
            }
            return to;
        }

        // Int3 * 0.333333f as the game calculates it.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Third(int sum) => (int)Math.Round((double)((float)sum * 0.333333f));

        private static int Next(ref byte* p) { int v = *(int*)p; p += 4; return v; }
        private static void Copy(ref byte* p, void* to, int bytes) { Buffer.MemoryCopy(p, to, bytes, bytes); p += bytes; }

        // Goes through the data once without creating anything: whether all of it is what it should be.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static bool Familiar(byte* p, byte* end)
        {
            if (end - p < 8) return false;
            int width = Next(ref p), depth = Next(ref p);
            if (width < 0 || depth < 0 || (long)width * depth > 1 << 16) return false;
            for (int z = 0; z < depth; z++)
                for (int x = 0; x < width; x++)
                {
                    if (end - p < 8) return false;
                    int tx = Next(ref p), tz = Next(ref p);
                    if (tx != x || tz != z)
                    {
                        if (tx < 0 || tz < 0 || tx >= width || tz * width + tx >= z * width + x) return false;
                        continue;
                    }
                    p += 8;
                    if (!Array(ref p, end, 4, out int corners, out byte* first) || corners % 3 != 0) return false;
                    if (!Array(ref p, end, 12, out int places, out _) || !Array(ref p, end, 12, out int local, out _) || places != local) return false;
                    if (!Array(ref p, end, NodeBytes, out int nodes, out _) || nodes * 3L > corners) return false;
                    for (int i = nodes * 3 - 1; i >= 0; i--) if ((((int*)first)[i] & VertexMask) >= places) return false;
                }
            return true;
        }

        private static bool Array(ref byte* p, byte* end, int size, out int count, out byte* first)
        {
            count = 0; first = null;
            if (end - p < 4) return false;
            count = Next(ref p);
            if (count < 0 || (long)count * size > end - p) return false;
            first = p;
            p += count * size;
            return true;
        }

        // ---- AstarSerializer.DeserializeNodeReferences: the neighbours of every triangle

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        internal static bool Neighbours(AstarSerializer serializer, NavGraph graph, Il2CppReferenceArray<GraphNode> byId)
        {
            var mesh = graph?.TryCast<NavmeshBase>();
            var version = serializer.meta.version;
            if (mesh == null || byId == null || version._Major < 4 || (version._Major == 4 && version._Minor < 1)) return false;
            var entry = serializer.zip["graph" + serializer.graphIndexInZip[graph] + "_references.binary"];
            if (entry == null || Open(AstarSerializer.GetBinaryReader(entry), out byte* p, out byte* end) == null) return false;

            var known = (IntPtr*)((byte*)byId.Pointer + ArrayStart);
            uint ids = (uint)byId.Length;
            var tiles = mesh.tiles;
            int width = mesh.tileXCount;
            for (int t = 0; t < tiles.Length; t++)
            {
                var tile = tiles[t];
                if (tile == null || tile.x + tile.z * width != t || tile.nodes == null) continue;
                var nodes = tile.nodes.Pointer;
                var item = (IntPtr*)((byte*)nodes + ArrayStart);
                int count = *(int*)(nodes + ArrayLength);
                for (int i = 0; i < count; i++)
                {
                    if (end - p < 4) return false;
                    int n = Next(ref p);
                    void** connections = (void**)(item[i] + offConnections);
                    if (n == -1) { *connections = null; continue; }
                    if (n < 0 || (long)n * ConnectionBytes > end - p) return false;
                    var array = IL2CPP.il2cpp_array_new_specific(connectionArrayClass, (ulong)n);
                    byte* c = (byte*)array + ArrayStart;
                    for (int j = 0; j < n; j++, c += connectionSize, p += ConnectionBytes)
                    {
                        uint id = *(uint*)p;
                        var other = id < ids ? known[id] : IntPtr.Zero;
                        if (other == IntPtr.Zero && id != uint.MaxValue) return false;
                        set(array, c + offNode, other);
                        *(uint*)(c + offCost) = *(uint*)(p + 4);
                        c[offEdge] = p[8];
                    }
                    set(item[i], connections, array);
                }
            }
            return true;
        }

        // ---- AstarData.DeserializeGraphsPartAdditive: adds the graph to those that are there
        //
        // Every triangle has room for the number of its graph, up to 255. The game never uses a number again: with the
        // 256th piece of terrain, after some 20 minutes on the bike, they start over at 0 while the list goes on. That
        // ends in an exception, and the game answers it by forgetting all graphs. Here a new one takes the first place
        // that has become free.

        private static readonly HashSet<IntPtr> numbered = new HashSet<IntPtr>();
        private static Il2CppReferenceArray<NavGraph> all;      // all graphs, while the game sees only those before the free place
        private static int free;

        internal static void Adding(AstarData data, AstarSerializer serializer)
        {
            numbered.Clear();
            all = null; free = -1;
            var graphs = data.graphs;
            if (graphs == null) return;
            for (int i = 0; i < graphs.Length; i++)
            {
                var g = graphs[i];
                if (g == null) { if (free < 0) free = i; }
                else if (g.graphIndex == i) numbered.Add(g.Pointer);
            }
            if (free < 0 || serializer.meta.graphs != 1) return;
            data.graphs = Part(graphs, free, free, null);
            all = graphs;
        }

        internal static void Added(AstarData data)
        {
            numbered.Clear();
            if (all == null) return;
            var graphs = data.graphs;
            // (a new list each time: the caller compares it with the one from before)
            data.graphs = Part(all, all.Length, free, graphs != null && graphs.Length > free ? graphs[free] : null);
            all = null;
        }

        // After an error the game would forget the paths of all other pieces of terrain too.
        internal static void Loaded(AstarData data)
        {
            if (all == null) return;
            Added(data);
            data.UpdateShortcuts();
        }

        private static Il2CppReferenceArray<NavGraph> Part(Il2CppReferenceArray<NavGraph> graphs, int length, int at, NavGraph added)
        {
            var part = new Il2CppReferenceArray<NavGraph>(length);
            for (int i = 0; i < length; i++) if ((i == at ? added : graphs[i]) is { } g) part[i] = g;
            return part;
        }

        // Whether a graph is asked for its triangles only to give them the number they have.
        internal static bool Numbered(NavmeshBase graph) => numbered.Count > 0 && numbered.Contains(graph.Pointer);
    }
}
