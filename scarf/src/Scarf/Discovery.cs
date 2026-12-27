using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using UnityEngine;

namespace Scarf
{
    // Turns installed plugins and their config entries into pages and rows.
    internal static class Discovery
    {
        // Every plugin gets a page; pages with nothing to show are left out of the menu.
        internal static List<ModPage> Pages()
        {
            foreach (var info in IL2CPPChainloader.Instance.Plugins.Values)
            {
                if (!(info.Instance is BasePlugin plugin)) continue;
                var page = ModSettings.For(info.Metadata.GUID, info.Metadata.Name);
                if (page.Config == null) page.Config = plugin.Config;
            }
            return ModSettings.Pages.Values.Where(p => !p.Hidden && Sections(p).Count > 0)
                .OrderBy(p => p.Title, StringComparer.OrdinalIgnoreCase).ToList();
        }

        internal sealed class Group
        {
            public string Name;
            public List<Row> Rows;
        }

        // The page's rows, section by section: a mod's own rows first, then its config entries.
        internal static List<Group> Sections(ModPage page)
        {
            bool advanced = ScarfPlugin.ShowAdvanced.Value;
            var rows = page.Custom.Where(r => advanced || !page.AdvancedSections.Contains(r.Section ?? "")).ToList();
            if (page.Config != null)
                foreach (var def in page.Config.Keys.ToList())
                {
                    var entry = page.Config[def];
                    if (entry == null || page.HiddenEntries.Contains(entry) || Tag(entry, "Browsable") == false) continue;
                    if (!advanced && (page.AdvancedSections.Contains(def.Section) || page.AdvancedEntries.Contains(entry) || Tag(entry, "IsAdvanced") == true)) continue;
                    try { rows.Add(FromEntry(page, entry)); }
                    catch (Exception e) { ScarfPlugin.Logger.LogWarning($"{page.Title}: can't show {def.Section}.{def.Key}: {e.Message}"); }
                }
            return rows.GroupBy(r => r.Section ?? "").Select(g => new Group { Name = g.Key, Rows = g.ToList() }).ToList();
        }

        // A bool field or property of one of the entry's tag objects (the ConfigurationManagerAttributes convention).
        private static bool? Tag(ConfigEntryBase entry, string name)
        {
            var tags = entry.Description?.Tags;
            if (tags == null) return null;
            foreach (var tag in tags)
            {
                if (tag == null) continue;
                var type = tag.GetType();
                object value = type.GetField(name)?.GetValue(tag) ?? type.GetProperty(name)?.GetValue(tag);
                if (value is bool b) return b;
            }
            return null;
        }

