using System;
using UnityEngine;

namespace Scarf
{
    // The Mods category's icon: a plug-in block (a square outline with a plus), drawn at run time.
    internal static class Icon
    {
        private static Sprite sprite;
        private static bool tried;

        internal static Sprite Sprite
        {
            get
            {
                if (tried) return sprite;
                tried = true;
                try
                {
                    const int n = 64;
                    var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
                    var pixels = new Color32[n * n];
                    for (int y = 0; y < n; y++)
                        for (int x = 0; x < n; x++)
                        {
                            bool frame = (x >= 8 && x < 56 && y >= 8 && y < 56) && !(x >= 14 && x < 50 && y >= 14 && y < 50);
                            bool plus = (x >= 29 && x < 35 && y >= 21 && y < 43) || (y >= 29 && y < 35 && x >= 21 && x < 43);
                            pixels[y * n + x] = frame || plus ? new Color32(255, 255, 255, 255) : new Color32(255, 255, 255, 0);
                        }
                    tex.SetPixels32(pixels);
                    tex.Apply();
                    tex.hideFlags = HideFlags.HideAndDontSave;
                    sprite = UnityEngine.Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
                    sprite.hideFlags = HideFlags.HideAndDontSave;
                }
                catch (Exception e) { ScarfPlugin.Logger.LogWarning("No Mods icon: " + e.Message); }
                return sprite;
            }
        }
    }
}
