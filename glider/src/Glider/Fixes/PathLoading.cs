using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Pathfinding;
using Pathfinding.Ionic.Zip;
using Pathfinding.Serialization;
using MemoryStream = Il2CppSystem.IO.MemoryStream;

namespace Glider.Fixes
{
    // With every piece of terrain the game loads the paths its people walk on: a zip file, unpacked in one go by a
    // routine written in C#, checksum and all. The runtime BepInEx brings along has a native one that gives the same
    // bytes in a fraction of the time. What happens to those bytes then is in PathGraphs.
    //
    // When a piece of terrain goes, its paths are taken apart triangle by triangle: each is removed from the lists of all
    // its neighbours, though they all go too. Here they forget each other first, so only what stays is told.
    public sealed unsafe class PathLoading : Optimization
    {
        public override string Category => "Streaming";
        public override string Name => "FastPathLoading";
        public override string Description => "Load and drop the walking paths that come with every piece of terrain faster.";
        public override string Status => $"{loads} loaded, {(loads == 0 ? 0 : 1000.0 * ticks / Stopwatch.Frequency / loads):0.0} ms each" + (Times ? Parts() : "");

        // For measurements (GLIDER_PATH_TIMES=1): where the time of a piece goes.
        internal static readonly bool Times = Environment.GetEnvironmentVariable("GLIDER_PATH_TIMES") == "1";
        internal static readonly bool HoldLock = Environment.GetEnvironmentVariable("GLIDER_PATH_LOCK") != "0";
        private static long unzipTicks, contentTicks, dropTicks, drops, dropStarted;
        private static string Parts()
        {
            double Ms(long t) => loads == 0 ? 0 : 1000.0 * t / Stopwatch.Frequency / loads;
            string own = stepNames == null ? "" : "; the game's steps: " + string.Join(", ", stepNames.Select((n, i) => $"{n} {Ms(stepTicks[i]):0.00}"));
            return $" (unzip {Ms(unzipTicks):0.00}, contents {Ms(contentTicks):0.00}; {drops} dropped, {(drops == 0 ? 0 : 1000.0 * dropTicks / Stopwatch.Frequency / drops):0.00} ms each" + own + ")";
        }

        private const short Deflate = 8;
        private const int MaxSize = 64 << 20, ObjectHeader = 0x10, ArrayLength = 0x18, ArrayStart = 0x20, GraphShift = 24;

        private static bool active, graphs = true;
        private static long ticks, started;
        private static int loads;
        private static int offTiles, offNodes, offConnections, offFlags, offNode, connectionSize;

        // Whether the graphs are made here (for PathSpread).
        internal static bool Usable => active && graphs;
        // Time the main thread spent on a piece before the game's routine was called.
        internal static void Ahead(long spent) => ticks += spent;

