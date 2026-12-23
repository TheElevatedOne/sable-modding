using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;

namespace Scarf
{
    // Where the menu is: the list of mods, a mod, one of its sections, or a colour being mixed. Opening a row goes one
    // level deeper, Back returns to the row it was opened from.
    internal sealed partial class ModsMenu
    {
        private sealed class Level
        {
            public string Title = "";
            public string Summary = "";         // shown while no row is highlighted
            public ModPage Page;                // rebuilt when this page changes
            public int Version;
            public Func<List<Row>> Rows;
            public int Index;                   // the row the next level was opened from
        }

        // A mod with more settings than fit on the screen shows its sections first.
        private const int OnePageRows = 9;

        private readonly List<Level> levels = new List<Level>();
        private Level Current => levels[levels.Count - 1];

        private void Open(Level level)
        {
            Current.Index = list.index;
            levels.Add(level);
            keepIndex = 0;
            rebuild = true;
        }

        private void Leave()
        {
            levels.RemoveAt(levels.Count - 1);
            keepIndex = Current.Index;
            rebuild = true;
        }

        private Level ModList() => new Level
        {
            Rows = () =>
            {
                var pages = Discovery.Pages();
                var rows = pages.Select(p => new Row { Kind = RowKind.Button, Label = p.Title, Description = p.Summary, Pressed = () => Open(Mod(p)) }).ToList();
                if (pages.Sum(p => Discovery.Sections(p).Sum(s => s.Rows.Count)) >= 40)
                    rows.Add(new Row { Kind = RowKind.Text, Label = "Search", Description = "Finds settings of all mods by name or description.", GetText = () => "", SetText = text => { if (text.Trim().Length > 0) Open(Search(text.Trim())); } });
                return rows;
            },
        };

        private Level Mod(ModPage page) => new Level
        {
            Title = page.Title, Summary = page.Summary, Page = page,
            Rows = () =>
            {
                var sections = Discovery.Sections(page);
                var rows = new List<Row> { Header(page.Title) };
                bool split = !page.OnePage && sections.Count > 1 && sections.Sum(s => s.Rows.Count) > OnePageRows;
                foreach (var s in sections)
                {
                    if (split && s.Name.Length > 0)
                    {
                        rows.Add(new Row { Kind = RowKind.Button, Label = Discovery.Words(s.Name), Description = string.Join(", ", s.Rows.Select(r => r.Label)), Pressed = () => Open(Section(page, s.Name)) });
                        continue;
                    }
                    if (s.Name.Length > 0) rows.Add(Header(Discovery.Words(s.Name)));
                    rows.AddRange(s.Rows.Select(Prepare));
                }
                AddReset(rows, sections.SelectMany(s => s.Rows), "every setting of this mod");
                return rows;
            },
        };

        private Level Section(ModPage page, string name) => new Level
        {
            Title = page.Title + ": " + Discovery.Words(name), Page = page,
            Rows = () =>
            {
                var rows = new List<Row> { Header(page.Title + " \u2013 " + Discovery.Words(name)) };
                var section = Discovery.Sections(page).FirstOrDefault(s => s.Name == name)?.Rows ?? new List<Row>();
                rows.AddRange(section.Select(Prepare));
                AddReset(rows, section, "the settings of this section");
                return rows;
            },
        };

        private Level Search(string text) => new Level
        {
            Title = "Search: " + text,
            Rows = () =>
            {
                var rows = new List<Row> { Header("Search: " + text) };
                foreach (var page in Discovery.Pages())
                {
                    bool Has(string s) => s != null && s.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
                    var hits = Discovery.Sections(page).SelectMany(s => s.Rows).Where(r => Has(r.Label) || Has(r.Description)).ToList();
                    if (hits.Count == 0) continue;
                    rows.Add(Header(page.Title));
                    rows.AddRange(hits.Select(Prepare));
                }
                if (rows.Count == 1) rows.Add(new Row { Kind = RowKind.Button, Label = "Nothing found", Pressed = Leave });
                return rows;
            },
        };

        private static Row Header(string text) => new Row { Kind = RowKind.Header, Label = text };

        // Colours open a level of their own.
        private Row Prepare(Row row)
        {
            if (row.Kind != RowKind.Color) return row;
            string Label() { var c = Safe(row, row.GetColor, Color.white); return $"{row.Label}: <color=#{Hex(c, false)}>\u25a0\u25a0\u25a0</color> {Hex(c, c.a < 1f)}"; }
            return new Row { Kind = RowKind.Button, Section = row.Section, Label = row.Label, Description = row.Description, LiveLabel = Label, Pressed = () => Open(Mix(row, Label)) };
        }

        private Level Mix(Row row, Func<string> label) => new Level
        {
            Title = row.Label, Summary = row.Description,
            Rows = () =>
            {
                Row Part(string name, int i) => new Row
                {
                    Kind = RowKind.Slider, Label = name, Description = row.Description, Min = 0f, Max = 255f, Step = 1f,
                    GetValue = () => Mathf.Round(row.GetColor()[i] * 255f),
                    SetValue = v => { var c = row.GetColor(); c[i] = v / 255f; row.SetColor(c); },
                };
                return new List<Row>
                {
                    Header(row.Label), Part("Red", 0), Part("Green", 1), Part("Blue", 2), Part("Opacity", 3),
                    new Row
                    {
                        Kind = RowKind.Text, Label = "Code", Description = "The colour as RRGGBB or RRGGBBAA.",
                        GetText = () => Hex(row.GetColor(), row.GetColor().a < 1f),
                        SetText = s => { if (Converters.TryHex(s, out var c)) row.SetColor(c); },
                    },
                    new Row { Kind = RowKind.Button, Label = row.Label, LiveLabel = label, Description = "Back to the settings.", Pressed = Leave },
                };
            },
        };

        private static string Hex(Color c, bool alpha) => alpha ? Converters.Hex(c) : Converters.Hex(c).Substring(0, 6);

        // The last row of a page with config entries. Has to be pressed twice.
        private void AddReset(List<Row> rows, IEnumerable<Row> shown, string what)
        {
            var entries = shown.Select(r => r.Entry).Where(e => e != null).ToList();
            if (entries.Count == 0) return;
            float armed = -10f;
            bool Changed(ConfigEntryBase e) => !Equals(e.BoxedValue, e.DefaultValue);
            rows.Add(new Row
            {
                Kind = RowKind.Button, Label = "Reset", Description = $"Puts {what} back to its default. Press twice.",
                LiveLabel = () => Time.unscaledTime - armed < 4f ? "Press again to reset" : entries.Exists(Changed) ? "Reset to defaults" : "Reset to defaults (nothing changed)",
                Pressed = () =>
                {
                    nextRefresh = 0f;
                    if (Time.unscaledTime - armed >= 4f) { armed = Time.unscaledTime; return; }
                    armed = -10f;
                    foreach (var e in entries) if (Changed(e)) e.BoxedValue = e.DefaultValue;
                    keepIndex = list.index;
                    rebuild = true;
                },
            });
        }
    }
}
