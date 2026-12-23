using System;
using System.Globalization;
using BepInEx.Configuration;
using UnityEngine;

namespace Scarf
{
    // BepInEx for IL2CPP games can't store Unity's own value types in a config file (BepInEx 5 could). With Scarf
    // installed, Config.Bind takes Color, Vector2, Vector3, Vector4, Quaternion and Rect too, written the way BepInEx 5
    // writes them. Mods that use this need [BepInDependency(ScarfPlugin.Guid)], so that Scarf loads first.
    internal static class Converters
    {
        // (Unity's own ToHtmlStringRGBA is missing from the game.)
        internal static string Hex(Color c)
        {
            static int B(float v) => Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);
            return $"{B(c.r):X2}{B(c.g):X2}{B(c.b):X2}{B(c.a):X2}";
        }

        // RRGGBB or RRGGBBAA, with or without a # in front.
        internal static bool TryHex(string text, out Color c)
        {
            c = Color.white;
            text = (text ?? "").Trim().TrimStart('#');
            if (text.Length is not (6 or 8) || !uint.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint v)) return false;
            if (text.Length == 6) v = v << 8 | 0xFF;
            c = new Color((v >> 24) / 255f, (v >> 16 & 0xFF) / 255f, (v >> 8 & 0xFF) / 255f, (v & 0xFF) / 255f);
            return true;
        }

        internal static void Add()
        {
            Add(Hex, s => TryHex(s, out var c) ? c : throw new FormatException("Not a colour like FF8000 or FF8000FF: " + s));
            Add(v => Write("xy", v.x, v.y), s => { var n = Read(s, 2); return new Vector2(n[0], n[1]); });
            Add(v => Write("xyz", v.x, v.y, v.z), s => { var n = Read(s, 3); return new Vector3(n[0], n[1], n[2]); });
            Add(v => Write("xyzw", v.x, v.y, v.z, v.w), s => { var n = Read(s, 4); return new Vector4(n[0], n[1], n[2], n[3]); });
            Add(q => Write("xyzw", q.x, q.y, q.z, q.w), s => { var n = Read(s, 4); return new Quaternion(n[0], n[1], n[2], n[3]); });
            Add(r => Write("xywh", r.x, r.y, r.width, r.height), s => { var n = Read(s, 4); return new Rect(n[0], n[1], n[2], n[3]); });
        }

        private static void Add<T>(Func<T, string> write, Func<string, T> read)
        {
            if (TomlTypeConverter.CanConvert(typeof(T))) return;
            TomlTypeConverter.AddConverter(typeof(T), new TypeConverter
            {
                ConvertToString = (value, _) => write((T)value),
                ConvertToObject = (text, _) => read(text),
            });
        }

        // {"x":1.0,"y":2.0}
        private static string Write(string names, params float[] numbers)
        {
            var parts = new string[numbers.Length];
            for (int i = 0; i < parts.Length; i++)
                parts[i] = $"\"{(names == "xywh" && i > 1 ? (i == 2 ? "width" : "height") : names[i].ToString())}\":{numbers[i].ToString("0.0######", CultureInfo.InvariantCulture)}";
            return "{" + string.Join(",", parts) + "}";
        }

        // Takes the form above and also plain numbers: 1, 2
        private static float[] Read(string text, int count)
        {
            var found = System.Text.RegularExpressions.Regex.Matches(text, @"(?<![\w""])-?\d*\.?\d+(?:[eE][+-]?\d+)?");
            if (found.Count != count) throw new FormatException($"Expected {count} numbers: {text}");
            var numbers = new float[count];
            for (int i = 0; i < count; i++) numbers[i] = float.Parse(found[i].Value, CultureInfo.InvariantCulture);
            return numbers;
        }
    }
}
