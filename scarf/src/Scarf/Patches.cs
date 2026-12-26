using HarmonyLib;
using UIComponents.Screens;

namespace Scarf
{
    [HarmonyPatch(typeof(SettingsBase), nameof(SettingsBase.Initialize))]
    internal static class InitializePatch
    {
        private static void Prefix(SettingsBase __instance) => ModsMenu.BeforeInitialize(__instance);
        private static void Postfix(SettingsBase __instance) => ModsMenu.AfterInitialize(__instance);
    }

    // The game makes its settings objects anew every time the screen opens.
    [HarmonyPatch(typeof(SettingsBase), nameof(SettingsBase.InitialiseSubSettings))]
    internal static class SubSettingsPatch
    {
        private static void Postfix(SettingsBase __instance) => ModsMenu.AfterInitialize(__instance);
    }

    // The game highlights the row under the mouse when the pointer enters it. Scarf's lists scroll, which moves rows
    // under a resting pointer: only a pointer that actually moved may change the highlight there.
    [HarmonyPatch(typeof(UIComponents.Layout.Components.Lists.UiList), nameof(UIComponents.Layout.Components.Lists.UiList.OnMouseOverChild))]
    internal static class MouseOverPatch
    {
        private static bool Prefix(UIComponents.Layout.Components.Lists.UiList __instance) => !ModsMenu.IgnoreHover(__instance);
    }

    // The menu around the page has keys of its own: 1 and 2 change its tab, others close it. While a text or a key is
    // being typed none of them may act.
    [HarmonyPatch(typeof(UIComponents.Layout.Components.UiCanvas), nameof(UIComponents.Layout.Components.UiCanvas.HandleInput))]
    internal static class CanvasInputPatch
    {
        private static bool Prefix() => !ModsMenu.Typing;
    }

    [HarmonyPatch(typeof(SettingsBase), nameof(SettingsBase.HandleInput))]
    internal static class HandleInputPatch
    {
        // false = Scarf took the input (Back inside a mod's page, a key being bound).
        private static bool Prefix(SettingsBase __instance, UiPlayerInput input) => !ModsMenu.OnInput(__instance, input);
    }
}
