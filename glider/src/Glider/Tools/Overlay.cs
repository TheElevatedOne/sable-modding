using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Glider.Tools
{
    // The frame rate and what Glider is doing, in the top right corner.
    internal static class Overlay
    {
        private static GameObject root;
        private static TextMeshProUGUI text;
        private static bool failed;
        private static float next;
        private static readonly List<float> recent = new List<float>(2048);

        internal static void Tick(bool show, float ms)
        {
            if (failed) return;
            if (!show) { if (root != null && root.activeSelf) { root.SetActive(false); recent.Clear(); } return; }
            if (root == null)
            {
                try { Build(); }
                catch (Exception e) { failed = true; GliderPlugin.Instance.Log.LogWarning("Overlay: " + e.Message); return; }
            }
            if (!root.activeSelf) root.SetActive(true);
            recent.Add(ms);
            if (Engine.Now < next || recent.Count < 2) return;
            next = Engine.Now + 1f;

            var now = Measure.Summarise(recent);
            recent.Clear();
            var sb = new StringBuilder($"{now.Fps:0} fps   {now.Median:0.0} ms, worst {now.Worst:0.0}\nGlider itself {GliderDriver.CostMs:0.00} ms");
            foreach (var o in Optimizations.All.Where(o => o.Running && o.Status.Length > 0)) sb.Append($"\n{o.Name}: {o.Status}");
            if (Measure.Busy) sb.Append("\nmeasuring...");
            else if (Measure.Last != null) sb.Append("\n" + Measure.Last);
            text.text = sb.ToString();
        }

        private static void Build()
        {
            root = new GameObject("GliderOverlay");
            UnityEngine.Object.DontDestroyOnLoad(root);
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 30000;
            var scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            var label = new GameObject("Text");
            label.transform.SetParent(root.transform, false);
            text = label.AddComponent<TextMeshProUGUI>();
            var font = Resources.FindObjectsOfTypeAll<TMP_FontAsset>().OrderByDescending(f => f.name.StartsWith("EuclidFlex-Medium")).FirstOrDefault();
            if (font != null) text.font = font;
            text.fontSize = 18f;
            text.color = Color.white;
            text.outlineWidth = 0.25f;
            text.outlineColor = new Color32(0, 0, 0, 255);
            text.alignment = TextAlignmentOptions.TopRight;
            text.enableWordWrapping = false;
            text.raycastTarget = false;
            var rt = label.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = Vector2.one;
            rt.anchoredPosition = new Vector2(-16f, -16f);
            rt.sizeDelta = new Vector2(900f, 500f);
        }
    }
}
