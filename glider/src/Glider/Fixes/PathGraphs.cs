using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    // The second half of loading walking paths, for PathLoading and PathSpread: from unpacked bytes to triangles that
    // know their neighbours.
    //
    // The game (A* Pathfinding Project 4.3) reads every number through a BinaryReader, asks for the corners of every
    // triangle by way of the whole graph, takes and gives back a lock for every triangle and every list (half a
    // microsecond each time, 48 000 times for a large piece of terrain), asks every triangle three more times through a
    // delegate, and then tells all triangles of all pieces that are loaded which graph they belong to, although only
    // the last one is new. That blocks the main thread for 10 to 70 ms, three or four frames in a row.
    //
    // Here the work has three parts. Reading (Plan) needs nothing of the game and can run on another thread. Making the
    // tiles and triangles (Tiles, Links) can stop after any tile and go on in the next frame: until they are handed
    // over they belong to no graph and no path leads to them. Handing over (Attach) happens inside the game's own
    // routine and takes next to no time. The result is the same objects with the same contents. Whatever looks
    // unfamiliar is left to the game's own code before anything was changed.
    internal static unsafe class PathGraphs
    {
        private const int ArrayLength = 0x18, ArrayStart = 0x20, NodeBytes = 20, ConnectionBytes = 9;
        private const int GraphShift = 24, TileShift = 12, VertexMask = (1 << TileShift) - 1;
        private const int MostNodes = 1 << 24, MostNumbers = 1 << 28;
        private const uint Hierarchy = 0x7FFFE;         // the part of a node's flags that isn't loaded but belongs to the session
        private const uint Unsorted = 1u << 18;         // of it: the pathfinder has yet to find out which area the triangle is in

        private static IntPtr nodeClass, tileClass, intArrayClass, placeArrayClass, nodeArrayClass, connectionArrayClass;
        private static IntPtr construct, constructTile, claim, clear, room, nodeRoom, readTiles, unsorted, destroy;
        private static int offFlags, offPenalty, offPosition, offCorners, offConnections, offNode, offCost, offEdge, connectionSize, offAreas;
        private static int offTileX, offTileZ, offTileW, offTileD, offTileCorners, offTilePlaces, offTileLocal, offTileNodes, offTileTree, offTileGraph;
        private static int offTreeBoxes, offTreeLookup, offTreeCount, offTreeLeaves;
        private static delegate* unmanaged[Cdecl, SuppressGCTransition]<IntPtr, void*, IntPtr, void> set;

        internal static void Prepare()
        {
            nodeClass = Il2CppClassPointerStore<TriangleMeshNode>.NativeClassPtr;
            tileClass = Il2CppClassPointerStore<NavmeshTile>.NativeClassPtr;
            var tree = Il2CppClassPointerStore<BBTree>.NativeClassPtr;
            var trees = Il2CppClassPointerStore.GetNativeClassPointer(typeof(ObjectPool<BBTree>));
            var connection = Il2CppClassPointerStore<Connection>.NativeClassPtr;
            construct = Method(nodeClass, ".ctor", 1); constructTile = Method(tileClass, ".ctor", 0); claim = Method(trees, "Claim", 0);
            clear = Method(tree, "Clear", 0); room = Method(tree, "EnsureCapacity", 1); nodeRoom = Method(tree, "EnsureNodeCapacity", 1);
            readTiles = Method(Il2CppClassPointerStore<NavmeshBase>.NativeClassPtr, "DeserializeExtraInfo", 1);
            unsorted = Method(Il2CppClassPointerStore<HierarchicalGraph>.NativeClassPtr, "AddDirtyNode", 1);
            destroy = Method(Il2CppClassPointerStore<GraphNode>.NativeClassPtr, "Destroy", 0);
            IL2CPP.il2cpp_runtime_class_init(trees);
            intArrayClass = IL2CPP.il2cpp_array_class_get(Il2CppClassPointerStore<int>.NativeClassPtr, 1);
            placeArrayClass = IL2CPP.il2cpp_array_class_get(Il2CppClassPointerStore<Int3>.NativeClassPtr, 1);
            nodeArrayClass = IL2CPP.il2cpp_array_class_get(nodeClass, 1);
            connectionArrayClass = IL2CPP.il2cpp_array_class_get(connection, 1);
            uint align = 0;
            connectionSize = IL2CPP.il2cpp_class_value_size(connection, ref align);
            offFlags = Offset<GraphNode>("flags"); offPenalty = Offset<GraphNode>("penalty"); offPosition = Offset<GraphNode>("position");
            offCorners = Offset<TriangleMeshNode>("v0"); offConnections = Offset<MeshNode>("connections");
            if (Offset<TriangleMeshNode>("v1") != offCorners + 4 || Offset<TriangleMeshNode>("v2") != offCorners + 8) throw new InvalidOperationException("unknown triangles");
            // (of values, the offsets include the header they have when they are boxed)
            offNode = Offset<Connection>("node") - 0x10; offCost = Offset<Connection>("cost") - 0x10; offEdge = Offset<Connection>("shapeEdge") - 0x10;
            offTileX = Offset<NavmeshTile>("x"); offTileZ = Offset<NavmeshTile>("z"); offTileW = Offset<NavmeshTile>("w"); offTileD = Offset<NavmeshTile>("d");
            offTileCorners = Offset<NavmeshTile>("tris"); offTilePlaces = Offset<NavmeshTile>("verts"); offTileLocal = Offset<NavmeshTile>("vertsInGraphSpace");
            offTileNodes = Offset<NavmeshTile>("nodes"); offTileTree = Offset<NavmeshTile>("bbTree"); offTileGraph = Offset<NavmeshTile>("graph");
            offTreeBoxes = Offset<BBTree>("tree"); offTreeLookup = Offset<BBTree>("nodeLookup"); offTreeCount = Offset<BBTree>("count"); offTreeLeaves = Offset<BBTree>("leafNodes");
            offAreas = Offset<AstarPath>("hierarchicalGraph");
            var il2cpp = NativeLibrary.Load("GameAssembly");
            set = (delegate* unmanaged[Cdecl, SuppressGCTransition]<IntPtr, void*, IntPtr, void>)NativeLibrary.GetExport(il2cpp, "il2cpp_gc_wbarrier_set_field");
            try
            {
                offProcessor = Offset<AstarPath>("pathProcessor"); offQueue = Offset<PathProcessor>("queue"); offQueueLock = Offset<ThreadControlQueue>("lockObj");
                pools[0] = Pool(Il2CppClassPointerStore.GetNativeClassPointer(typeof(ObjectPoolSimple<BBTree>)));
                pools[1] = Pool(Il2CppClassPointerStore.GetNativeClassPointer(typeof(ArrayPool<BBTree.BBTreeBox>)));
                pools[2] = Pool(Il2CppClassPointerStore.GetNativeClassPointer(typeof(ArrayPool<TriangleMeshNode>)));
                lockEnter = (delegate* unmanaged[Cdecl]<IntPtr, void>)NativeLibrary.GetExport(il2cpp, "il2cpp_monitor_enter");
                lockExit = (delegate* unmanaged[Cdecl]<IntPtr, void>)NativeLibrary.GetExport(il2cpp, "il2cpp_monitor_exit");
            }
            catch (Exception e) { lockEnter = null; GliderPlugin.Instance.Log.LogDebug($"FastPathLoading: the pathfinder's locks are taken every time ({e.Message})"); }
        }

        private static IntPtr Method(IntPtr type, string name, int arguments)
        {
            var method = type == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_method_from_name(type, name, arguments);
            if (method == IntPtr.Zero || *(IntPtr*)method == IntPtr.Zero) throw new InvalidOperationException("no " + name);
            return method;
        }

        // The field of one of the pathfinder's stores that holds what it locks.
        private static IntPtr Pool(IntPtr type)
        {
            if (type == IntPtr.Zero) throw new InvalidOperationException("an unknown store");
            IL2CPP.il2cpp_runtime_class_init(type);
            return IL2CPP.GetIl2CppField(type, "pool");
        }

        internal static int Offset<T>(string field) =>
            (int)IL2CPP.il2cpp_field_get_offset(IL2CPP.GetIl2CppField(Il2CppClassPointerStore<T>.NativeClassPtr, field));

        private static IntPtr List(IntPtr type, int length) => IL2CPP.il2cpp_array_new_specific(type, (ulong)length);
        private static int ArraySize(IntPtr array) => array == IntPtr.Zero ? 0 : *(int*)(array + ArrayLength);
        private static int Next(ref byte* p) { int v = *(int*)p; p += 4; return v; }

        // ---- The pathfinder's locks
        //
        // Every new triangle asks the pathfinder whether its threads wait, and the answer is behind a lock; so is every
        // list that a tile takes from the pathfinder's stores or gives back to them. A lock that nobody holds costs the
        // game half a microsecond to take and give back (it asks the system to reset a signal every time): 3 ms for the
        // triangles of a piece of terrain. Held by this thread from the start, they are only counted.

        private static int offProcessor, offQueue, offQueueLock, holding;
        private static readonly IntPtr[] pools = new IntPtr[3], held = new IntPtr[4];
        private static delegate* unmanaged[Cdecl]<IntPtr, void> lockEnter, lockExit;

        // Returns what to give to Release.
        internal static int Hold(IntPtr astar)
        {
            int from = holding;
            if (lockEnter == null || !PathLoading.HoldLock || holding > 0) return from;
            var processor = astar == IntPtr.Zero ? IntPtr.Zero : *(IntPtr*)(astar + offProcessor);
            var queue = processor == IntPtr.Zero ? IntPtr.Zero : *(IntPtr*)(processor + offQueue);
            Take(queue == IntPtr.Zero ? IntPtr.Zero : *(IntPtr*)(queue + offQueueLock));
            foreach (var field in pools)
            {
                IntPtr pool = IntPtr.Zero;
                if (field != IntPtr.Zero) IL2CPP.il2cpp_field_static_get_value(field, &pool);
                Take(pool);
            }
            return from;
        }

        private static void Take(IntPtr lockable)
        {
            if (lockable == IntPtr.Zero) return;
            lockEnter(lockable);
            held[holding++] = lockable;
        }

        internal static void Release(int from) { while (holding > from) lockExit(held[--holding]); }

        // ---- Reading: what a piece of terrain will be made of
        //
        // Three files of the archive: the tiles with their corners and triangles, the number every triangle had when the
        // file was written, and for every triangle the numbers of its neighbours. Checked from end to end before anything
        // is made; what takes time to work out is worked out here: where a triangle is, and the search tree of each tile.

        [StructLayout(LayoutKind.Sequential)]
        internal struct Tile
        {
            internal int Slot, X, Z, W, D, Corners, CornerCount, Places, PlaceCount, Local, LocalCount, Nodes, NodeCount, FirstNode;
            internal int FirstBox, BoxCount, FirstLeaf, LeafCount, Links, FirstTarget;
        }

        internal sealed class Plan : IDisposable
        {
            internal byte* Extra, Links;                    // the files (somebody else's memory)
            internal int Width, Depth, Slots, Owners, Nodes;
            internal Tile* Tile;                            // the tiles that are there
            internal int* Slot;                             // for every place: which tile, or -1 - the place whose tile it shares
            internal int* Position, Box, Leaf, Target;      // where each triangle is; the trees; whose neighbour (by place in the file, or -1)
            internal IntPtr* Node;                          // the triangles once they are made
            private void* block;

            public void Dispose() { NativeMemory.Free(block); block = null; GC.SuppressFinalize(this); }
            ~Plan() { NativeMemory.Free(block); }

            // Null if anything is not what it should be.
            [MethodImpl(MethodImplOptions.AggressiveOptimization)]
            internal static Plan Make(byte* extra, long extraSize, byte* numbers, long numbersSize, byte* links, long linksSize)
            {
                if (extra == null || numbers == null || links == null) return null;
                if (!Familiar(extra, extra + extraSize, out int owners, out int nodes, out int largest)) return null;
                if (numbersSize < 4 || numbersSize - 4 != nodes * 4L) return null;
                uint most = *(uint*)numbers;
                if (most >= MostNumbers) return null;
                long connections = 0;
                byte* q = links, end = links + linksSize;
                for (int i = 0; i < nodes; i++)
                {
                    if (end - q < 4) return null;
                    int n = Next(ref q);
                    if (n == -1) continue;
                    if (n < 0 || (long)n * ConnectionBytes > end - q) return null;
                    connections += n; q += n * ConnectionBytes;
                }
                if (connections > MostNodes * 8L) return null;

                byte* p = extra;
                int width = Next(ref p), depth = Next(ref p), slots = width * depth;
                long size = (long)owners * sizeof(Tile) + slots * 4L + nodes * (3L + 2 * BoxInts + LeafSize) * 4 + connections * 4 + (long)nodes * sizeof(IntPtr);
                var plan = new Plan { Extra = extra, Links = links, Width = width, Depth = depth, Slots = slots, Owners = owners, Nodes = nodes };
                byte* block = (byte*)NativeMemory.Alloc((nuint)Math.Max(size, 16));
                plan.block = block;
                plan.Node = (IntPtr*)block; block += (long)nodes * sizeof(IntPtr);
                plan.Tile = (Tile*)block; block += (long)owners * sizeof(Tile);
                plan.Slot = (int*)block; block += slots * 4L;
                plan.Position = (int*)block; block += nodes * 12L;
                plan.Box = (int*)block; block += nodes * 2L * BoxInts * 4;
                plan.Leaf = (int*)block; block += nodes * (long)LeafSize * 4;
                plan.Target = (int*)block;

                int places = 16;
                while (places < nodes * 2) places <<= 1;
                var w = new Work();
                Reserve(ref w, largest, places);

                int owner = 0, node = 0, boxAt = 0, leafAt = 0;
                for (int z = 0; z < depth; z++)
                    for (int x = 0; x < width; x++)
                    {
                        int index = x + z * width, tx = Next(ref p), tz = Next(ref p);
                        if (tx != x || tz != z) { plan.Slot[index] = -1 - (tz * width + tx); continue; }       // part of a larger tile
                        Tile* t = plan.Tile + owner;
                        plan.Slot[index] = owner++;
                        t->Slot = index; t->X = tx; t->Z = tz; t->W = Next(ref p); t->D = Next(ref p);
                        t->CornerCount = Next(ref p); t->Corners = (int)(p - extra);
                        int* corner = (int*)p; p += t->CornerCount * 4L;
                        t->PlaceCount = Next(ref p); t->Places = (int)(p - extra);
                        int* place = (int*)p; p += t->PlaceCount * 12L;
                        t->LocalCount = Next(ref p); t->Local = (int)(p - extra); p += t->LocalCount * 12L;
                        int count = Next(ref p);
                        t->NodeCount = count; t->Nodes = (int)(p - extra); t->FirstNode = node; p += (long)count * NodeBytes;
                        int* at = plan.Position + 3 * node;
                        for (int i = 0; i < count; i++, corner += 3, at += 3)
                        {
                            int* a = place + 3 * (corner[0] & VertexMask), b = place + 3 * (corner[1] & VertexMask), c = place + 3 * (corner[2] & VertexMask);
                            at[0] = Third(a[0] + b[0] + c[0]); at[1] = Third(a[1] + b[1] + c[1]); at[2] = Third(a[2] + b[2] + c[2]);
                            w.Middles[2 * i] = at[2]; w.Middles[2 * i + 1] = at[0];
                            int* rect = w.Bounds + 4 * i;
                            rect[0] = Math.Min(a[0], Math.Min(b[0], c[0])); rect[1] = Math.Min(a[2], Math.Min(b[2], c[2]));
                            rect[2] = Math.Max(a[0], Math.Max(b[0], c[0])); rect[3] = Math.Max(a[2], Math.Max(b[2], c[2]));
                            w.Order[i] = i;
                        }
                        t->FirstBox = boxAt; t->FirstLeaf = leafAt;
                        w.Box = plan.Box + BoxInts * boxAt; w.Leaf = plan.Leaf + LeafSize * leafAt; w.Boxes = w.Leaves = 0;
                        if (count > 0) Split(ref w, 0, count, 0);
                        t->BoxCount = w.Boxes; t->LeafCount = w.Leaves;
                        boxAt += w.Boxes; leafAt += w.Leaves; node += count;
                    }

                // Who had which number (of two with the same one the later counts, as in the game's list).
                long* table = w.Table;
                new Span<long>(table, places).Clear();
                uint mask = (uint)places - 1;
                for (int i = 0; i < nodes; i++)
                {
                    uint number = *(uint*)(numbers + 4 + 4L * i);
                    if (number > most) { plan.Dispose(); return null; }
                    uint h = number * 2654435761u >> 7 & mask;
                    while (table[h] != 0 && (uint)(table[h] >> 32) != number) h = h + 1 & mask;
                    table[h] = (long)number << 32 | (uint)(i + 1);
                }
                q = links;
                int target = 0;
                for (int o = 0; o < owners; o++)
                {
                    Tile* t = plan.Tile + o;
                    t->Links = (int)(q - links); t->FirstTarget = target;
                    for (int i = 0; i < t->NodeCount; i++)
                    {
                        int n = Next(ref q);
                        for (int j = 0; j < n; j++, q += ConnectionBytes)
                        {
                            uint number = *(uint*)q;
                            int found = -1;
                            if (number != uint.MaxValue)
                            {
                                uint h = number * 2654435761u >> 7 & mask;
                                while (table[h] != 0 && (uint)(table[h] >> 32) != number) h = h + 1 & mask;
                                if (table[h] == 0) { plan.Dispose(); return null; }         // (the game says: invalid id)
                                found = (int)(uint)table[h] - 1;
                            }
                            plan.Target[target++] = found;
                        }
                    }
                }
                return plan;
            }
        }

        // Goes through the tiles once without making anything: whether all of it is what it should be, and how much it is.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static bool Familiar(byte* p, byte* end, out int owners, out int nodes, out int largest)
        {
            owners = nodes = largest = 0;
            if (end - p < 8) return false;
            int width = Next(ref p), depth = Next(ref p);
            if (width < 0 || depth < 0 || (long)width * depth > 1 << 16) return false;
            long all = 0;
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
                    if (end - p < 8) return false;
                    p += 8;
                    if (!Array(ref p, end, 4, out int corners, out byte* first) || corners % 3 != 0) return false;
                    if (!Array(ref p, end, 12, out int places, out _) || !Array(ref p, end, 12, out int local, out _) || places != local) return false;
                    if (!Array(ref p, end, NodeBytes, out int count, out _) || count * 3L > corners) return false;
                    for (int i = count * 3 - 1; i >= 0; i--) if ((((int*)first)[i] & VertexMask) >= places) return false;
                    owners++; all += count;
                    if (count > largest) largest = count;
                }
            if (all > MostNodes) return false;
            nodes = (int)all;
            return true;
        }

        private static bool Array(ref byte* p, byte* end, int size, out int count, out byte* first)
        {
            count = 0; first = null;
            if (end - p < 4) return false;
            count = Next(ref p);
            if (count < 0 || (long)count * size > end - p) return false;
            first = p;
            p += (long)count * size;
            return true;
        }

        // Int3 * 0.333333f as the game calculates it.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Third(int sum) => (int)Math.Round((double)((float)sum * 0.333333f));

        // ---- BBTree.RebuildFrom: boxes around ever smaller groups of triangles, up to four in a leaf

        private const int BoxInts = 7, LeafSize = 4;

        // What one thread needs while it reads. Per triangle of a tile: x and z from-to, middle (z, x), index; then the
        // tree and its leaves, and the table of numbers.
        private struct Work
        {
            internal int* Bounds, Middles, Order, Box, Leaf;
            internal long* Table;
            internal int Boxes, Leaves;
        }

        [ThreadStatic] private static void* reserved;
        [ThreadStatic] private static long reservedSize;

        private static void Reserve(ref Work w, int triangles, int places)
        {
            long size = places * 8L + triangles * 7L * 4;
            if (size > reservedSize)
            {
                NativeMemory.Free(reserved);
                reservedSize = Math.Max(size * 2, 1 << 16);
                reserved = NativeMemory.Alloc((nuint)reservedSize);
            }
            w.Table = (long*)reserved;
            w.Bounds = (int*)(w.Table + places); w.Middles = w.Bounds + 4 * triangles; w.Order = w.Middles + 2 * triangles;
        }

        // A split leaves neither side empty: fewer than two boxes per triangle, and at most one leaf.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static int Split(ref Work w, int from, int to, int axis)
        {
            int me = w.Boxes++;
            int* b = w.Box + me * BoxInts, first = w.Bounds + 4 * w.Order[from];
            int x0 = first[0], z0 = first[1], x1 = first[2], z1 = first[3];
            for (int i = from + 1; i < to; i++)
            {
                int* r = w.Bounds + 4 * w.Order[i];
                x0 = Math.Min(x0, r[0]); z0 = Math.Min(z0, r[1]); x1 = Math.Max(x1, r[2]); z1 = Math.Max(z1, r[3]);
            }
            b[0] = x0; b[1] = z0; b[2] = x1; b[3] = z1;
            b[4] = b[5] = b[6] = -1;
            if (to - from <= LeafSize)
            {
                b[4] = w.Leaves * LeafSize;
                int* l = w.Leaf + LeafSize * w.Leaves++;
                for (int i = 0; i < LeafSize; i++) l[i] = from + i < to ? w.Order[from + i] : -1;
                return me;
            }
            int zMiddle = (z0 + z1) / 2, xMiddle = (x0 + x1) / 2;
            int at = Part(ref w, from, to, axis, axis == 0 ? zMiddle : xMiddle);
            if (at == from || at == to) at = Part(ref w, from, to, 1 - axis, axis == 0 ? xMiddle : zMiddle);
            if (at == from || at == to) at = (from + to) / 2;
            b[5] = Split(ref w, from, at, 1 - axis);
            b[6] = Split(ref w, at, to, 1 - axis);
            return me;
        }

        // Moves the triangles beyond the middle to the end; returns where they begin.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static int Part(ref Work w, int from, int to, int axis, int middle)
        {
            int* order = w.Order, middles = w.Middles;
            for (int i = from; i < to;)
            {
                int me = order[i];
                if (middles[2 * me + axis] <= middle) { i++; continue; }
                order[i] = order[--to];
                order[to] = me;
            }
            return to;
        }

        // Gives a tile's tree what was worked out for it.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static void Plant(IntPtr tree, IntPtr* nodes, int count, int* box, int boxes, int* leaf, int leaves)
        {
            // (a tree from the store is empty, with two empty lists: clearing it would only swap them for two others)
            IntPtr list = *(IntPtr*)(tree + offTreeBoxes), lookup = *(IntPtr*)(tree + offTreeLookup);
            if (*(int*)(tree + offTreeCount) != 0 || *(int*)(tree + offTreeLeaves) != 0 || list == IntPtr.Zero || lookup == IntPtr.Zero || ArraySize(list) != 0 || ArraySize(lookup) != 0)
                ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)(*(IntPtr*)clear))(tree, clear);
            if (count == 0) return;
            ((delegate* unmanaged[Cdecl]<IntPtr, int, IntPtr, void>)(*(IntPtr*)room))(tree, Math.Max(boxes, (int)MathF.Ceiling(count * 2.1f)), room);
            ((delegate* unmanaged[Cdecl]<IntPtr, int, IntPtr, void>)(*(IntPtr*)nodeRoom))(tree, Math.Max(leaves * LeafSize, (int)MathF.Ceiling(count * 1.1f)), nodeRoom);
            list = *(IntPtr*)(tree + offTreeBoxes); lookup = *(IntPtr*)(tree + offTreeLookup);
            Buffer.MemoryCopy(box, (byte*)list + ArrayStart, boxes * BoxInts * 4L, boxes * BoxInts * 4L);
            var slot = (IntPtr*)((byte*)lookup + ArrayStart);
            for (int i = leaves * LeafSize - 1; i >= 0; i--) set(lookup, slot + i, leaf[i] < 0 ? IntPtr.Zero : nodes[leaf[i]]);
            *(int*)(tree + offTreeCount) = boxes;
            *(int*)(tree + offTreeLeaves) = leaves;
        }

        // ---- Making: tiles, triangles, trees, neighbours
        //
        // The game's objects are made and filled in by address: through the mod loader every tile, list and tree would
        // get a wrapper of its own, seven for a tile and 1500 for a piece of terrain. What is made hangs on the list of
        // tiles until a graph takes it. A triangle that belongs to no graph yet can't be walked on (its flags say so),
        // so the pathfinder, which knows of it from its first moment, leaves it alone.

        internal sealed class Built
        {
            internal Plan Plan;
            internal Il2CppReferenceArray<NavmeshTile> Tiles;
            internal AstarPath Active;                      // (kept, so that no other pathfinder can get its address)
            internal IntPtr Astar, All;
            internal int Slot, Created, Linked;
            internal bool TilesDone, LinksDone, Attached;
            internal bool Done => TilesDone && LinksDone;
        }

        internal static Built Begin(Plan plan, AstarPath astar)
        {
            var tiles = new Il2CppReferenceArray<NavmeshTile>(plan.Slots);
            return new Built { Plan = plan, Tiles = tiles, All = tiles.Pointer, Active = astar, Astar = astar.Pointer };
        }

        // Until all tiles are there, or the time is up (a point of the Stopwatch). While the pathfinder's threads wait.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        internal static bool Tiles(Built b, long until)
        {
            var plan = b.Plan;
            IntPtr astar = b.Astar, all = b.All;
            var place = (IntPtr*)((byte*)all + ArrayStart);
            var newNode = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, void>)(*(IntPtr*)construct);
            var newTile = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)(*(IntPtr*)constructTile);
            var claimTree = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)(*(IntPtr*)claim);
            while (b.Slot < plan.Slots)
            {
                int index = b.Slot++, owner = plan.Slot[index];
                if (owner < 0) { set(all, place + index, place[-1 - owner]); continue; }
                Tile* t = plan.Tile + owner;
                var tile = IL2CPP.il2cpp_object_new(tileClass);
                newTile(tile, constructTile);
                set(all, place + index, tile);
                *(int*)(tile + offTileX) = t->X; *(int*)(tile + offTileZ) = t->Z; *(int*)(tile + offTileW) = t->W; *(int*)(tile + offTileD) = t->D;
                var tree = claimTree(claim);
                set(tile, (void*)(tile + offTileTree), tree);
                var corners = List(intArrayClass, t->CornerCount);
                set(tile, (void*)(tile + offTileCorners), corners);
                Buffer.MemoryCopy(plan.Extra + t->Corners, (byte*)corners + ArrayStart, t->CornerCount * 4L, t->CornerCount * 4L);
                var places = List(placeArrayClass, t->PlaceCount);
                set(tile, (void*)(tile + offTilePlaces), places);
                Buffer.MemoryCopy(plan.Extra + t->Places, (byte*)places + ArrayStart, t->PlaceCount * 12L, t->PlaceCount * 12L);
                var local = List(placeArrayClass, t->LocalCount);
                set(tile, (void*)(tile + offTileLocal), local);
                Buffer.MemoryCopy(plan.Extra + t->Local, (byte*)local + ArrayStart, t->LocalCount * 12L, t->LocalCount * 12L);

                int count = t->NodeCount, high = index << TileShift;
                var nodes = List(nodeArrayClass, count);
                set(tile, (void*)(tile + offTileNodes), nodes);
                var item = (IntPtr*)((byte*)nodes + ArrayStart);
                byte* data = plan.Extra + t->Nodes;
                int* corner = (int*)(plan.Extra + t->Corners), position = plan.Position + 3 * t->FirstNode;
                IntPtr* known = plan.Node + t->FirstNode;
                for (int i = 0; i < count; i++, data += NodeBytes, corner += 3, position += 3)
                {
                    var node = IL2CPP.il2cpp_object_new(nodeClass);
                    newNode(node, astar, construct);
                    set(nodes, item + i, node);
                    known[i] = node;
                    b.Created = t->FirstNode + i + 1;
                    *(uint*)(node + offPenalty) = *(uint*)data;
                    int* own = (int*)(node + offCorners), at = (int*)(node + offPosition);
                    own[0] = corner[0] | high; own[1] = corner[1] | high; own[2] = corner[2] | high;
                    at[0] = position[0]; at[1] = position[1]; at[2] = position[2];
                }
                Plant(tree, item, count, plan.Box + BoxInts * t->FirstBox, t->BoxCount, plan.Leaf + LeafSize * t->FirstLeaf, t->LeafCount);
                if (b.Slot < plan.Slots && Stopwatch.GetTimestamp() >= until) return false;
            }
            return b.TilesDone = true;
        }

        // The neighbours, once all triangles are there. Needs nothing of the pathfinder.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        internal static bool Links(Built b, long until)
        {
            var plan = b.Plan;
            IntPtr* known = plan.Node;
            while (b.Linked < plan.Owners)
            {
                Tile* t = plan.Tile + b.Linked++;
                byte* p = plan.Links + t->Links;
                int* target = plan.Target + t->FirstTarget;
                for (int i = 0; i < t->NodeCount; i++)
                {
                    IntPtr node = known[t->FirstNode + i];
                    int n = Next(ref p);
                    void** connections = (void**)(node + offConnections);
                    if (n == -1) { *connections = null; continue; }
                    var array = IL2CPP.il2cpp_array_new_specific(connectionArrayClass, (ulong)n);
                    byte* c = (byte*)array + ArrayStart;
                    for (int j = 0; j < n; j++, c += connectionSize, p += ConnectionBytes)
                    {
                        int other = *target++;
                        set(array, c + offNode, other < 0 ? IntPtr.Zero : known[other]);
                        *(uint*)(c + offCost) = *(uint*)(p + 4);
                        c[offEdge] = p[8];
                    }
                    set(node, connections, array);
                }
                if (b.Linked < plan.Owners && Stopwatch.GetTimestamp() >= until) return false;
            }
            return b.LinksDone = true;
        }

        // Gives it all to its graph: from now on the triangles can be walked on.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        internal static void Attach(Built b, NavmeshBase graph)
        {
            var plan = b.Plan;
            uint graphIndex = graph.graphIndex;
            graph.tileXCount = plan.Width;
            graph.tileZCount = plan.Depth;
            graph.transform = graph.CalculateTransform();
            graph.tiles = b.Tiles;
            TriangleMeshNode.SetNavmeshHolder((int)graphIndex, graph.Cast<INavmeshHolder>());
            IntPtr mesh = graph.Pointer, areas = *(IntPtr*)(b.Astar + offAreas);
            var place = (IntPtr*)((byte*)b.All + ArrayStart);
            var sort = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, void>)(*(IntPtr*)unsorted);
            for (int o = 0; o < plan.Owners; o++)
            {
                Tile* t = plan.Tile + o;
                IntPtr tile = place[t->Slot];
                set(tile, (void*)(tile + offTileGraph), mesh);
                byte* data = plan.Extra + t->Nodes + 4;
                IntPtr* known = plan.Node + t->FirstNode;
                for (int i = 0; i < t->NodeCount; i++, data += NodeBytes)
                {
                    uint* flags = (uint*)(known[i] + offFlags);
                    *flags = graphIndex << GraphShift | (((*flags & Hierarchy) | (*(uint*)data & ~Hierarchy)) & 0xFFFFFF);
                    // (new triangles wait to be sorted into areas; if the pathfinder went through its list meanwhile, they are entered again)
                    if ((*flags & Unsorted) == 0) sort(areas, known[i], unsorted);
                }
            }
            b.Attached = true;
        }

        // What was made and never handed over: the pathfinder forgets the triangles, the rest is garbage.
        internal static void Abandon(Built b)
        {
            int created = b.Created;
            b.Created = 0;
            if (created == 0 || b.Attached) return;
            var astar = AstarPath.active;
            if (astar == null || astar.Pointer != b.Astar) return;         // (another world: its pathfinder went with it)
            var gone = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)(*(IntPtr*)destroy);
            var processor = astar.pathProcessor;
            int pause = processor.Lock(true);
            try
            {
                for (int i = 0; i < created; i++)
                {
                    *(IntPtr*)(b.Plan.Node[i] + offConnections) = IntPtr.Zero;      // (they only know each other)
                    gone(b.Plan.Node[i], destroy);
                }
            }
            finally { processor.Unlock(pause); }
        }

        // ---- AstarSerializer.DeserializeExtraInfo: what the new graph is made of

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

        // Whether it is done. False only before anything was changed.
        internal static bool Contents(AstarSerializer serializer)
        {
            var graphs = serializer.graphs;
            if (graphs == null || graphs.Length != 1) return false;
            var graph = graphs[0];
            var mesh = graph?.TryCast<NavmeshBase>();
            var active = mesh?.active;
            var version = serializer.meta.version;
            if (active == null || version._Major < 4 || (version._Major == 4 && version._Minor < 1)) return false;
            // (a kind of graph that reads its tiles in a way of its own)
            if (*(IntPtr*)IL2CPP.il2cpp_object_get_virtual_method(mesh.Pointer, readTiles) != *(IntPtr*)readTiles) return false;

            var ready = PathPieces.Ready(active);
            if (ready != null) { Attach(ready, mesh); return true; }

            string name = "graph" + serializer.graphIndexInZip[graph];
            var zip = serializer.zip;
            var extra = zip[name + "_extra.binary"];
            var numbers = zip["graph_references.binary"];
            var links = zip[name + "_references.binary"];
            var others = zip["node_link2.binary"];
            if (extra == null || numbers == null || links == null) return false;
            if (others != null && (Open(AstarSerializer.GetBinaryReader(others), out byte* o, out byte* oEnd) == null || oEnd - o < 4 || *(int*)o != 0)) return false;
            var a = Open(AstarSerializer.GetBinaryReader(extra), out byte* e, out byte* eEnd);
            var b = Open(AstarSerializer.GetBinaryReader(numbers), out byte* n, out byte* nEnd);
            var c = Open(AstarSerializer.GetBinaryReader(links), out byte* l, out byte* lEnd);
            if (a == null || b == null || c == null) return false;
            using var plan = Plan.Make(e, eEnd - e, n, nEnd - n, l, lEnd - l);
            if (plan == null) return false;
            var built = Begin(plan, active);
            try
            {
                int holds = Hold(built.Astar);
                try { Tiles(built, long.MaxValue); }
                finally { Release(holds); }
                Links(built, long.MaxValue);
                Attach(built, mesh);
            }
            catch
            {
                Abandon(built);
                throw;
            }
            GC.KeepAlive(a); GC.KeepAlive(b); GC.KeepAlive(c);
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
