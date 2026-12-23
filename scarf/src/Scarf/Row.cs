using System;
using BepInEx.Configuration;
using UnityEngine;

namespace Scarf
{
    internal enum RowKind { Header, Option, Slider, Step, Button, Info, Key, Text, Color }

    // One line of a mod's page, independent of how it is drawn.
    internal sealed class Row
    {
        public RowKind Kind;
        public string Section = "", Label = "", Description = "";

        public Func<string[]> Options;          // Option
        public Func<int> GetIndex;
        public Action<int> SetIndex;

        public float Min, Max, Step = 1f;       // Slider (Min..Max) and Step (no limits unless HasMin/HasMax)
        public bool HasMin, HasMax;
        public Func<float> GetValue;
        public Action<float> SetValue;
        public Func<float, string> Format;

        public Action Pressed;                  // Button
        public Func<string> LiveLabel;          // Button: a label that changes while it is shown
        public Func<string> Text;               // Info: the value shown; Key: unused
        public Func<KeyCode> GetKey;            // Key
        public Action<KeyCode> SetKey;
        public Func<string> GetText;            // Text
        public Action<string> SetText;
        public Func<Color> GetColor;            // Color
        public Action<Color> SetColor;

        public ConfigEntryBase Entry;           // the config entry behind the row, if any

        public string Show(float v) => Format != null ? Format(v) : (Step >= 1f ? v.ToString("0") : Step >= 0.1f ? v.ToString("0.0") : v.ToString("0.00"));
        public float Snap(float v)
        {
            if (Step > 0f) v = Mathf.Round(v / Step) * Step;
            if (Kind == RowKind.Slider || HasMin) v = Mathf.Max(v, Min);
            if (Kind == RowKind.Slider || HasMax) v = Mathf.Min(v, Max);
            return v;
        }
    }
}
