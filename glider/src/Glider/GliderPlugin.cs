using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace Glider
{
    [BepInPlugin(Guid, Name, Version)]
    public sealed class GliderPlugin : BasePlugin
    {
        public const string Guid = "com.elevated.glider";
        public const string Name = "Glider";
        public const string Version = "0.1.0";

        internal static GliderPlugin Instance { get; private set; }
        internal Harmony Harmony { get; private set; }

        public override void Load()
        {
            Instance = this;
            Harmony = new Harmony(Guid);
            AddComponent<GliderDriver>();
            Optimizations.LoadAll(this);
            Log.LogInfo($"{Name} {Version} loaded, {Optimizations.EnabledCount}/{Optimizations.Count} optimizations on");
        }
    }
}
