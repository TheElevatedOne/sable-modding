using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Picnic;
using UnityEngine;
using UnityEngine.Rendering;

namespace GliderProbe
{
    // Render census (BepInEx/config/gliderprobe.census): standing still, logs what the game renders (cameras,
    // pipeline settings, renderers by kind, shadow casters, terrains, materials/shaders, particles, lights), times
    // each MiddenRenderPipelineInstance pass on the main thread, then benches runtime toggles 12 s each.
    internal sealed partial class Probe
    {
        private static bool physicsHalf;
        // Test only: physics steps every other frame (double fixedDeltaTime after the game set it to the frame time).
        private static void StepHalf() { if (physicsHalf) Time.fixedDeltaTime = Mathf.Min(Time.unscaledDeltaTime * 2f, 0.05f); }

        private void PatchPasses()
        {
            var pre = new HarmonyMethod(typeof(Probe).GetMethod(nameof(Prefix), BindingFlags.NonPublic | BindingFlags.Static));
            var post = new HarmonyMethod(typeof(Probe).GetMethod(nameof(Postfix), BindingFlags.NonPublic | BindingFlags.Static));
            var harmony = new Harmony("com.elevated.glider.probe.passes");
            using var plog = new StreamWriter(Path.Combine(OutDir, "patching.txt"));
            string[] names = { "RenderMain", "RenderMap", "DrawMapUi", "SetupDirectionalShadowmap", "OpaqueSubPass", "DrawOpaqueRenderers", "DrawDepthPrepassRenderers",
                "DrawSkybox", "GenerateHiZDepthChain", "DeferredLightSubPasses", "TransparentSubPass", "FogAndDecalsSubPass", "LateOpaqueSubPass",
                "NavigationSubPass", "EmissionBlurSubPass", "EdgeDetectionSubPass", "EdgeAproximateAntialiasing", "DrawScreenspaceQuad" };
            int n = 0;
            foreach (var m in typeof(MiddenRenderPipelineInstance).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (!names.Contains(m.Name)) continue;
                plog.WriteLine(m.Name); plog.Flush();
                try { harmony.Patch(m, pre, post); n++; } catch (Exception e) { Log($"census: cannot time {m.Name}: {e.Message}"); }
            }
            Log($"census: timing {n} pipeline passes");
        }

        private static string Props(object o)
        {
            if (o == null) return "null";
            var sb = new System.Text.StringBuilder();
            foreach (var p in o.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (p.GetIndexParameters().Length > 0 || p.Name is "Pointer" or "ObjectClass" or "WasCollected") continue;
                try { var v = p.GetValue(o); if (v is UnityEngine.Object uo) v = uo != null ? uo.name : "null"; sb.Append(p.Name).Append('=').Append(v).Append("; "); } catch { }
            }
            return sb.ToString();
        }

