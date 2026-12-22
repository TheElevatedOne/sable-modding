using System;
using System.Collections.Generic;
using System.Diagnostics;
using BepInEx.Configuration;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Glider.Fixes
{
    // Sable's scenery is built from thousands of small separate MeshRenderers (the crashed ship in the first camp
    // alone is ~580 pieces), none marked static, so Unity never batches them. Every piece costs its own draw call
    // in each pass (depth prepass, G-buffer, shadows): ~3000 draw calls a frame, which pins the render thread at
    // ~8.5 ms whatever the GPU - the reason a fast PC runs the game about as fast as an old one.
    //
    // Fix: once a scene has settled, merge scenery that doesn't move into one mesh per material per world cell
    // and hide the original renderers (their GameObjects, colliders and scripts stay untouched). A watcher undoes
    // a cell's merge the moment the game moves, hides, shows or destroys any of its pieces, so quest objects and
    // animated parts keep working.
    public sealed class MeshMerge : Optimization
    {
        public override string Category => "Rendering";
        public override string Name => "MergeStaticScenery";
        public override string Description =>
            "Merge non-moving scenery into fewer meshes to cut draw calls (the game's main CPU bottleneck).";

        private ConfigEntry<float> cellSize, settleSeconds;
        private ConfigEntry<int> minPieces;

        // Lets test tools switch merging off and on at runtime (off = everything unmerged).
        public static bool Active = true;
        public static int MergedRenderers, MergedMeshes, Unmerged;

        private sealed class Member
        {
            public MeshRenderer Renderer;
            public Transform Transform;
            public GameObject GameObject;
            public Matrix4x4 Matrix;
        }

        private sealed class Group
        {
            public readonly List<Member> Members = new List<Member>();
            public GameObject Merged;
            public Mesh Mesh;
        }

        private readonly Dictionary<int, float> sceneSeen = new Dictionary<int, float>();
        private readonly HashSet<int> sceneDone = new HashSet<int>();
        private readonly List<Group> groups = new List<Group>();
        private readonly HashSet<int> mergedIds = new HashSet<int>();
        private float nextScan, nextCheck;
        private int checkCursor;
        private GliderPlugin plugin;

        protected override void BindSettings(ConfigFile config)
        {
            cellSize = config.Bind(Category, "MergeCellSize", 48f, "Size (m) of the world cells scenery is merged in. Bigger = fewer draw calls, coarser culling.");
            settleSeconds = config.Bind(Category, "MergeSettleSeconds", 6f, "Seconds a scene must be loaded before its scenery is merged.");
            minPieces = config.Bind(Category, "MergeMinPieces", 3, "Merge only when at least this many pieces share a material in a cell.");
        }

        protected internal override void Apply(GliderPlugin plugin)
        {
            this.plugin = plugin;
            GliderDriver.OnUpdate(Tick);
        }

        private void Tick()
        {
            try
            {
                float now = Time.realtimeSinceStartup;
                if (!Active) { if (groups.Count > 0) UnmergeAll(); return; }
                if (now >= nextScan) { nextScan = now + 1f; ScanScenes(now); }
                RunJobs();
                if (now >= nextCheck) { nextCheck = now + 0.1f; CheckSome(); }
            }
            catch (Exception e) { plugin.Log.LogError("MeshMerge: " + e); Active = false; }
        }

        private void ScanScenes(float now)
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;
                int h = scene.handle;
                if (sceneDone.Contains(h)) continue;
                if (!sceneSeen.TryGetValue(h, out var seen)) { sceneSeen[h] = now; continue; }
                if (now - seen < settleSeconds.Value) continue;
                sceneDone.Add(h);
                jobs.Enqueue(MergeScene(scene));
            }
        }

        // A renderer qualifies if nothing about it suggests it can move, animate or change per object.
        private static bool Eligible(MeshRenderer r, out Mesh mesh)
        {
            mesh = null;
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) return false;
            if (r.HasPropertyBlock()) return false;
            var mf = r.GetComponent<MeshFilter>();
            if (mf == null) return false;
            mesh = mf.sharedMesh;
            if (mesh == null || !mesh.isReadable) return false;
            if (r.GetComponentInParent<Animator>() != null || r.GetComponentInParent<Animation>() != null) return false;
            if (r.GetComponentInParent<Rigidbody>() != null || r.GetComponentInParent<LODGroup>() != null) return false;
            if (r.GetComponent<ParticleSystem>() != null) return false;
            return true;
        }

        // Merging runs in slices of at most MergeBudgetMs per frame (it used to do a whole scene in one frame:
        // spikes up to 270 ms in a recorded drive).
        private readonly Queue<IEnumerator<bool>> jobs = new Queue<IEnumerator<bool>>();
        private readonly Stopwatch budget = new Stopwatch();
        private bool OverBudget => budget.Elapsed.TotalMilliseconds >= 1.0;

        private void RunJobs()
        {
            budget.Restart();
            while (jobs.Count > 0 && !OverBudget)
            {
                var job = jobs.Peek();
                bool more;
                try { more = job.MoveNext(); }
                catch (Exception e) { plugin.Log.LogError("MeshMerge job: " + e); more = false; }
                if (!more) jobs.Dequeue();
                else if (OverBudget) break;
            }
        }

        private IEnumerator<bool> MergeScene(Scene scene)
        {
            var buckets = new Dictionary<string, Group>();
            var keyMats = new Dictionary<string, (Material mat, int layer, ShadowCastingMode shadows, bool receive)>();
            var subs = new Dictionary<Member, List<int>>();
            int eligible = 0;
            float cell = Mathf.Max(4f, cellSize.Value);
            foreach (var root in scene.GetRootGameObjects())
            {
                if (OverBudget) yield return true;
                if (root == null || !scene.isLoaded) yield break;
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if (OverBudget) { yield return true; if (!scene.isLoaded) yield break; }
                    if (mergedIds.Contains(r.GetInstanceID()) || !Eligible(r, out var mesh)) continue;
                    var mats = r.sharedMaterials;
                    if (mats == null || mats.Length == 0) continue;
                    eligible++;
                    var t = r.transform;
                    var c = r.bounds.center;
                    var cellKey = $"{Mathf.FloorToInt(c.x / cell)},{Mathf.FloorToInt(c.y / cell)},{Mathf.FloorToInt(c.z / cell)}";
                    var m = new Member { Renderer = r, Transform = t, GameObject = r.gameObject, Matrix = t.localToWorldMatrix };
                    for (int s = 0; s < mats.Length && s < mesh.subMeshCount; s++)
                    {
                        var mat = mats[s];
                        if (mat == null) continue;
                        var key = $"{cellKey}|{mat.GetInstanceID()}|{r.gameObject.layer}|{(int)r.shadowCastingMode}|{r.receiveShadows}";
                        if (!buckets.TryGetValue(key, out var g)) { buckets[key] = g = new Group(); keyMats[key] = (mat, r.gameObject.layer, r.shadowCastingMode, r.receiveShadows); }
                        g.Members.Add(m);
                        if (!subs.TryGetValue(m, out var list)) subs[m] = list = new List<int>();
                        list.Add(s);
                    }
                }
            }

            // A renderer is hidden only if every one of its submeshes ends up in a merged group.
            var mergedSubs = new Dictionary<Member, int>();
            var built = new List<(string key, Group g)>();
            foreach (var kv in buckets)
            {
                if (kv.Value.Members.Count < Math.Max(2, minPieces.Value)) continue;
                built.Add((kv.Key, kv.Value));
                foreach (var m in kv.Value.Members) mergedSubs[m] = mergedSubs.TryGetValue(m, out var n) ? n + 1 : 1;
            }

            int pieces = 0, meshes = 0;
            foreach (var (key, g) in built)
            {
                if (OverBudget) yield return true;
                if (!scene.isLoaded) yield break;
                // Drop members whose renderer went away while we were slicing.
                g.Members.RemoveAll(m => m.Renderer == null || !m.Renderer.enabled || !m.GameObject.activeInHierarchy || m.Transform.localToWorldMatrix != m.Matrix);
                // Drop members whose other submeshes stay unmerged: hiding them would hide those too.
                g.Members.RemoveAll(m => mergedSubs[m] != subs[m].Count);
                if (g.Members.Count < Math.Max(2, minPieces.Value)) continue;
                var info = keyMats[key];
                var combine = new Il2CppStructArray<CombineInstance>(g.Members.Count);
                for (int i = 0; i < g.Members.Count; i++)
                {
                    var m = g.Members[i];
                    var mats = m.Renderer.sharedMaterials;
                    int sub = 0;
                    for (int s = 0; s < mats.Length; s++) if (mats[s] == info.mat) { sub = s; break; }
                    combine[i] = new CombineInstance { mesh = m.Renderer.GetComponent<MeshFilter>().sharedMesh, subMeshIndex = sub, transform = m.Matrix };
                }
                var mesh = new Mesh { name = "GliderMerged", indexFormat = IndexFormat.UInt32 };
                mesh.CombineMeshes(combine, true, true, false);
                mesh.UploadMeshData(true);
                var go = new GameObject("GliderMerged " + key);
                SceneManager.MoveGameObjectToScene(go, scene);
                go.layer = info.layer;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = info.mat;
                mr.shadowCastingMode = info.shadows;
                mr.receiveShadows = info.receive;
                g.Merged = go;
                g.Mesh = mesh;
                groups.Add(g);
                meshes++;
                foreach (var m in g.Members)
                    if (m.Renderer.enabled && mergedIds.Add(m.Renderer.GetInstanceID())) { m.Renderer.enabled = false; pieces++; }
            }
            MergedRenderers += pieces;
            MergedMeshes += meshes;
            plugin.Log.LogInfo($"MeshMerge: scene {scene.name}: {eligible} eligible renderers, merged {pieces} into {meshes} meshes");
        }

        // Undo a group's merge as soon as the game changes any of its pieces.
        private void CheckSome()
        {
            if (groups.Count == 0) return;
            int budget = 400;
            while (budget > 0 && groups.Count > 0)
            {
                if (checkCursor >= groups.Count) { checkCursor = 0; break; }
                var g = groups[checkCursor];
                bool changed = g.Merged == null;
                foreach (var m in g.Members)
                {
                    budget--;
                    if (m.Renderer == null || m.GameObject == null || !m.GameObject.activeInHierarchy || m.Renderer.enabled || m.Transform.localToWorldMatrix != m.Matrix)
                    { changed = true; break; }
                }
                if (changed) { Unmerge(g); groups.RemoveAt(checkCursor); Unmerged++; }
                else checkCursor++;
            }
        }

        private void Unmerge(Group g)
        {
            foreach (var m in g.Members)
            {
                if (m.Renderer == null) continue;
                mergedIds.Remove(m.Renderer.GetInstanceID());
                // Turn back on what we hid (on an inactive object it shows again once the game reactivates it).
                m.Renderer.enabled = true;
            }
            if (g.Merged != null) UnityEngine.Object.Destroy(g.Merged);
            if (g.Mesh != null) UnityEngine.Object.Destroy(g.Mesh);
        }

        private void UnmergeAll()
        {
            foreach (var g in groups) Unmerge(g);
            groups.Clear();
            jobs.Clear();
            sceneDone.Clear();
            sceneSeen.Clear();
            MergedRenderers = MergedMeshes = 0;
        }
    }
}
