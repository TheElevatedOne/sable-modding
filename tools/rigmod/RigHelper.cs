using BepInEx;
using BepInEx.Unity.IL2CPP;
using FuryStudios.FurySDK;
using FuryStudios.FurySDK.Steam;
using HarmonyLib;

namespace RigHelper
{
    // The rig runs the game without the Steam client, so that a test never shows on the account. The game copes
    // with that except for one call: asking Steam for the language throws and the title screen never appears.
    [BepInPlugin("com.elevated.sable.righelper", "RigHelper", "0.1.0")]
    public sealed class RigHelperPlugin : BasePlugin
    {
        public override void Load() => new Harmony("com.elevated.sable.righelper").PatchAll(typeof(RigHelperPlugin).Assembly);
    }

    [HarmonyPatch(typeof(SteamPlatformSDK), nameof(SteamPlatformSDK.GetSystemLanguage))]
    internal static class SystemLanguagePatch
    {
        private static bool Prefix(ref Language __result) { __result = Language.English; return false; }
    }
}
