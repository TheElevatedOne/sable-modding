using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using GameTemplate.Promises;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace Glider.Fixes
{
    // The walking paths of a piece of terrain arrive as a file, and the game makes them out of it on the spot: 2 to 15 ms
    // in one frame even with FastPathLoading, three or four frames in a row whenever new terrain comes into range.
    //
    // Here the file is held back for a few frames. Another thread unpacks and reads it. The main thread makes the tiles
    // and triangles a few at a time, a fixed share of a frame, while they belong to no graph yet; then the game's own
    // routine runs as if the file had arrived a moment ago, and only has to take what is there. The game waits for the
    // paths as it waits for the file itself: the step that comes after them starts when they are in.
    //
    // Behind a loading screen nothing is spread, and a piece that is needed at once (its terrain goes again, the fix is
    // switched off, a second has passed) is finished on the spot.
    public sealed class PathSpread : Optimization
    {
        public override string Category => "Streaming";
        public override string Name => "SpreadPathLoading";
        public override string Description => "Make the walking paths of new terrain over several frames instead of in one. Needs FastPathLoading.";
        public override string Status => PathPieces.Status;

        protected internal override void Apply(GliderPlugin plugin)
        {
            var place = typeof(AbstractTerrainContainer);
            var arrival = place.GetMethods(AccessTools.all).FirstOrDefault(m => m.Name.Contains("LoadNavMesh") && m.Name.Contains("b__")
                && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(TextAsset));
            var asking = AccessTools.Method(place, nameof(AbstractTerrainContainer.LoadNavMesh));
            var leaving = AccessTools.Method(place, nameof(AbstractTerrainContainer.UnloadNavMesh));
            if (arrival == null || asking == null || leaving == null || asking.ReturnType != typeof(IPromise))
                throw new InvalidOperationException("the game loads its walking paths in another way");
            PathPieces.Arrive = (Action<AbstractTerrainContainer, TextAsset>)Delegate.CreateDelegate(typeof(Action<AbstractTerrainContainer, TextAsset>), arrival);
            plugin.Harmony.Patch(arrival, new HarmonyMethod(typeof(PathSpread), nameof(BeforeArrival)));
            plugin.Harmony.Patch(asking, postfix: new HarmonyMethod(typeof(PathSpread), nameof(AfterAsking)));
            plugin.Harmony.Patch(leaving, new HarmonyMethod(typeof(PathSpread), nameof(BeforeLeaving)));
            GliderDriver.OnUpdate(this, PathPieces.Tick);
        }

        protected override void Switched(bool on)
        {
            PathPieces.On = on;
            if (!on) PathPieces.Finish();
        }

        // For tests: loads one archive of walking paths the way this fix does it, in slices of so many ms, with
        // `between` called after each slice. With `abandon` it stops after the second slice and gives up what it made.
        // Returns the number of slices.
        public static int LoadForTest(Pathfinding.AstarData data, Il2CppStructArray<byte> packed, double sliceMs, Action between, bool abandon) =>
            PathPieces.Load(data, packed, sliceMs, between, abandon);

        // The file is there: the game is about to make the paths out of it.
        private static bool BeforeArrival(AbstractTerrainContainer __instance, TextAsset t)
        {
            try { return !PathPieces.Defer(__instance, t); }
            catch (Exception e)
            {
                GliderPlugin.Instance.Log.LogWarning("SpreadPathLoading: " + e);
                return true;
            }
        }

        // What the game waits for before it goes on with the terrain: now the paths too.
        private static void AfterAsking(AbstractTerrainContainer __instance, ref IPromise __result)
        {
            if (!PathPieces.On || __result == null) return;
            try
            {
                IntPtr place = __instance.Pointer;
                PathPieces.Asked(place);
                __result = __result.Then(DelegateSupport.ConvertDelegate<Il2CppSystem.Func<IPromise>>(new Func<IPromise>(() => PathPieces.Gate(place))));
            }
            catch (Exception e) { GliderPlugin.Instance.Log.LogWarning("SpreadPathLoading: " + e); }
        }

        // The terrain goes: its paths have to be there to go with it.
        private static void BeforeLeaving(AbstractTerrainContainer __instance)
        {
            try { PathPieces.Finish(__instance.Pointer); }
            catch (Exception e) { GliderPlugin.Instance.Log.LogWarning("SpreadPathLoading: " + e); }
        }
    }

    internal static unsafe class PathPieces
    {
        private const double Share = 0.25, LeastMs = 0.5, MostMs = 2.0;     // of a frame, for the pieces that are being made
        private const int MaxSize = 64 << 20;

        internal sealed class Piece
        {
            internal AbstractTerrainContainer Container;
            internal IntPtr Place;
            internal TextAsset File;
            internal Il2CppStructArray<byte> Packed;            // (kept while the other thread reads it)
            internal Promise Waiting;                           // what the game waits for
            internal Task Reading;
            internal Dictionary<string, (IntPtr data, int size)> Entries;
            internal PathGraphs.Plan Plan;
            internal PathGraphs.Built Built;
            internal long Since, Spent, Longest;
            internal int Frames, Busy, Pause = -1;
            internal Pathfinding.PathProcessor Processor;       // whose threads rest for this piece
            internal bool Made, Handed;
        }

        internal static bool On;
        internal static Action<AbstractTerrainContainer, TextAsset> Arrive;
        private static readonly List<Piece> pieces = new List<Piece>();
        private static readonly HashSet<IntPtr> asked = new HashSet<IntPtr>();     // whose next step waits for its paths
        private static Piece current;
        private static float usual = 1f / 60f;
        private static int spread, plain, frames, unread, busy;
        private static long spent, longest, handing, longestHanding;

        internal static string Status =>
            $"{spread} in {(spread == 0 ? 0 : (double)frames / spread):0.0} frames each: {(spread == 0 ? 0 : 1000.0 * spent / Stopwatch.Frequency / spread):0.0} ms of work, " +
            $"{1000.0 * longest / Stopwatch.Frequency:0.0} ms at most in one frame" +
            (PathLoading.Times ? $" (handing over {(spread == 0 ? 0 : 1000.0 * handing / Stopwatch.Frequency / spread):0.00} ms, {1000.0 * longestHanding / Stopwatch.Frequency:0.0} at most)" : "") +
            $"; {plain} at once" + (unread > 0 ? $", {unread} read by the game itself" : "") +
            (busy > 0 ? $", {busy} times the pathfinder was busy" : "") +
            (pieces.Count > 0 ? $"; {pieces.Count} under way" : "");

        // Whether the game's routine is running for a piece that was held back.
        internal static bool Handing => current != null;

        // A file of the archive that is being read, unpacked ahead of time.
        internal static bool Unpacked(string name, out byte* data, out int size)
        {
            data = null; size = 0;
            var entries = current?.Entries;
            if (entries == null || name == null || !entries.TryGetValue(name, out var entry)) return false;
            data = (byte*)entry.data; size = entry.size;
            return true;
        }

        // The tiles and triangles made ahead of time for the graph that is being read, if they are complete.
        internal static PathGraphs.Built Ready(AstarPath active)
        {
            var built = current?.Built;
            return built != null && built.Done && !built.Attached && built.Astar == active.Pointer ? built : null;
        }

        // Whether the file is held back. If not, the game goes on with it right away.
        internal static bool Defer(AbstractTerrainContainer container, TextAsset file)
        {
            if (current != null) return false;
            // (only where the game was told to wait: or the terrain's next step would run before its paths are there)
            if (!asked.Remove(container.Pointer) || !On || !PathLoading.Usable || Hurry() || AstarPath.active == null || file == null) return false;
            var packed = file.bytes;
            if (packed == null || packed.Length < 22) return false;
            var piece = new Piece { Container = container, Place = container.Pointer, File = file, Packed = packed, Since = Stopwatch.GetTimestamp() };
            piece.Waiting = Promise.Create();
            byte* data = (byte*)packed.Pointer + 0x20;
            int size = packed.Length;
            piece.Reading = Task.Run(() => Read(piece, data, size));
            pieces.Add(piece);
            return true;
        }

        // The game asks for the paths of a piece of terrain.
        internal static void Asked(IntPtr place) => asked.Add(place);

        // What the terrain's next step waits for. Never fails: the game would stop loading terrain for good.
        internal static IPromise Gate(IntPtr place)
        {
            try
            {
                asked.Remove(place);
                foreach (var piece in pieces)
                    if (piece.Place == place && !piece.Handed) return piece.Waiting.Cast<IPromise>();
            }
            catch (Exception e) { GliderPlugin.Instance.Log.LogWarning("SpreadPathLoading: " + e); }
            return Promise.Resolved(null);
        }

        // ---- On another thread: nothing of the game is touched but the bytes of the file

        private static void Read(Piece piece, byte* packed, int size)
        {
            var entries = new Dictionary<string, (IntPtr data, int size)>(8);
            try
            {
                using var stream = new UnmanagedMemoryStream(packed, size);
                using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
                foreach (var entry in archive.Entries)
                {
                    long length = entry.Length;
                    if (length < 0 || length > MaxSize) throw new InvalidDataException($"a file of {length} bytes");
                    byte* to = (byte*)NativeMemory.Alloc((nuint)Math.Max(length, 1));
                    entries[entry.FullName] = ((IntPtr)to, (int)length);
                    using var from = entry.Open();
                    int done = 0;
                    while (done < length)
                    {
                        int n = from.Read(new Span<byte>(to + done, (int)length - done));
                        if (n <= 0) break;
                        done += n;
                    }
                    if (done != length) throw new InvalidDataException("a file ends early");
                }
            }
            catch
            {
                Free(entries);
                throw;
            }
            piece.Entries = entries;

            // The one graph of the archive, if all of it is what the game writes.
            string extra = null;
            foreach (var name in entries.Keys)
                if (name.StartsWith("graph", StringComparison.Ordinal) && name.EndsWith("_extra.binary", StringComparison.Ordinal))
                {
                    if (extra != null) return;
                    extra = name;
                }
            if (extra == null) return;
            string graph = extra.Substring(0, extra.Length - "_extra.binary".Length);
            if (!entries.TryGetValue("graph_references.binary", out var numbers) || !entries.TryGetValue(graph + "_references.binary", out var links)) return;
            if (entries.TryGetValue("node_link2.binary", out var others) && (others.size < 4 || *(int*)others.data != 0)) return;
            var tiles = entries[extra];
            piece.Plan = PathGraphs.Plan.Make((byte*)tiles.data, tiles.size, (byte*)numbers.data, numbers.size, (byte*)links.data, links.size);
        }

        private static void Free(Dictionary<string, (IntPtr data, int size)> entries)
        {
            if (entries == null) return;
            foreach (var entry in entries.Values) NativeMemory.Free((void*)entry.data);
            entries.Clear();
        }

        // ---- On the main thread, every frame

        internal static void Tick()
        {
            float delta = Time.unscaledDeltaTime;
            usual += (Math.Min(delta, usual * 1.5f) - usual) * 0.1f;
            if (pieces.Count > 0) Advance(pieces[0], Hurry());
        }

        // All of them, at once.
        internal static void Finish()
        {
            while (pieces.Count > 0) Advance(pieces[0], true);
        }

        // The piece of this terrain, and those before it.
        internal static void Finish(IntPtr place)
        {
            if (current != null) return;
            int at = pieces.FindIndex(p => p.Place == place);
            for (; at >= 0 && pieces.Count > 0; at--) Advance(pieces[0], true);
        }

        private static void Advance(Piece piece, bool hurry)
        {
            try
            {
                long start = Stopwatch.GetTimestamp();
                hurry |= start - piece.Since > Stopwatch.Frequency;
                if (!piece.Reading.IsCompleted)
                {
                    if (!hurry) return;
                    try { piece.Reading.Wait(); } catch { }
                }
                if (!piece.Made)
                {
                    if (piece.Reading.IsFaulted && piece.Entries == null && unread++ == 0)
                        GliderPlugin.Instance.Log.LogDebug("SpreadPathLoading: a file is left to the game (" + piece.Reading.Exception?.InnerException?.Message + ")");
                    long until = hurry ? long.MaxValue : start + (long)(Math.Clamp(usual * 1000.0 * Share, LeastMs, MostMs) * Stopwatch.Frequency / 1000.0);
                    try { piece.Made = Make(piece, until); }
                    catch (Exception e)
                    {
                        GliderPlugin.Instance.Log.LogWarning("SpreadPathLoading: the paths of a piece of terrain are made at once (" + e + ")");
                        Drop(piece);
                        piece.Made = true;
                    }
                    long took = Stopwatch.GetTimestamp() - start;
                    piece.Spent += took; piece.Frames++;
                    if (took > piece.Longest) piece.Longest = took;
                    if (!hurry) return;                         // (handed over in a frame of its own)
                    if (!piece.Made) { Drop(piece); piece.Made = true; }
                }
            }
            catch (Exception e)
            {
                GliderPlugin.Instance.Log.LogWarning("SpreadPathLoading: " + e);
                try { Drop(piece); } catch { }
            }
            HandOver(piece);
        }

        // A share of the tiles, triangles and neighbours. Whether all are there.
        private static bool Make(Piece piece, long until)
        {
            if (piece.Plan == null) return true;                // (unfamiliar: the game reads it itself)
            var astar = AstarPath.active;
            var built = piece.Built;
            if (astar == null || !PathLoading.Usable || (built != null && built.Astar != astar.Pointer)) { Drop(piece); return true; }
            if (built == null) built = piece.Built = PathGraphs.Begin(piece.Plan, astar);
            if (!built.TilesDone)
            {
                // As the game does around its own routine: the pathfinder's threads rest while triangles are made. If
                // one of them is busy with a path right now, that takes a wait of a millisecond or more: then rather
                // in the next frame. They rest until the piece is handed over: letting them go wakes all of them, and
                // once per piece is what the game does too.
                if (piece.Pause < 0)
                {
                    var processor = astar.pathProcessor;
                    bool wait = until == long.MaxValue || piece.Busy >= 2;
                    int pause = processor.Lock(wait);
                    bool resting;
                    try { resting = wait || processor.queue.AllReceiversBlocked; }
                    catch { processor.Unlock(pause); throw; }
                    if (!resting) { processor.Unlock(pause); piece.Busy++; busy++; return false; }
                    piece.Busy = 0; piece.Processor = processor; piece.Pause = pause;
                }
                try
                {
                    int holds = PathGraphs.Hold(built.Astar);
                    try { PathGraphs.Tiles(built, until); }
                    finally { PathGraphs.Release(holds); }
                }
                finally { if (PerSlice) Resume(piece); }
                if (!built.TilesDone || Stopwatch.GetTimestamp() >= until) return false;
            }
            return PathGraphs.Links(built, until);
        }

        // For measurements (GLIDER_PATH_PAUSE=slice): the pathfinder's threads go on after every portion.
        private static readonly bool PerSlice = Environment.GetEnvironmentVariable("GLIDER_PATH_PAUSE") == "slice";

        // The pathfinder's threads go on.
        private static void Resume(Piece piece)
        {
            if (piece.Pause < 0) return;
            int pause = piece.Pause;
            var processor = piece.Processor;
            piece.Pause = -1; piece.Processor = null;
            try { processor.Unlock(pause); }
            catch (Exception e) { GliderPlugin.Instance.Log.LogWarning("SpreadPathLoading: " + e.Message); }
        }

        // Nothing of the piece is used: the game makes it all itself.
        private static void Drop(Piece piece)
        {
            var built = piece.Built;
            piece.Built = null;
            try { if (built != null) PathGraphs.Abandon(built); }
            finally
            {
                Resume(piece);
                piece.Plan?.Dispose();      // (after the triangles are forgotten: their addresses are in there)
                piece.Plan = null;
            }
        }

        // The game's routine, for the file that was held back.
        private static void HandOver(Piece piece)
        {
            if (piece.Handed) return;
            piece.Handed = true;
            pieces.Remove(piece);
            long start = Stopwatch.GetTimestamp();
            current = piece;
            try { Arrive(piece.Container, piece.File); }
            catch (Exception e) { GliderPlugin.Instance.Log.LogWarning("SpreadPathLoading: the game's routine for walking paths failed (" + e.Message + ")"); }
            finally { current = null; Resume(piece); }
            long took = Stopwatch.GetTimestamp() - start;
            bool used = piece.Built != null && piece.Built.Attached;
            if (piece.Built != null && !used)
            {
                try { PathGraphs.Abandon(piece.Built); }
                catch (Exception e) { GliderPlugin.Instance.Log.LogWarning("SpreadPathLoading: " + e); }
            }
            if (used)
            {
                spread++; frames += piece.Frames + 1; spent += piece.Spent + took;
                handing += took; longestHanding = Math.Max(longestHanding, took);
                longest = Math.Max(longest, Math.Max(piece.Longest, took));
            }
            else plain++;
            PathLoading.Ahead(piece.Spent);
            piece.Plan?.Dispose();
            Free(piece.Entries);
            piece.Plan = null; piece.Built = null; piece.Entries = null; piece.Packed = null; piece.File = null; piece.Container = null;
            var waiting = piece.Waiting;
            piece.Waiting = null;
            try { waiting?.Resolve(null); }
            catch (Exception e) { GliderPlugin.Instance.Log.LogWarning("SpreadPathLoading: " + e); }
        }

        // A screen that hides the world while it is put together: no reason to take one's time.
        private static bool Hurry()
        {
            try
            {
                var screen = GameTemplate.GameManagerCore.LoadingScreen;
                return screen != null && screen.CurrentState != GameTemplate.EAnimateOnOffState.Off;
            }
            catch { return false; }
        }

        // ---- For tests: one archive, made in slices of so many triangles' worth of time, with something in between

        internal static int Load(Pathfinding.AstarData data, Il2CppStructArray<byte> packed, double sliceMs, Action between, bool abandon)
        {
            var piece = new Piece { Packed = packed, Since = Stopwatch.GetTimestamp() };
            Read(piece, (byte*)packed.Pointer + 0x20, packed.Length);
            if (piece.Plan == null) throw new InvalidOperationException("the archive is not familiar");
            int slices = 0;
            while (!piece.Made)
            {
                long until = sliceMs <= 0 ? long.MaxValue : Stopwatch.GetTimestamp() + (long)(sliceMs * Stopwatch.Frequency / 1000.0);
                piece.Made = Make(piece, until);
                slices++;
                if (!piece.Made) between?.Invoke();
                if (abandon && slices == 2) break;
            }
            if (abandon)
            {
                Drop(piece);
                Free(piece.Entries);
                return slices;
            }
            current = piece;
            try { data.DeserializeGraphsAdditive(packed); }
            finally { current = null; Resume(piece); }
            bool used = piece.Built != null && piece.Built.Attached;
            if (piece.Built != null && !used) PathGraphs.Abandon(piece.Built);
            piece.Plan?.Dispose();
            Free(piece.Entries);
            if (!used) throw new InvalidOperationException("what was made ahead was not used");
            return slices;
        }
    }
}
