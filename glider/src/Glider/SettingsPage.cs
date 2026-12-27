using System.Runtime.CompilerServices;
using Glider.Tools;
using Scarf;

namespace Glider
{
    // Glider's page in the in-game settings. Only used if the Scarf mod is installed: nothing else in Glider may
    // mention Scarf's types.
    internal static class SettingsPage
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Build(GliderPlugin plugin)
        {
            var page = ModSettings.For(plugin);
            page.Summary = "Makes the game run faster. Every fix can be switched while playing.";
            page.Toggle("General", "Glider", "Glider as a whole. Off puts the game back the way it runs without Glider, right away, so you can feel the difference. Every fix keeps its own setting.",
                    () => Optimizations.Master.Value, on => Optimizations.Master.Value = on)
                .Choice("General", "Preset", Presets.Description, () => Presets.Names, () => System.Array.IndexOf(Presets.Names, Presets.Current),
                    i => { Presets.Apply(Presets.Names[i]); page.Refresh(); })
                .Button("General", "Compare with Glider off", "Measures with Glider and then without. Stand still, or drive the same way for both.", () => Measure.Start(true))
                .Info("General", "Last result", "Of the last measurement.", () => Measure.Busy ? "measuring..." : Measure.Last ?? "none yet");
            page.Hide(Optimizations.Master);

            // The rest is for tuning and for finding out what a fix does: shown with Scarf's "Show advanced settings".
            page.Button(Measure.Section, "Measure the frame rate", "Close the menu and play on: the result is shown under General and written to the log.", () => Measure.Start(false));
            page.Info("Status", "Glider's own work", "Main thread time Glider's own checks take.", () => $"{GliderDriver.CostMs:0.00} ms per frame");
            foreach (var o in Optimizations.All)
                page.Info("Status", o.Name, o.Description, () => o.Error != null ? "stopped: " + o.Error : !o.Running ? "off" : o.Status.Length > 0 ? o.Status : "on");
            page.AdvancedSection("Status", Measure.Section, "Experimental");
            var switches = new System.Collections.Generic.HashSet<BepInEx.Configuration.ConfigEntryBase>();
            foreach (var o in Optimizations.All) switches.Add(o.Enabled);
            foreach (var entry in plugin.Config)
                if (!switches.Contains(entry.Value)) page.Advanced(entry.Value);     // the numbers behind the fixes
        }
    }
}