        private void Census()
        {
            Log("== cameras");
            foreach (var c in Camera.allCameras)
                Log($"  {c.name} enabled={c.enabled} depth={c.depth} target={(c.targetTexture != null ? $"{c.targetTexture.name} {c.targetTexture.width}x{c.targetTexture.height}" : "screen")} mask=0x{c.cullingMask:X} far={c.farClipPlane} scene={c.gameObject.scene.name}");
            Log("== pipeline asset: " + Props(PipelineAsset));
            Log($"== config: AA={MiddenRenderPipelineConfig.Antialiasing} shadows={MiddenRenderPipelineConfig.ShadowQuality} draw={MiddenRenderPipelineConfig.DrawDistance} edges={MiddenRenderPipelineConfig.EdgeThickness} filter={MiddenRenderPipelineConfig.Filter}");
            Log($"== quality: {QualitySettings.names[QualitySettings.GetQualityLevel()]} lodBias={QualitySettings.lodBias} maxLOD={QualitySettings.maximumLODLevel} shadowDist={QualitySettings.shadowDistance} pixelLights={QualitySettings.pixelLightCount} aniso={QualitySettings.anisotropicFiltering} masterTex={QualitySettings.masterTextureLimit} streamingMips={QualitySettings.streamingMipmapsActive} budget={QualitySettings.streamingMipmapsMemoryBudget}");

            var all = UnityEngine.Object.FindObjectsOfType<Renderer>();
            var vis = all.Where(r => r.enabled && r.isVisible).ToList();
            Log($"== renderers: {all.Length} total, {all.Count(r => r.enabled && r.gameObject.activeInHierarchy)} active, {vis.Count} visible to some camera");
            foreach (var g in vis.GroupBy(r => r.GetIl2CppType().Name).OrderByDescending(g => g.Count()))
                Log($"  {g.Key}: {g.Count()} visible, {g.Count(r => r.shadowCastingMode != ShadowCastingMode.Off)} cast shadows, {g.Sum(r => r.sharedMaterials.Length)} material slots");
            var sizes = vis.Select(r => r.bounds.size.magnitude).OrderBy(x => x).ToList();
            if (sizes.Count > 0) Log($"  visible bounds size: p10={sizes[sizes.Count / 10]:0.0} p50={sizes[sizes.Count / 2]:0.0} p90={sizes[sizes.Count * 9 / 10]:0.0} m; casters under 2 m: {vis.Count(r => r.shadowCastingMode != ShadowCastingMode.Off && r.bounds.size.magnitude < 2f)}");
            var mats = vis.SelectMany(r => r.sharedMaterials).Where(m => m != null).ToList();
            Log($"  visible material slots {mats.Count}, unique materials {mats.Select(m => m.GetInstanceID()).Distinct().Count()}, unique shaders {mats.Select(m => m.shader.name).Distinct().Count()}, instancing-enabled slots {mats.Count(m => m.enableInstancing)}");
            foreach (var g in mats.GroupBy(m => m.shader.name).OrderByDescending(g => g.Count()).Take(15))
                Log($"    shader {g.Key}: {g.Count()} slots, {g.Select(m => m.GetInstanceID()).Distinct().Count()} materials, passes {g.First().passCount}");
            foreach (var g in vis.GroupBy(r => LayerMask.LayerToName(r.gameObject.layer)).OrderByDescending(g => g.Count()).Take(10))
                Log($"    layer {g.Key}: {g.Count()} visible");
            foreach (var g in vis.GroupBy(r => r.gameObject.scene.name).OrderByDescending(g => g.Count()).Take(10))
                Log($"    scene {g.Key}: {g.Count()} visible");
            var skinned = vis.Select(r => r.TryCast<SkinnedMeshRenderer>()).Where(s => s != null).ToList();
            Log($"  skinned visible {skinned.Count}, updateWhenOffscreen {UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>().Count(s => s.updateWhenOffscreen)} of {UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>().Length}");
            var ps = UnityEngine.Object.FindObjectsOfType<ParticleSystem>();
            Log($"  particle systems {ps.Length}, playing {ps.Count(p => p.isPlaying)}, alive particles {ps.Sum(p => p.particleCount)}");
            var lights = UnityEngine.Object.FindObjectsOfType<Light>();
            Log($"  lights {lights.Length}, enabled {lights.Count(l => l.isActiveAndEnabled)}, shadowed {lights.Count(l => l.isActiveAndEnabled && l.shadows != LightShadows.None)}; types {string.Join(",", lights.Where(l => l.isActiveAndEnabled).GroupBy(l => l.type).Select(g => g.Key + ":" + g.Count()))}");
            var bodies = UnityEngine.Object.FindObjectsOfType<Rigidbody>();
            var cols = UnityEngine.Object.FindObjectsOfType<Collider>();
            Log($"  physics: rigidbodies {bodies.Length} (awake {bodies.Count(b => !b.IsSleeping() && !b.isKinematic)}, kinematic {bodies.Count(b => b.isKinematic)}, interpolated {bodies.Count(b => b.interpolation != RigidbodyInterpolation.None)}), colliders {cols.Length} enabled {cols.Count(c => c.enabled && c.gameObject.activeInHierarchy)}: {string.Join(", ", cols.Where(c => c.enabled && c.gameObject.activeInHierarchy).GroupBy(c => c.GetIl2CppType().Name).OrderByDescending(g => g.Count()).Select(g => g.Key + " " + g.Count()))}; triggers {cols.Count(c => c.isTrigger && c.enabled)}");
            Log($"  physics settings: fixedDelta={Time.fixedDeltaTime * 1000:0.00} ms autoSync={Physics.autoSyncTransforms} autoSim={Physics.autoSimulation} solverIt={Physics.defaultSolverIterations} reuseCallbacks={Physics.reuseCollisionCallbacks} queriesHitTriggers={Physics.queriesHitTriggers}");
            Log($"  LODGroups {UnityEngine.Object.FindObjectsOfType<LODGroup>().Length}, reflection probes {UnityEngine.Object.FindObjectsOfType<ReflectionProbe>().Length}");
            foreach (var t in Terrain.activeTerrains)
                Log($"  terrain {t.name}: pixelError={t.heightmapPixelError} basemapDist={t.basemapDistance} instanced={t.drawInstanced} shadows={t.shadowCastingMode} trees/foliage={t.drawTreesAndFoliage} detailDist={t.detailObjectDistance} treeDist={t.treeDistance} heightmap={t.terrainData?.heightmapResolution} mat={t.materialTemplate?.shader?.name}");
            Log($"  textures: {Resources.FindObjectsOfTypeAll<Texture2D>().Length} Texture2D, {Resources.FindObjectsOfTypeAll<RenderTexture>().Length} RenderTextures; meshes {Resources.FindObjectsOfTypeAll<Mesh>().Length}");
            foreach (var rt in Resources.FindObjectsOfTypeAll<RenderTexture>().OrderByDescending(r => r.width * r.height).Take(12))
                Log($"    RT {rt.name} {rt.width}x{rt.height} {rt.format} depth={rt.depth} created={rt.IsCreated()}");
        }

