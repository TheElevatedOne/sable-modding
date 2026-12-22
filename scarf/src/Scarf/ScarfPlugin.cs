using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;

namespace Scarf
{
    // Adds a Mods page to the game's settings screen. Works on its own: every installed plugin's config shows up.
    // Mods that want more (names, buttons, order) add [BepInDependency(ScarfPlugin.Guid)] and use ModSettings.
    [BepInPlugin(Guid, Name, Version)]
    public sealed class ScarfPlugin : BasePlugin
    {
        public const string Guid = "com.elevated.scarf";
        public const string Name = "Scarf";
        public const string Version = "0.1.0";

        internal static ManualLogSource Logger;

        // What the menus are showing right now (for test tools).
        public static string DebugState() => ModsMenu.DebugState();

        public override void Load()
        {
            Logger = Log;
            new HarmonyLib.Harmony(Guid).PatchAll(typeof(ScarfPlugin).Assembly);
            AddComponent<ScarfDriver>();
            Log.LogInfo($"{Name} {Version} loaded");
        }
    }
}
