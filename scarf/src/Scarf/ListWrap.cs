using System;
using BepInEx.Configuration;
using HarmonyLib;
using UIComponents.Layout.Components.Lists;
using UIComponents.Values.Enums;
using UnityEngine;

namespace Scarf
{
    // The game's lists stop at their ends. With this, one more press at the top goes to the bottom, and one more at the
    // bottom to the top, in every menu that is a list from top to bottom: the settings and their categories, the pages
    // of the mods, the title menu. A direction that is held down still stops at the end, so nothing runs in circles.
    internal static class ListWrap
    {
        internal static ConfigEntry<bool> Enabled;

        private static IntPtr pressed;      // the list that is taking a fresh press of a button right now
        private static int index;           // where that list stood before the game moved it

        internal static void Bind(ConfigFile config) =>
            Enabled = config.Bind("Menus", "WrapAround", true, "At the top of a list, Up goes to its bottom; at the bottom, Down goes to its top. For all menus of the game.");

        internal static void Begin(UiList list, UiPlayerInput input) =>
            pressed = Enabled.Value && input.WasPressed && list != null && list.axis == UiInputAxis.Vertical ? list.Pointer : IntPtr.Zero;

        internal static void End() => pressed = IntPtr.Zero;

        // Before the game moves the list: the row it is on, or -1 if this move is none of ours.
        internal static int Before(UiList list)
        {
            if (pressed == IntPtr.Zero || list.Pointer != pressed) return -1;
            index = list.index;
            return list.Index;
        }

        // After it: a list that stayed where it was is at its end, and goes to the other one. (The row the list is on
        // can be the one under the mouse: `at`. What a move changes is the list's own index.)
        internal static void After(UiList list, int at, bool forward)
        {
            if (at < 0) return;
            pressed = IntPtr.Zero;
            if (list.index != index) return;
            var children = list.children;
            int count = children?.Count ?? 0, target = -1;
            if (forward) { for (int i = 0; i < at && target < 0; i++) if (Accepted(children[i])) target = i; }
            else for (int i = count - 1; i > at && target < 0; i--) if (Accepted(children[i])) target = i;
            if (target >= 0) list.Index = target;
        }

        // The rows the game itself moves to: those that exist and, if they are objects of the scene, are shown.
        private static bool Accepted(UIComponents.Interfaces.IUiPlayerInputHandler child)
        {
            if (child == null) return false;
            var component = child.TryCast<Component>();
            return component == null || component.gameObject.activeSelf;
        }
    }

    [HarmonyPatch(typeof(UiList), nameof(UiList.HandleInput))]
    internal static class ListInputPatch
    {
        private static void Prefix(UiList __instance, UiPlayerInput input) => ListWrap.Begin(__instance, input);
        private static void Postfix() => ListWrap.End();
    }

    [HarmonyPatch(typeof(UiList), nameof(UiList.HandleVerticalListInput))]
    internal static class ListVerticalInputPatch
    {
        private static void Prefix(UiList __instance, UiPlayerInput input) => ListWrap.Begin(__instance, input);
        private static void Postfix() => ListWrap.End();
    }

    [HarmonyPatch(typeof(UiList), nameof(UiList.GoToNext))]
    internal static class ListNextPatch
    {
        private static void Prefix(UiList __instance, out int __state) => __state = ListWrap.Before(__instance);
        private static void Postfix(UiList __instance, int __state) => ListWrap.After(__instance, __state, true);
    }

    [HarmonyPatch(typeof(UiList), nameof(UiList.GoToPrevious))]
    internal static class ListPreviousPatch
    {
        private static void Prefix(UiList __instance, out int __state) => __state = ListWrap.Before(__instance);
        private static void Postfix(UiList __instance, int __state) => ListWrap.After(__instance, __state, false);
    }
}