        private void PlanCensus()
        {
            try { DumpSymbols(); } catch (Exception e) { Log("symbols failed: " + e.Message); }
            PatchPasses();
            Census();
            void U() { QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; }
            var terrains = Terrain.activeTerrains.ToArray();
            var err0 = terrains.Select(t => t.heightmapPixelError).ToArray();
            var inst0 = terrains.Select(t => t.drawInstanced).ToArray();
            var sh0 = terrains.Select(t => t.shadowCastingMode).ToArray();
            void Terr(float errMul, bool? inst, ShadowCastingMode? sh)
            {
                for (int i = 0; i < terrains.Length; i++)
                {
                    var t = terrains[i]; if (t == null) continue;
                    t.heightmapPixelError = err0[i] * errMul;
                    t.drawInstanced = inst ?? inst0[i];
                    t.shadowCastingMode = sh ?? sh0[i];
                }
            }
            var small = new List<Renderer>();
            // Test only: PlayerTrigger has an Update that is a no-op unless a delayed enter/exit is pending (3100+
            // instances). Disabling far ones (player can't be inside) measures what those Update calls cost.
            var offTriggers = new List<PlayerTrigger>();
            void FarTriggers(bool off)
            {
                if (off && offTriggers.Count == 0)
                {
                    var pp = Player.Exists ? Player.Position : Camera.main.transform.position;
                    foreach (var t in UnityEngine.Object.FindObjectsOfType<PlayerTrigger>())
                        if (t.enabled && Vector3.Distance(t.transform.position, pp) > 150f) { t.enabled = false; offTriggers.Add(t); }
                    Log($"  (far PlayerTriggers disabled: {offTriggers.Count})");
                }
                if (!off && offTriggers.Count > 0) { foreach (var t in offTriggers) if (t != null) t.enabled = true; offTriggers.Clear(); }
            }
            void SmallShadows(bool off)
            {
                if (off && small.Count == 0)
                    foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                        if (r.shadowCastingMode == ShadowCastingMode.On && r.bounds.size.magnitude < 3f) { r.shadowCastingMode = ShadowCastingMode.Off; small.Add(r); }
                if (!off && small.Count > 0) { foreach (var r in small) if (r != null) r.shadowCastingMode = ShadowCastingMode.On; Log($"  (small casters switched: {small.Count})"); small.Clear(); }
            }
            var extraCams = Camera.allCameras.Where(c => c != Camera.main && c.enabled && c.targetTexture != null).ToList();
            void Cams(bool on) { foreach (var c in extraCams) if (c != null) c.enabled = on; }
            var sq = MiddenRenderPipelineConfig.ShadowQuality;
            bool tilted = false; float tiltUntil = 0f;
            void Tilt() { if (!tilted) { tilted = true; tiltUntil = Time.realtimeSinceStartup + 0.5f; } Control.Look(Time.realtimeSinceStartup < tiltUntil ? new Vector2(0f, 0.5f) : Vector2.zero); }
            void Add(string name, float secs, Action a) => phases.Add(new Phase { Name = "census " + name, Seconds = secs, Apply = () => { U(); Tilt(); a(); } });
            // Settle 60 s (the first ~30-60 s after loading run faster), then interleaved A/B rounds.
            Add("settle", 60f, () => { Terr(1, null, null); });
            var kin = UnityEngine.Object.FindObjectsOfType<Rigidbody>().Select(r => (r, p: r.position)).ToList();
            bool moversLogged = false;
            void Movers()
            {
                if (moversLogged || Time.realtimeSinceStartup - phaseStart < 3f) return;
                moversLogged = true;
                foreach (var (r, p) in kin)
                    if (r != null && (r.position - p).sqrMagnitude > 0.0001f)
                    {
                        var cols = r.GetComponentsInChildren<Collider>();
                        Log($"  moving body {r.name} kinematic={r.isKinematic} colliders={cols.Length} triggers={cols.Count(c => c.isTrigger)} types={string.Join(",", cols.GroupBy(c => c.GetIl2CppType().Name).Select(g => g.Key + ":" + g.Count()))} path={(r.transform.parent != null ? r.transform.parent.name + "/" : "")}{r.name} scene={r.gameObject.scene.name}");
                    }
            }
            var pw = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => x.GetName().Name == "Glider")?.GetType("Glider.Fixes.PresentWait");
            void Skip(bool on) => pw?.GetField("Active")?.SetValue(null, on);
            var farCols = new List<Collider>();
            void FarColliders(bool off)
            {
                if (off && farCols.Count == 0 && Picnic.Player.Exists)
                {
                    var pp = Picnic.Player.Position;
                    foreach (var (r, p) in kin)
                        if (r != null && r.isKinematic && (r.position - p).sqrMagnitude > 0.0001f && Vector3.Distance(r.position, pp) > 100f)
                            foreach (var c in r.GetComponentsInChildren<Collider>()) if (c.enabled) { c.enabled = false; farCols.Add(c); }
                    Log($"  far moving colliders off: {farCols.Count}, nearest moving kinematic body {kin.Where(k => k.r != null && k.r.isKinematic && (k.r.position - k.p).sqrMagnitude > 0.0001f).Select(k => Vector3.Distance(k.r.position, pp)).DefaultIfEmpty(-1).Min():0} m");
                }
                if (!off && farCols.Count > 0) { foreach (var c in farCols) if (c != null) c.enabled = true; farCols.Clear(); }
            }
            Add("pre", 4f, () => { Movers(); });
            for (int round = 0; round < 3; round++)
            {
                Add($"A sleeping triggers OFF r{round}", 8f, () => SetFix("SleepingTriggers", false));
                Add($"B sleeping triggers ON r{round}", 8f, () => SetFix("SleepingTriggers", true));
            }
            // Wake test: move one sleeping Postbox trigger onto the player and back (expect enter, then exit).
            PlayerTrigger test = null; Vector3 testPos = default; bool moved = false, back = false;
            Add("trigger wake test", 12f, () =>
            {
                if (test == null)
                {
                    test = UnityEngine.Object.FindObjectsOfType<PlayerTrigger>().FirstOrDefault(t => !t.enabled && t.GetIl2CppType().FullName == "PlayerTrigger" && t.gameObject.name.Contains("Postbox"));
                    if (test == null) { Log("  wake test: no sleeping Postbox trigger"); test = new PlayerTrigger(IntPtr.Zero); return; }
                    testPos = test.transform.position;
                    Log($"  wake test: {test.gameObject.name} at {testPos} enabled={test.enabled} state={(int)test._currentState}");
                }
                if (test.Pointer == IntPtr.Zero) return;
                var el = Time.realtimeSinceStartup - phaseStart;
                if (!moved && el > 1f) { moved = true; test.transform.position = Player.Position; Log("  wake test: moved onto player"); }
                if (moved && !back && el > 5f) { Log($"  wake test: on player enabled={test.enabled} state={(int)test._currentState}"); back = true; test.transform.position = testPos; }
                if (back && el > 9f && el < 9.1f) Log($"  wake test: moved back enabled={test.enabled} state={(int)test._currentState}");
            });
            Add("baseline end", 10f, () => { SetFix("SleepingTriggers", true); if (Time.frameCount % 600 == 0) Log("  sleeping triggers: " + AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => x.GetName().Name == "Glider")?.GetType("Glider.Fixes.SleepingTriggers")?.GetProperty("Sleeping")?.GetValue(null)); });
            var step = AccessTools.Method(typeof(PhysicsTimeStep._UpdateEndOfFrame_d__8), "MoveNext");
            if (step != null) new Harmony("com.elevated.glider.probe.physics").Patch(step, postfix: new HarmonyMethod(typeof(Probe).GetMethod(nameof(StepHalf), BindingFlags.NonPublic | BindingFlags.Static)));
            else Log("census: no PhysicsTimeStep coroutine");
        }
    }
}
