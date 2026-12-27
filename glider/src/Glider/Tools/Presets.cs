using System;
using System.Collections.Generic;
using System.Linq;

namespace Glider.Tools
{
    // Ready-made sets of Glider's settings. A preset sets every setting it knows and leaves the others alone, so the
    // same preset always gives the same result.
    public static class Presets
    {
        private sealed class Preset
        {
            public string Name, Description;
            public Dictionary<string, object> Values;      // "Category.Key" -> value; settings not named get their default
        }

        private static readonly Preset[] all =
        {
            new Preset { Name = "Default", Description = "Everything that can't be seen or felt.", Values = new Dictionary<string, object>() },
            new Preset
            {
                Name = "Slow PC", Description = "Also draws shadows a little softer, leaves out the smallest far details, and far things rest sooner.",
                Values = new Dictionary<string, object>
                {
                    ["Physics.DistantColliderDistance"] = 80f, ["Streaming.StreamingCapMs"] = 2f,
                    ["Animation.AnimatorWakeDistance"] = 25f, ["Animation.ClothWakeDistance"] = 25f, ["Animation.ClothSmallestSize"] = 3f,
                    ["Rendering.SmallerShadowMap"] = true, ["Rendering.TinyPixels"] = 4f,
                },
            },
        };

        // Presets name settings by their text: say so in the log if one is gone.
        internal static void Verify()
        {
            var known = Settings().ToDictionary(e => e.Definition.Section + "." + e.Definition.Key, e => e.SettingType);
            foreach (var p in all)
                foreach (var v in p.Values)
                    if (!known.TryGetValue(v.Key, out var type) || type != v.Value.GetType()) GliderPlugin.Instance.Log.LogError($"Preset {p.Name}: there is no setting {v.Key}");
        }

        public const string Custom = "Custom";

        public static string[] Names => all.Select(p => p.Name).Append(Custom).ToArray();
        public static string Description => string.Join(" ", all.Select(p => $"{p.Name}: {p.Description}"));

        // The preset the current settings match, or Custom.
        public static string Current => all.FirstOrDefault(Matches)?.Name ?? Custom;

        public static void Apply(string name)
        {
            var preset = all.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            if (preset == null) return;
            foreach (var entry in Settings()) entry.BoxedValue = Wanted(preset, entry);
            GliderPlugin.Instance.Log.LogInfo("Preset: " + preset.Name);
        }

        private static bool Matches(Preset p) => Settings().All(e => Equals(e.BoxedValue, Wanted(p, e)));

        private static object Wanted(Preset p, BepInEx.Configuration.ConfigEntryBase e) =>
            p.Values.TryGetValue(e.Definition.Section + "." + e.Definition.Key, out var v) ? v : e.DefaultValue;

        // Everything but the tools' own settings (keys, overlay) and the switch for Glider as a whole.
        private static IEnumerable<BepInEx.Configuration.ConfigEntryBase> Settings() =>
            GliderPlugin.Instance.Config.Where(kv => kv.Key.Section != Measure.Section && kv.Key.Section != Optimizations.MasterSection).Select(kv => kv.Value);
    }
}
