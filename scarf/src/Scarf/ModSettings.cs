using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using UnityEngine;

namespace Scarf
{
    // Scarf's API. Without any of this a mod's config entries already appear on its page; use it to add buttons,
    // live values and settings that aren't config entries, or to tidy up how entries are shown.
    //
    //   var page = ModSettings.For(this);                                  // in your plugin's Load()
    //   page.Button("Cheats", "Give all items", "One of everything.", () => Cheats.GiveAllItems());
    //   page.Toggle("Cheats", "No clip", "Fly through walls.", () => Cheats.NoClip, v => Cheats.NoClip = v);
    //   page.Range(mySpeedEntry, 0f, 10f, 0.5f).Name(mySpeedEntry, "Speed").Hide(myInternalEntry);
    public static class ModSettings
    {
        internal static readonly Dictionary<string, ModPage> Pages = new Dictionary<string, ModPage>();

        // The page of a plugin (made on first use). Its config entries are listed automatically.
        public static ModPage For(BasePlugin plugin)
        {
            if (plugin == null) throw new ArgumentNullException(nameof(plugin));
            var meta = BepInEx.MetadataHelper.GetMetadata(plugin);
            var page = For(meta.GUID, meta.Name);
            page.Config = plugin.Config;
            return page;
        }

        // A page that doesn't belong to a plugin's config file (or before the plugin instance exists).
        public static ModPage For(string guid, string title)
        {
            if (!Pages.TryGetValue(guid, out var page)) Pages[guid] = page = new ModPage(guid, title);
            return page;
        }

        // Raised when a page is shown or its rows changed, e.g. to refresh state a mod shows there.
        public static event Action<ModPage> PageOpened;
        internal static void RaiseOpened(ModPage page)
        {
            try { PageOpened?.Invoke(page); } catch (Exception e) { ScarfPlugin.Logger.LogError(e); }
        }
    }

    public sealed class ModPage
    {
        internal ModPage(string guid, string title) { Guid = guid; Title = title; }

        public string Guid { get; }
        // Name shown in the list of mods.
        public string Title { get; set; }
        // One line shown under the list while the mod is highlighted.
        public string Summary { get; set; } = "";
        // Keeps the mod out of the menu.
        public bool Hidden { get; set; }
        // A page with many rows shows its sections as pages of their own. True = everything on one page.
        public bool OnePage { get; set; }

        internal ConfigFile Config;
        internal readonly List<Row> Custom = new List<Row>();
        internal readonly HashSet<ConfigEntryBase> HiddenEntries = new HashSet<ConfigEntryBase>();
        internal readonly Dictionary<ConfigEntryBase, string> Names = new Dictionary<ConfigEntryBase, string>();
        internal readonly Dictionary<ConfigEntryBase, (float min, float max, float step)> Ranges = new Dictionary<ConfigEntryBase, (float, float, float)>();
        internal readonly HashSet<ConfigEntryBase> RestartEntries = new HashSet<ConfigEntryBase>();
        internal readonly HashSet<ConfigEntryBase> AdvancedEntries = new HashSet<ConfigEntryBase>();
        internal readonly HashSet<string> AdvancedSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal int Version;

        // ---- config entries

        public ModPage Hide(ConfigEntryBase entry) { HiddenEntries.Add(entry); Version++; return this; }
        public ModPage Name(ConfigEntryBase entry, string label) { Names[entry] = label; Version++; return this; }
        // Shows a numeric entry as a slider from min to max. step 0 = whole numbers for integers, 1/100 of the range otherwise.
        public ModPage Range(ConfigEntryBase entry, float min, float max, float step = 0f) { Ranges[entry] = (min, max, step); Version++; return this; }

        // Advanced: for tuning and debugging. Only shown while Scarf's "Show advanced settings" is on. A config entry can
        // say the same without Scarf: give its description a tag object with a bool field IsAdvanced = true (the
        // ConfigurationManagerAttributes class many BepInEx mods carry); Browsable = false keeps it out for good.
        public ModPage Advanced(params ConfigEntryBase[] entries) { foreach (var e in entries) AdvancedEntries.Add(e); Version++; return this; }
        // A whole section of the page, rows and config entries alike.
        public ModPage AdvancedSection(params string[] sections) { foreach (var s in sections) AdvancedSections.Add(s); Version++; return this; }

        // Notes that a change only counts after the game was restarted.
        public ModPage NeedsRestart(ConfigEntryBase entry) { RestartEntries.Add(entry); Version++; return this; }

        // ---- rows that aren't config entries (not saved by Scarf)

        public ModPage Button(string section, string label, string description, Action pressed) =>
            Add(new Row { Kind = RowKind.Button, Section = section, Label = label, Description = description, Pressed = pressed });

        public ModPage Toggle(string section, string label, string description, Func<bool> get, Action<bool> set) =>
            Add(new Row { Kind = RowKind.Option, Section = section, Label = label, Description = description, Options = null, GetIndex = () => get() ? 1 : 0, SetIndex = i => set(i == 1) });

        public ModPage Choice(string section, string label, string description, Func<string[]> options, Func<int> get, Action<int> set) =>
            Add(new Row { Kind = RowKind.Option, Section = section, Label = label, Description = description, Options = options, GetIndex = get, SetIndex = set });

        public ModPage Slider(string section, string label, string description, float min, float max, float step, Func<float> get, Action<float> set, Func<float, string> format = null) =>
            Add(new Row { Kind = RowKind.Slider, Section = section, Label = label, Description = description, Min = min, Max = max, Step = step, GetValue = get, SetValue = set, Format = format });

        // A number changed in steps with left/right, without limits.
        public ModPage Stepper(string section, string label, string description, float step, Func<float> get, Action<float> set, Func<float, string> format = null) =>
            Add(new Row { Kind = RowKind.Step, Section = section, Label = label, Description = description, Step = step, GetValue = get, SetValue = set, Format = format });

        // A read-only line whose value is refreshed while it is on screen.
        public ModPage Info(string section, string label, string description, Func<string> value) =>
            Add(new Row { Kind = RowKind.Info, Section = section, Label = label, Description = description, Text = value });

        public ModPage Key(string section, string label, string description, Func<KeyCode> get, Action<KeyCode> set) =>
            Add(new Row { Kind = RowKind.Key, Section = section, Label = label, Description = description, GetKey = get, SetKey = set });

        // A text, typed on the keyboard after pressing the row.
        public ModPage Text(string section, string label, string description, Func<string> get, Action<string> set) =>
            Add(new Row { Kind = RowKind.Text, Section = section, Label = label, Description = description, GetText = get, SetText = set });

        // A colour, mixed with sliders or typed as a code.
        public ModPage Color(string section, string label, string description, Func<Color> get, Action<Color> set) =>
            Add(new Row { Kind = RowKind.Color, Section = section, Label = label, Description = description, GetColor = get, SetColor = set });

        // Builds the page again, e.g. after the options of a Choice changed. The highlighted row stays where it is.
        public void Refresh() => Version++;

        private ModPage Add(Row row) { Custom.Add(row); Version++; return this; }
    }
}