        protected internal override void Apply(GliderPlugin plugin)
        {
            PathGraphs.Prepare();
            offTiles = PathGraphs.Offset<NavmeshBase>("tiles");
            offNodes = PathGraphs.Offset<NavmeshTile>("nodes");
            offConnections = PathGraphs.Offset<MeshNode>("connections");
            offFlags = PathGraphs.Offset<GraphNode>("flags");
            offNode = PathGraphs.Offset<Connection>("node") - ObjectHeader;
            uint align = 0;
            connectionSize = IL2CPP.il2cpp_class_value_size(Il2CppClassPointerStore<Connection>.NativeClassPtr, ref align);
            plugin.Harmony.Patch(AccessTools.Method(typeof(ZipEntry), nameof(ZipEntry.Extract), new[] { typeof(Il2CppSystem.IO.Stream) }),
                                 new HarmonyMethod(typeof(PathLoading), nameof(BeforeExtract)));
            plugin.Harmony.Patch(AccessTools.Method(typeof(NavmeshBase), nameof(NavmeshBase.OnDestroy)),
                                 new HarmonyMethod(typeof(PathLoading), nameof(BeforeDrop)), finalizer: new HarmonyMethod(typeof(PathLoading), nameof(AfterDrop)));
            GliderDriver.OnUpdate(this, () => PathGraphs.Release(0));       // (nothing stays locked beyond a frame, whatever happens)
            plugin.Harmony.Patch(AccessTools.Method(typeof(AstarData), nameof(AstarData.DeserializeGraphsAdditive)),
                                 new HarmonyMethod(typeof(PathLoading), nameof(BeforeLoad)), new HarmonyMethod(typeof(PathLoading), nameof(AfterLoad)));
            plugin.Harmony.Patch(AccessTools.Method(typeof(AstarData), nameof(AstarData.DeserializeGraphsPartAdditive)),
                                 new HarmonyMethod(typeof(PathLoading), nameof(BeforeAdding)), new HarmonyMethod(typeof(PathLoading), nameof(AfterAdding)));
            plugin.Harmony.Patch(AccessTools.Method(typeof(AstarSerializer), nameof(AstarSerializer.DeserializeExtraInfo), Type.EmptyTypes),
                                 new HarmonyMethod(typeof(PathLoading), nameof(BeforeContents)));
            plugin.Harmony.Patch(AccessTools.Method(typeof(NavmeshBase), nameof(NavmeshBase.GetNodes), new[] { typeof(Il2CppSystem.Action<GraphNode>) }),
                                 new HarmonyMethod(typeof(PathLoading), nameof(BeforeNumbering)));
            if (!Times) return;
            // What the game's own steps take, for the status line.
            var steps = new (string name, System.Reflection.MethodBase method)[]
            {
                ("pause", AccessTools.Method(typeof(AstarPath), nameof(AstarPath.PausePathfinding))),
                ("open", AccessTools.Method(typeof(AstarSerializer), nameof(AstarSerializer.OpenDeserialize))),
                ("settings", AccessTools.Method(typeof(AstarSerializer), nameof(AstarSerializer.DeserializeGraphs))),
                ("after", AccessTools.Method(typeof(AstarSerializer), nameof(AstarSerializer.PostDeserialization))),
                ("areas", AccessTools.Method(typeof(HierarchicalGraph), nameof(HierarchicalGraph.RecalculateIfNecessary))),
                ("close", AccessTools.Method(typeof(AstarSerializer), nameof(AstarSerializer.CloseDeserialize))),
                ("check", AccessTools.Method(typeof(AstarPath), nameof(AstarPath.VerifyIntegrity))),
                ("shortcuts", AccessTools.Method(typeof(AstarData), nameof(AstarData.UpdateShortcuts))),
            };
            stepNames = new string[steps.Length]; stepTicks = new long[steps.Length]; stepStarted = new long[steps.Length];
            for (int i = 0; i < steps.Length; i++)
            {
                stepNames[i] = steps[i].name;
                if (steps[i].method == null) { stepNames[i] += "?"; continue; }
                stepOf[steps[i].method] = i;
                plugin.Harmony.Patch(steps[i].method, new HarmonyMethod(typeof(PathLoading), nameof(BeforeStep)), new HarmonyMethod(typeof(PathLoading), nameof(AfterStep)));
            }
        }

        private static readonly Dictionary<System.Reflection.MethodBase, int> stepOf = new Dictionary<System.Reflection.MethodBase, int>();
        private static string[] stepNames;
        private static long[] stepTicks, stepStarted;
        private static bool loading;
        private static void BeforeStep(System.Reflection.MethodBase __originalMethod) { if (loading && stepOf.TryGetValue(__originalMethod, out int i)) stepStarted[i] = Stopwatch.GetTimestamp(); }
        private static void AfterStep(System.Reflection.MethodBase __originalMethod)
        {
            if (loading && stepOf.TryGetValue(__originalMethod, out int i) && stepStarted[i] != 0) { stepTicks[i] += Stopwatch.GetTimestamp() - stepStarted[i]; stepStarted[i] = 0; }
        }

        protected override void Switched(bool on) => active = on;

        private static bool BeforeExtract(ZipEntry __instance, Il2CppSystem.IO.Stream stream)
        {
            if (!active) return true;
            long t0 = Times ? Stopwatch.GetTimestamp() : 0;
            try { return !(Unpacked(__instance, stream) || Unpack(__instance, stream)); }
            catch (Exception e)
            {
                active = false;
                GliderPlugin.Instance.Log.LogWarning($"FastPathLoading: the game's own routine takes over ({e.Message})");
                stream.SetLength(0);
                return true;
            }
            finally { if (Times) unzipTicks += Stopwatch.GetTimestamp() - t0; }
        }

        // What another thread unpacked ahead of time (PathSpread).
        private static bool Unpacked(ZipEntry entry, Il2CppSystem.IO.Stream stream)
        {
            if (!PathPieces.Handing || !PathPieces.Unpacked(entry.FileName, out byte* data, out int size)) return false;
            var target = stream?.TryCast<MemoryStream>();
            if (target == null || !target._expandable || target._length != 0 || size <= 0 || size != entry._UncompressedSize) return false;
            target.SetLength(size);
            Buffer.MemoryCopy(data, Data(target._buffer), size, size);
            target._position = size;            // as if it had been written
            return true;
        }

