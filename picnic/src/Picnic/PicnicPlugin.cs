using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace Picnic
{
    // Loads the library. Mods that use Picnic add [BepInDependency(PicnicPlugin.Guid)] to their plugin.
    [BepInPlugin(Guid, Name, Version)]
    public sealed class PicnicPlugin : BasePlugin
    {
        public const string Guid = "com.elevated.picnic";
        public const string Name = "Picnic";
        public const string Version = "0.1.0";

        internal static PicnicPlugin Instance { get; private set; }
        internal Harmony Harmony { get; private set; }

        // For testing: Scarf and ConfigurationManager only list these with their advanced settings shown.
        private static BepInEx.Configuration.ConfigDescription Testing(string text) =>
            new BepInEx.Configuration.ConfigDescription(text, null, new ConfigurationManagerAttributes { IsAdvanced = true });

        public override void Load()
        {
            Instance = this;
            PicnicLog.Init(Log);
            Harmony = new Harmony(Guid);    // hooks are installed by the parts that need them, when they are first used
            if (Config.Bind("Safety", "BlockSteamAchievements", false,
                    "Stop all achievements and stats from reaching Steam (for cheating or testing without touching your account).").Value)
                Achievements.BlockSteam = true;
            AddComponent<PicnicDriver>();
            int auto = Config.Bind("Debug", "AutoContinueSlot", -2, Testing("Load a save from the title screen by itself, without input (testing). -2 = off, -1 = most recent slot, 0-2 = that slot.")).Value;
            if (auto >= -1) TitleFlow.ContinueFromTitle(auto);
            if (Config.Bind("Debug", "FrameLog", false, Testing("Write a per-frame CSV (position, frame time, scenes) and mark hitches over 25 ms. Passive.")).Value)
                FrameLog.Start();
            if (Config.Bind("Debug", "UnlockExploration", false, Testing("On gameplay start: open the start gate, unlock the bike and gliding (testing).")).Value)
                Game.GameplayEntered += Cheats.UnlockExploration;
            if (Config.Bind("Debug", "SelfTest", false, Testing("Log what each part of the API returns when gameplay starts.")).Value)
                SelfTest.Install();
            PicnicLog.Info($"{Name} {Version} loaded");
        }
    }

    // The settings-menu convention of BepInEx mods (read by field name, every mod carries its own copy).
    internal sealed class ConfigurationManagerAttributes
    {
        public bool? IsAdvanced;
        public bool? Browsable;
    }
}
