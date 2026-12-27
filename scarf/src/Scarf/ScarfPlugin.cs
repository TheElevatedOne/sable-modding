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
        internal static BepInEx.Configuration.ConfigEntry<bool> ShowAdvanced;

        // What the menus are showing right now (for test tools).
        public static string DebugState() => ModsMenu.DebugState();
        public static string DebugTyped() => ModsMenu.DebugTyped();
        public static string DebugWrongBars() => ModsMenu.DebugWrongBars();
        public static string DebugRow() => ModsMenu.DebugRow(out _);
        public static UnityEngine.Transform DebugRowObject() { ModsMenu.DebugRow(out var row); return row; }

        public override void Load()
        {
            Logger = Log;
            Converters.Add();
            ListWrap.Bind(Config);
            ShowAdvanced = Config.Bind("Menus", "ShowAdvanced", false, "Also show the settings mods mark as advanced: tuning values, status and debug tools.");
            ShowAdvanced.SettingChanged += (_, __) => { foreach (var page in ModSettings.Pages.Values) page.Refresh(); };
            ModSettings.For(this).Name(ShowAdvanced, "Show advanced settings");
            new HarmonyLib.Harmony(Guid).PatchAll(typeof(ScarfPlugin).Assembly);
            AddComponent<ScarfDriver>();
            Log.LogInfo($"{Name} {Version} loaded");
        }
    }
}
