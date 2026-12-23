using System;
using System.Globalization;
using System.IO;
using System.Linq;
using BepInEx;
using Picnic;
using UnityEngine;

namespace GliderProbe
{
    // Does a fix change the picture? During an input replay (GLIDER_PROBE_PICS="60,90,130", seconds into the drive) time is
    // stopped and three pictures are taken: twice with everything on (what differs between those moves by itself) and
    // once with the fixes named in GLIDER_PROBE_PICFIXES (default: all) off. tools/pictures.py compares them.
    internal sealed unsafe partial class Probe
    {
        private static readonly float[] pictureTimes = (Environment.GetEnvironmentVariable("GLIDER_PROBE_PICS") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => float.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        private static readonly string[] pictureFixes = (Environment.GetEnvironmentVariable("GLIDER_PROBE_PICFIXES") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        // GLIDER_PROBE_HOURS="6.5,18": the time of day for each of the pictures (in turns), set some seconds before.
        private static readonly float[] pictureHours = (Environment.GetEnvironmentVariable("GLIDER_PROBE_HOURS") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => float.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        private int pictureHourSet = -1;
        private int picture, pictureFrame = -1;
        private float pictureSince;
        private int pictureMask;

        // True while time stands still; the replay then waits.
        private bool PicturesUpdate(float t)
        {
            if (pictureHours.Length > 0 && picture < pictureTimes.Length && pictureHourSet != picture && t > pictureTimes[picture] - 6f)
            {
                pictureHourSet = picture;
                Cheats.TimeOfDay = pictureHours[picture % pictureHours.Length];
                Log($"  time of day {World.TimeOfDay:0.0}");
            }
            if (picture >= pictureTimes.Length || (pictureFrame < 0 && t < pictureTimes[picture])) return false;
            string name = $"pic{pictureTimes[picture]:0}";
            if (WantWind) return WindPictures(name);
            if (WantTrees) return TreePictures(name);
            if (WantSmall) return SmallPictures(name);
            switch (++pictureFrame)
            {
                case 0: pictureSince = Time.realtimeSinceStartup; Time.timeScale = 0f; break;
                case 60: Picture(name + "-on1"); break;
                case 120: Picture(name + "-on2"); break;
                case 125: Log($"  {name}: {FixStatus()}"); Fixes(false); break;
                case 299: Log($"  {name}: {FixStatus()}"); break;
                case 300: Picture(name + "-off"); break;
                // Proof that new frames are drawn while time stands still: without anything on the default layer.
                case 305: pictureMask = Camera.main.cullingMask; Camera.main.cullingMask &= ~1; break;
                case 340: Picture(name + "-proof"); break;
                case 345:
                    Camera.main.cullingMask = pictureMask;
                    Fixes(true);
                    Time.timeScale = 1f;
                    inputStart += Time.realtimeSinceStartup - pictureSince;
                    pictureFrame = -1;
                    picture++;
                    Log($"  {name} taken at {Player.Position}, {World.TimeOfDay:0.0} h");
                    return false;
            }
            return true;
        }

        // Do the trees show the wind at all? (GLIDER_PROBE_WIND=1) A picture as it is, one in a storm, one as it was.
        private static readonly bool WantWind = Environment.GetEnvironmentVariable("GLIDER_PROBE_WIND") == "1";
        private (WindZone Zone, float Main, float Turbulence)[] calm;

        // What do things cost that are tiny on the screen, and are they missed? (GLIDER_PROBE_SMALL=1) Time stands still;
        // the renderers in view that are smaller than so many pixels are switched off step by step, with a picture and the
        // frame time of each step.
        private static readonly bool WantSmall = Environment.GetEnvironmentVariable("GLIDER_PROBE_SMALL") == "1";
        private static readonly float[] smallSteps = { 0f, 1f, 2f, 3f, 4f, 6f, 0f };
        private const int SmallFrames = 240;
        private Renderer[] smallAll;
        private float[] smallPixels;
        private bool[] smallTree;
        private float smallSince;

        private bool SmallPictures(string name)
        {
            int frame = ++pictureFrame, step = frame / SmallFrames, at = frame % SmallFrames;
            if (frame == 0)
            {
                pictureSince = Time.realtimeSinceStartup; Time.timeScale = 0f;
                var cam = Camera.main;
                float scale = Screen.height / (2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad));
                var eye = cam.transform.position;
                smallAll = UnityEngine.Object.FindObjectsOfType<Renderer>().Where(x => x.isVisible && !x.forceRenderingOff && x.TryCast<MeshRenderer>() != null).ToArray();
                smallPixels = smallAll.Select(x => { var b = x.bounds; return b.size.magnitude * scale / Mathf.Max(0.1f, Vector3.Distance(b.center, eye)); }).ToArray();
                smallTree = smallAll.Select(x => x.GetComponent<Tree>() != null).ToArray();
                var steps = new[] { 1f, 2f, 3f, 4f, 6f, 10f, 20f, 50f, float.MaxValue };
                Log($"  {name}: {smallAll.Length} mesh renderers in view, fov {cam.fieldOfView:0}, by size: " + string.Join(", ", steps.Select((s, i) =>
                    $"<{(s > 1e6f ? "all" : s.ToString("0"))} px: {smallPixels.Count(x => x < s)} ({Enumerable.Range(0, smallAll.Length).Count(k => smallPixels[k] < s && smallTree[k])} trees)")));
                // Shaders that make things larger than their box would be missed.
                if (picture == 0)
                    foreach (var s in Resources.FindObjectsOfTypeAll<Shader>())
                    {
                        var props = Enumerable.Range(0, s.GetPropertyCount()).Select(s.GetPropertyName)
                            .Where(n => new[] { "scale", "size", "billboard", "distance", "vertex", "offset", "displace", "height", "expand", "wind" }.Any(w => n.ToLowerInvariant().Contains(w))).ToArray();
                        Log($"    shader {s.name}: {string.Join(", ", props)}");
                    }
                foreach (var k in Enumerable.Range(0, smallAll.Length).Where(k => smallPixels[k] < 3f && smallAll[k].sharedMaterial?.shader.name is not ("Custom/CustomToon" or "Custom/CustomTransparent" or "Custom/Decal")).Take(12))
                    Log($"    tiny {smallAll[k].name} in {smallAll[k].transform.root.name}: {smallAll[k].sharedMaterial?.shader.name}, {smallPixels[k]:0.0} px, size {smallAll[k].bounds.size.magnitude:0.00} m");
                Log("    below 3 px: " + string.Join(", ", Enumerable.Range(0, smallAll.Length).Where(k => smallPixels[k] < 3f)
                    .GroupBy(k => smallAll[k].sharedMaterial?.shader.name ?? "none").OrderByDescending(g => g.Count()).Select(g => $"{g.Count()} {g.Key}")));
            }
            if (frame == 1)
            {
                // Whose are they? Those of the game's culling volumes never move; what about the others?
                var volumes = new System.Collections.Generic.HashSet<IntPtr>();
                int owners = 0, count = 0;
                foreach (var owner in UnityEngine.Object.FindObjectsOfType<StaticCullableRenderers>())
                {
                    owners++;
                    if (owner.volumes == null) continue;
                    foreach (var v in owner.volumes) if (v?.renderers != null) { count++; foreach (var x in v.renderers) if (x != null) volumes.Add(x.Pointer); }
                }
                var tiny = Enumerable.Range(0, smallAll.Length).Where(k => smallPixels[k] < 3f).Select(k => smallAll[k]).ToArray();
                var loose = tiny.Where(x => !volumes.Contains(x.Pointer)).ToArray();
                Log($"    {owners} owners of {count} volumes with {volumes.Count} renderers; tiny ones in view: {tiny.Length - loose.Length} in volumes, {loose.Length} loose ({loose.Count(x => x.gameObject.isStatic)} static, {loose.Count(x => x.GetComponentInParent<Rigidbody>() != null)} with a body, {loose.Count(x => x.GetComponentInParent<Animator>() != null)} with an animator, {loose.Count(x => x.GetComponentInParent<LODGroup>() != null)} in a LOD group)");
                // And what is left once those are gone.
                var rest = Enumerable.Range(0, smallAll.Length).Where(k => smallPixels[k] >= 3f).ToArray();
                string Owner(Renderer x) => volumes.Contains(x.Pointer) ? "in volumes" : x.GetComponentInParent<LODGroup>() != null ? "loose with levels of detail" : x.GetComponentInParent<Animator>() != null ? "loose, animated" : "loose";
                foreach (var g in rest.GroupBy(k => Owner(smallAll[k])).OrderByDescending(g => g.Count()))
                    Log($"    larger: {g.Count()} {g.Key}: {g.Count(k => smallPixels[k] < 10f)} below 10 px, {g.Count(k => smallPixels[k] < 30f)} below 30 px, {g.Count(k => Vector3.Distance(smallAll[k].bounds.center, Camera.main.transform.position) > 300f)} beyond 300 m");
                foreach (var g in rest.Where(k => Owner(smallAll[k]).StartsWith("loose")).GroupBy(k => $"{smallAll[k].transform.root.name} / {(smallAll[k].transform.parent == null ? "-" : smallAll[k].transform.parent.name)}").OrderByDescending(g => g.Count()).Take(10))
                    Log($"      {g.Count()} x {g.Key}, e.g. {smallAll[g.First()].name}, {g.Min(k => smallPixels[k]):0}-{g.Max(k => smallPixels[k]):0} px");
                foreach (var g in loose.GroupBy(x => $"{x.transform.root.name} / {(x.transform.parent == null ? "-" : x.transform.parent.name)}").OrderByDescending(g => g.Count()).Take(14))
                    Log($"      {g.Count()} x {g.Key}, e.g. {g.First().name}: {string.Join("+", g.First().GetComponents<Component>().Select(c => c.GetIl2CppType().Name))}, {g.Min(x => Vector3.Distance(x.bounds.center, Camera.main.transform.position)):0}-{g.Max(x => Vector3.Distance(x.bounds.center, Camera.main.transform.position)):0} m, size {g.First().bounds.size.magnitude:0.0} m");
            }
            if (step >= smallSteps.Length)
            {
                Time.timeScale = 1f;
                inputStart += Time.realtimeSinceStartup - pictureSince;
                pictureFrame = -1;
                picture++;
                Log($"  {name} taken at {Player.Position}");
                return false;
            }
            if (at == 0) for (int k = 0; k < smallAll.Length; k++) if (smallAll[k] != null) smallAll[k].forceRenderingOff = smallPixels[k] < smallSteps[step];
            if (at == 40) smallSince = Time.realtimeSinceStartup;
            if (at == SmallFrames - 20)
            {
                Log($"    {name} without what is smaller than {smallSteps[step]:0} px ({smallPixels.Count(x => x < smallSteps[step])}): {(Time.realtimeSinceStartup - smallSince) * 1000f / (SmallFrames - 60):0.000} ms a frame");
                Picture($"{name}-small{step}");
            }
            return true;
        }

        // Are the renderers of Unity's trees seen at all? (GLIDER_PROBE_TREES=1) A picture with them, one without, one with.
        private static readonly bool WantTrees = Environment.GetEnvironmentVariable("GLIDER_PROBE_TREES") == "1";
        private Renderer[] treeRenderers;

        private bool TreePictures(string name)
        {
            switch (++pictureFrame)
            {
                case 0: pictureSince = Time.realtimeSinceStartup; Time.timeScale = 0f; break;
                case 60: Picture(name + "-on1"); break;
                case 62:
                    treeRenderers = UnityEngine.Object.FindObjectsOfType<Tree>().Select(x => x.GetComponent<Renderer>()).Where(x => x != null).ToArray();
                    foreach (var g in treeRenderers.Where(x => x.isVisible).GroupBy(TreeKind).OrderByDescending(g => g.Count()))
                        Log($"    {g.Count()} trees {g.Key}, e.g. {g.First().name} in {g.First().transform.root.name}, nearest {g.Min(x => Vector3.Distance(x.bounds.center, Camera.main.transform.position)):0} m, size {g.First().bounds.size}, scripts {string.Join("+", g.First().GetComponents<Component>().Select(c => c.GetIl2CppType().Name))}, children {string.Join("+", g.First().GetComponentsInChildren<Renderer>().Skip(1).Take(4).Select(c => c.name))}");
                    foreach (var x in treeRenderers) x.forceRenderingOff = true;
                    break;
                case 120: Picture(name + "-off"); break;
                case 122: foreach (var x in treeRenderers) if (x != null) x.forceRenderingOff = false; break;
                case 180: Picture(name + "-on2"); break;
                case 190:
                    Time.timeScale = 1f;
                    inputStart += Time.realtimeSinceStartup - pictureSince;
                    pictureFrame = -1;
                    picture++;
                    Log($"  {name} taken with and without {treeRenderers.Length} trees at {Player.Position}");
                    return false;
            }
            return true;
        }

        private static string TreeKind(Renderer r)
        {
            string Passes(Material m)
            {
                var names = Enumerable.Range(0, m.passCount).Select(i => $"{m.shader.FindPassTagValue(i, new UnityEngine.Rendering.ShaderTagId("LightMode")).name}{(m.GetShaderPassEnabled(m.GetPassName(i)) ? "" : " off")}");
                return $"{m.shader.name} ({string.Join(", ", names)}) queue {m.renderQueue}";
            }
            return $"layer {LayerMask.LayerToName(r.gameObject.layer)}, shadows {r.shadowCastingMode}, {string.Join(" + ", r.sharedMaterials.Where(m => m != null).Select(Passes))}";
        }

        private bool storm;

        // (The game sets its wind zone in every frame: this comes after it.)
        internal void LateUpdate()
        {
            if (!storm) return;
            foreach (var c in calm) if (c.Zone != null) { c.Zone.windMain = 60f; c.Zone.windTurbulence = 20f; }
        }

        // The wind the engine has given to the trees in view.
        private static string TreeWind()
        {
            var block = new MaterialPropertyBlock();
            var found = UnityEngine.Object.FindObjectsOfType<Tree>().Select(x => x.GetComponent<Renderer>()).Where(x => x != null && x.isVisible).ToArray();
            var winds = found.Select(x => { x.GetPropertyBlock(block); return block.GetVector("_Wind"); }).ToArray();
            var shaders = found.SelectMany(x => x.sharedMaterials).Where(m => m != null).GroupBy(m => m.shader.name).Select(g => $"{g.Count()} {g.Key}{(g.First().HasProperty("_Wind") ? " with _Wind" : "")}");
            return $"{found.Length} trees in view, wind up to {(winds.Length == 0 ? 0f : winds.Max(w => w.magnitude)):0.0}; shaders {string.Join(", ", shaders)}";
        }

        private bool WindPictures(string name)
        {
            switch (++pictureFrame)
            {
                case 0: pictureSince = Time.realtimeSinceStartup; Time.timeScale = 0f; break;
                case 60: Picture(name + "-on1"); break;
                case 62:
                    var zones = UnityEngine.Object.FindObjectsOfType<WindZone>().ToArray();
                    calm = zones.Select(z => (z, z.windMain, z.windTurbulence)).ToArray();
                    foreach (var (z, main, turbulence) in calm)
                        Log($"  wind zone {z.name} under {z.transform.root.name}: {z.mode}, main {main}, turbulence {turbulence}, pulse {z.windPulseMagnitude} at {z.windPulseFrequency} Hz, radius {z.radius}, active {z.gameObject.activeInHierarchy}");
                    if (zones.Length == 0) { Log("  no wind zone"); calm = new[] { (new GameObject("ProbeWind").AddComponent<WindZone>(), 0f, 0f) }; }
                    storm = true;
                    break;
                case 119: Log($"  in the storm: {TreeWind()}"); break;
                case 120: Picture(name + "-off"); break;            // (the name pictures.py compares with)
                case 122:
                    storm = false;
                    foreach (var c in calm) if (c.Zone != null) { c.Zone.windMain = c.Main; c.Zone.windTurbulence = c.Turbulence; }
                    break;
                case 180: Picture(name + "-on2"); break;
                case 190:
                    Time.timeScale = 1f;
                    inputStart += Time.realtimeSinceStartup - pictureSince;
                    pictureFrame = -1;
                    picture++;
                    Log($"  {name} taken in the wind: {TreeWind()}");
                    return false;
            }
            return true;
        }

        private void Picture(string name) => ScreenCapture.CaptureScreenshot(Path.Combine(Paths.BepInExRootPath, "gliderprobe", name + ".png"));

        private static void Fixes(bool on)
        {
            foreach (var o in Glider.GliderPlugin.All)
                if (o.Enabled.Value && o.CanSwitchOff && (pictureFixes.Length == 0 || pictureFixes.Contains(o.Name))) o.Switch(on);
        }
    }
}
