using System.Collections.Generic;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Glider.Tools;
using HarmonyLib;

namespace Glider
{
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency("com.elevated.scarf", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class GliderPlugin : BasePlugin
    {
        public const string Guid = "com.elevated.glider";
        public const string Name = "Glider";
        public const string Version = "0.1.0";

        internal static GliderPlugin Instance { get; private set; }
        internal Harmony Harmony { get; private set; }

        // Every optimization, in the order they were applied.
        public static IReadOnlyList<Optimization> All => Optimizations.All;

        // An optimization by its config name, or null.
        public static Optimization Find(string name) => Optimizations.Find(name);

        public override void Load()
        {
            Instance = this;
            Harmony = new Harmony(Guid);
            AddComponent<GliderDriver>();
            Measure.Bind(Config);
            Optimizations.LoadAll(this);
            Presets.Verify();
            if (IL2CPPChainloader.Instance.Plugins.ContainsKey("com.elevated.scarf")) SettingsPage.Build(this);
            Log.LogInfo($"{Name} {Version} loaded, {Optimizations.RunningCount}/{Optimizations.All.Count} optimizations on");
        }
    }
}
