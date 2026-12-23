using System;
using System.Collections.Generic;
using HarmonyLib;
using UIComponents.Screens;

namespace Picnic
{
    // Conversations (Ink stories): who talks, what is said, what can be answered.
    public static class Dialogue
    {
        // The conversation going on, or null. Only known once something of this class was used before it began.
        public static InkStory Story { get { Watch(); return story != null ? story : null; } }
        public static bool Active => Story != null;

        // The line on screen and the answers to choose from.
        public static string Text => Quests.Ink?.CurrentText;
        public static IReadOnlyList<string> Choices => Quests.Ink?.CurrentChoices is { } c && Active ? (string[])c : Array.Empty<string>();

        // Goes on to the next line, or picks an answer. Both do what the player's button does.
        public static bool Continue() => Active && Menus.Select();
        public static bool Choose(int index)
        {
            if (!Active || !DialogueScreen.CurrentlyShowingChoices || index < 0 || index >= Choices.Count) return false;
            var screen = UnityEngine.Object.FindObjectOfType<DialogueScreen>();
            if (screen?.choicesList == null) return false;
            screen.choicesList.Index = index;
            return Menus.Select();
        }

        // Starts a conversation by its Ink address ("Knot" or "Knot.Stitch"), as if the player had walked up to it.
        public static bool Start(InkStory with, string address)
        {
            if (with == null || Active) return false;
            with.StartStory(address);
            return true;
        }

        public static event Action<InkStory> Started { add { Watch(); started += value; } remove => started -= value; }
        public static event Action<InkStory> Ended { add { Watch(); ended += value; } remove => ended -= value; }

        // Every new line that is shown.
        public static event Action<string> Line { add { Watch(); line += value; } remove => line -= value; }

        private static Action<InkStory> started, ended;
        private static Action<string> line;
        private static InkStory story;
        private static bool watching;

        private static void Watch()
        {
            var harmony = PicnicPlugin.Instance?.Harmony;
            if (watching || harmony == null) return;
            watching = true;
            try
            {
                harmony.Patch(AccessTools.Method(typeof(InkStory), nameof(InkStory.OnInkStoryStart)), postfix: new HarmonyMethod(typeof(Dialogue), nameof(StartPostfix)));
                harmony.Patch(AccessTools.Method(typeof(InkStory), nameof(InkStory.OnInkStoryEnd)), postfix: new HarmonyMethod(typeof(Dialogue), nameof(EndPostfix)));
                harmony.Patch(AccessTools.PropertySetter(typeof(DialogueScreen), nameof(DialogueScreen.CurrentStoryLine)), postfix: new HarmonyMethod(typeof(Dialogue), nameof(LinePostfix)));
            }
            catch (Exception e) { PicnicLog.Error("Dialogue hooks failed: " + e.Message); }
        }

        private static void StartPostfix(InkStory __instance) { story = __instance; Safe.Invoke(started, __instance, nameof(Started)); }
        private static void EndPostfix(InkStory __instance) { story = null; Safe.Invoke(ended, __instance, nameof(Ended)); }
        private static void LinePostfix(string value) { if (!string.IsNullOrWhiteSpace(value)) Safe.Invoke(line, value, nameof(Line)); }
    }
}