        private static Row FromEntry(ModPage page, ConfigEntryBase entry)
        {
            var type = entry.SettingType;
            var row = new Row
            {
                Section = entry.Definition.Section,
                Label = page.Names.TryGetValue(entry, out var name) ? name : Words(entry.Definition.Key),
                Description = (entry.Description?.Description ?? "").Trim(),
                Entry = entry,
            };
            string def = Describe(entry.DefaultValue);
            if (def.Length > 0) row.Description += (row.Description.Length > 0 ? "\n" : "") + "Default: " + def;
            if (page.RestartEntries.Contains(entry)) row.Description += (def.Length > 0 ? ". " : "\n") + "Takes effect after a restart";
            var accepted = entry.Description?.AcceptableValues;

            if (type == typeof(bool))
            {
                row.Kind = RowKind.Option;
                row.GetIndex = () => (bool)entry.BoxedValue ? 1 : 0;
                row.SetIndex = i => entry.BoxedValue = i == 1;
            }
            else if (type == typeof(KeyCode))
            {
                row.Kind = RowKind.Key;
                row.GetKey = () => (KeyCode)entry.BoxedValue;
                row.SetKey = k => entry.BoxedValue = k;
            }
            else if (type.IsEnum || IsGeneric(accepted, typeof(AcceptableValueList<>)))
            {
                object[] values = type.IsEnum && !IsGeneric(accepted, typeof(AcceptableValueList<>))
                    ? Enum.GetValues(type).Cast<object>().ToArray()
                    : ((Array)accepted.GetType().GetProperty("AcceptableValues").GetValue(accepted)).Cast<object>().ToArray();
                string[] names = values.Select(v => type.IsEnum ? Words(v.ToString()) : Describe(v)).ToArray();
                row.Kind = RowKind.Option;
                row.Options = () => names;
                row.GetIndex = () => Math.Max(0, Array.FindIndex(values, v => Equals(v, entry.BoxedValue)));
                row.SetIndex = i => entry.BoxedValue = values[Mathf.Clamp(i, 0, values.Length - 1)];
            }
            else if (IsNumber(type))
            {
                bool whole = type != typeof(float) && type != typeof(double) && type != typeof(decimal);
                row.GetValue = () => Convert.ToSingle(entry.BoxedValue);
                row.SetValue = v => entry.BoxedValue = Convert.ChangeType(whole ? Mathf.Round(v) : v, type);
                if (page.Ranges.TryGetValue(entry, out var r))
                {
                    row.Kind = RowKind.Slider; row.Min = r.min; row.Max = r.max;
                    row.Step = r.step > 0f ? r.step : whole ? 1f : (r.max - r.min) / 100f;
                }
                else if (IsGeneric(accepted, typeof(AcceptableValueRange<>)))
                {
                    row.Kind = RowKind.Slider;
                    row.Min = Convert.ToSingle(accepted.GetType().GetProperty("MinValue").GetValue(accepted));
                    row.Max = Convert.ToSingle(accepted.GetType().GetProperty("MaxValue").GetValue(accepted));
                    row.Step = whole ? 1f : NiceStep((row.Max - row.Min) / 100f);
                }
                else
                {
                    row.Kind = RowKind.Step;
                    float d = Mathf.Abs(Convert.ToSingle(entry.DefaultValue));
                    row.Step = whole ? (d >= 1000f ? 100f : d >= 100f ? 10f : 1f) : NiceStep(Mathf.Max(d, 1f) / 20f);
                    // What the type itself can hold; the larger ones have no limit that anybody would step to.
                    if (type.Name.StartsWith("U") || type == typeof(byte)) { row.HasMin = true; row.Min = 0f; }
                    if (type == typeof(byte)) { row.HasMax = true; row.Max = byte.MaxValue; }
                    else if (type == typeof(ushort)) { row.HasMax = true; row.Max = ushort.MaxValue; }
                    else if (type == typeof(sbyte)) { row.HasMin = row.HasMax = true; row.Min = sbyte.MinValue; row.Max = sbyte.MaxValue; }
                    else if (type == typeof(short)) { row.HasMin = row.HasMax = true; row.Min = short.MinValue; row.Max = short.MaxValue; }
                }
            }
            else if (type == typeof(Color))
            {
                row.Kind = RowKind.Color;
                row.GetColor = () => (Color)entry.BoxedValue;
                row.SetColor = c => entry.BoxedValue = c;
            }
            else
            {
                // Everything else is edited the way it is written in the config file.
                row.Kind = RowKind.Text;
                row.GetText = () => type == typeof(string) ? (string)entry.BoxedValue : entry.GetSerializedValue();
                row.SetText = s => { if (type == typeof(string)) entry.BoxedValue = s; else entry.SetSerializedValue(s); };
            }
            return row;
        }

        private static bool IsGeneric(object o, Type open) => o != null && o.GetType().IsGenericType && o.GetType().GetGenericTypeDefinition() == open;

        private static bool IsNumber(Type t) => t == typeof(int) || t == typeof(float) || t == typeof(double) || t == typeof(long) || t == typeof(short)
            || t == typeof(byte) || t == typeof(uint) || t == typeof(ulong) || t == typeof(ushort) || t == typeof(sbyte) || t == typeof(decimal);

        // 1, 2 or 5 times a power of ten, at or below the given step.
        private static float NiceStep(float raw)
        {
            if (raw <= 0f) return 0.01f;
            float pow = Mathf.Pow(10f, Mathf.Floor(Mathf.Log10(raw)));
            float m = raw / pow;
            return (m >= 5f ? 5f : m >= 2f ? 2f : 1f) * pow;
        }

        private static string Describe(object v) => v switch
        {
            null => "",
            bool b => b ? "On" : "Off",
            float f => f.ToString("0.###"),
            double d => d.ToString("0.###"),
            Color c => Converters.Hex(c),
            _ => v.ToString(),
        };

        // "RunAheadOfPresent" -> "Run ahead of present", "FPSCap" -> "FPS cap".
        internal static string Words(string key)
        {
            if (string.IsNullOrEmpty(key) || key.Contains(' ')) return key;
            var words = new List<string>();
            var cur = new StringBuilder();
            for (int i = 0; i < key.Length; i++)
            {
                char c = key[i];
                bool boundary = i > 0 && (c == '_' || (char.IsUpper(c) && (!char.IsUpper(key[i - 1]) || (i + 1 < key.Length && char.IsLower(key[i + 1]))))
                                         || (char.IsDigit(c) && !char.IsDigit(key[i - 1])));
                if (boundary && cur.Length > 0) { words.Add(cur.ToString()); cur.Clear(); }
                if (c != '_') cur.Append(c);
            }
            if (cur.Length > 0) words.Add(cur.ToString());
            for (int i = 1; i < words.Count; i++)
                if (!(words[i].Length > 1 && words[i].All(ch => char.IsUpper(ch) || char.IsDigit(ch)))) words[i] = words[i].ToLowerInvariant();
            return string.Join(" ", words);
        }
    }
}