        // Only what the game really has: deflated, not encrypted, from memory to memory.
        private static bool Unpack(ZipEntry entry, Il2CppSystem.IO.Stream stream)
        {
            if (entry._CompressionMethod_FromZipFile != Deflate || entry._Encryption_FromZipFile != EncryptionAlgorithm.None) return false;
            var archive = entry.ArchiveStream?.TryCast<MemoryStream>();
            var target = stream?.TryCast<MemoryStream>();
            if (archive == null || target == null || !target._expandable || target._length != 0) return false;
            long start = entry.FileDataPosition, packed = entry._CompressedFileDataSize, size = entry._UncompressedSize;
            if (size <= 0 || size > MaxSize || start < 0 || packed <= 0 || start + packed > archive._length) return false;

            target.SetLength(size);
            byte* to = Data(target._buffer);
            using var input = new UnmanagedMemoryStream(Data(archive._buffer) + archive._origin + start, packed);
            using var inflate = new DeflateStream(input, CompressionMode.Decompress);
            int done = 0;
            while (done < size)
            {
                int n = inflate.Read(new Span<byte>(to + done, (int)size - done));
                if (n <= 0) break;
                done += n;
            }
            if (done != size) { target.SetLength(0); return false; }
            target._position = done;            // as if it had been written
            return true;
        }

        private static void BeforeLoad() { loading = true; started = Stopwatch.GetTimestamp(); }

        private static void AfterLoad(AstarData __instance)
        {
            PathGraphs.Loaded(__instance);
            ticks += Stopwatch.GetTimestamp() - started;
            loads++;
            loading = false;
        }

        private static void BeforeAdding(AstarData __instance, AstarSerializer sr) => Try(() => { PathGraphs.Adding(__instance, sr); return true; });
        private static void AfterAdding(AstarData __instance) => PathGraphs.Added(__instance);
        private static bool BeforeContents(AstarSerializer __instance)
        {
            long t0 = Stopwatch.GetTimestamp();
            bool done = Try(() => PathGraphs.Contents(__instance));
            contentTicks += Stopwatch.GetTimestamp() - t0;
            return !done;
        }
        private static bool BeforeNumbering(NavmeshBase __instance) => !PathGraphs.Numbered(__instance);

        // Whether it is done. If not, the game's own code starts from the beginning.
        private static bool Try(Func<bool> work)
        {
            if (!active || !graphs) return false;
            try { return work(); }
            catch (Exception e)
            {
                graphs = false;
                GliderPlugin.Instance.Log.LogWarning($"FastPathLoading: the game's own routine takes over ({e})");
                return false;
            }
        }

        // Runs while the game keeps its path finding threads waiting.
        private static void AfterDrop()
        {
            PathGraphs.Release(dropHolds);
            dropTicks += Stopwatch.GetTimestamp() - dropStarted; drops++;
        }
        private static int dropHolds;

        private static void BeforeDrop(NavmeshBase __instance)
        {
            dropStarted = Stopwatch.GetTimestamp();
            dropHolds = int.MaxValue;
            if (!active) return;
            uint graph = __instance.graphIndex;
            var tiles = *(IntPtr*)(__instance.Pointer + offTiles);
            for (int t = Length(tiles) - 1; t >= 0; t--)
            {
                var tile = Item(tiles, t);
                var nodes = tile == IntPtr.Zero ? IntPtr.Zero : *(IntPtr*)(tile + offNodes);
                for (int n = Length(nodes) - 1; n >= 0; n--)
                {
                    var node = Item(nodes, n);
                    if (node == IntPtr.Zero || !OnlyWithin(*(IntPtr*)(node + offConnections), graph)) continue;
                    *(IntPtr*)(node + offConnections) = IntPtr.Zero;
                }
            }
            // (every tile gives its tree and the tree's two lists back to the pathfinder's stores: five locks each)
            dropHolds = PathGraphs.Hold(__instance.active?.Pointer ?? IntPtr.Zero);
        }

        // Whether all of a triangle's neighbours belong to the graph that goes.
        private static bool OnlyWithin(IntPtr connections, uint graph)
        {
            for (int i = Length(connections) - 1; i >= 0; i--)
            {
                var other = *(IntPtr*)(connections + ArrayStart + i * connectionSize + offNode);
                if (other == IntPtr.Zero || *(uint*)(other + offFlags) >> GraphShift != graph) return false;
            }
            return true;
        }

        // Arrays of the game.
        private static int Length(IntPtr array) => array == IntPtr.Zero ? 0 : *(int*)(array + ArrayLength);
        private static IntPtr Item(IntPtr array, int i) => *(IntPtr*)(array + ArrayStart + i * sizeof(IntPtr));
        private static byte* Data(Il2CppStructArray<byte> array) => (byte*)array.Pointer + ArrayStart;
    }
}
