using System;
using System.Text;
using Picnic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Unmasked
{
    // A small box in the top left corner with what a tester wants to see while playing.
    internal static class Overlay
    {
        private static GameObject root;
        private static TextMeshProUGUI text;
        private static bool failed;
        private static float nextUpdate, fpsTime;
        private static int fpsFrames;
        private static float fps;
        private static Vector3 lastPosition;
        private static float speed;

        internal static string Format(Vector3 p) => $"{p.x:0.0}, {p.y:0.0}, {p.z:0.0}";

        internal static void Tick(bool show)
        {
            if (failed) return;
            if (!show) { if (root != null && root.activeSelf) root.SetActive(false); return; }
            if (root == null)
            {
                try { Build(); }
                catch (Exception e) { failed = true; UnmaskedPlugin.Logger.LogError("Overlay: " + e); return; }
            }
            if (!root.activeSelf) root.SetActive(true);

            fpsFrames++;
            float now = Time.unscaledTime;
            if (now < nextUpdate) return;
            float span = now - fpsTime;
            if (span > 0f) fps = fpsFrames / span;
            fpsFrames = 0; fpsTime = now;
            nextUpdate = now + 0.25f;

            var sb = new StringBuilder();
            sb.Append($"{fps:0} fps");
            if (Player.Exists)
            {
                var p = Player.Position;
                if (span > 0f) speed = (p - lastPosition).magnitude / span;
                lastPosition = p;
                sb.Append($"\n{Format(p)}\n{speed:0.0} m/s  {Player.MovementState}");
            }
            float t = World.TimeOfDay;
            sb.Append($"\n{(int)t:00}:{(int)((t - (int)t) * 60f):00}  day {World.Day}");
            if (Cheats.NoClip) sb.Append("\nno clip");
            if (UnmaskedPlugin.GameSpeed != 1f) sb.Append($"\nspeed {UnmaskedPlugin.GameSpeed:0.##}x");
            text.text = sb.ToString();
        }

        private static void Build()
        {
            TMP_FontAsset font = null;
            foreach (var f in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
            {
                if (f == null) continue;
                if (font == null) font = f;
                if (f.name.StartsWith("EuclidFlex-Medium")) { font = f; break; }
            }
            root = new GameObject("UnmaskedOverlay");
            UnityEngine.Object.DontDestroyOnLoad(root);
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 30000;
            var scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            var box = new GameObject("Box");
            box.transform.SetParent(root.transform, false);
            var image = box.AddComponent<Image>();
            image.color = Color.black;
            image.raycastTarget = false;
            var rt = box.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(16f, -16f);
            rt.sizeDelta = new Vector2(330f, 150f);

            var label = new GameObject("Text");
            label.transform.SetParent(box.transform, false);
            text = label.AddComponent<TextMeshProUGUI>();
            if (font != null) text.font = font;
            text.fontSize = 20f;
            text.color = Color.white;
            text.alignment = TextAlignmentOptions.TopLeft;
            text.enableWordWrapping = false;
            text.raycastTarget = false;
            var trt = label.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(12f, 8f); trt.offsetMax = new Vector2(-12f, -8f);
        }
    }
}
