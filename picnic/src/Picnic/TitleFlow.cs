using System;
using Core.GameManagerStates;
using UIComponents;
using UIComponents.Values.Enums;
using UnityEngine;

namespace Picnic
{
    // Gets from the game's start to gameplay without any real input: "Press any button" through the game's own
    // MenuInput broadcast, then the saved slot loaded with the same message the title screen's load menu sends.
    //
    // Safety: the load is only sent once the title screen has finished initializing and the save index lists the
    // slot as used with a real save time. (Starting a load before the index was read is what once made the game
    // rewrite its save index empty.) If that never happens the flow just gives up and does nothing.
    public static class TitleFlow
    {
        public enum Step { Idle, WaitPressStart, WaitSaves, Loading, Done, Failed }

        public static Step Current { get; private set; } = Step.Idle;
        public static string LastMessage { get; private set; } = "";
        public static event Action<Step> StepChanged;

        private static int wantedSlot = -1;
        private static float stepStart, nextTry, savesReadySince, nextDiag;
        private static int tries;

        // Starts the flow. slot = -1: the most recently saved slot. Returns false if gameplay already runs.
        public static bool ContinueFromTitle(int slot = -1)
        {
            if (Game.InGameplay) return false;
            Control.KeepInputActiveInBackground(); // otherwise the game and its input pause without window focus
            wantedSlot = slot;
            tries = 0;
            savesReadySince = -1f;
            Set(Step.WaitPressStart, "waiting for the press-start handler");
            return true;
        }

        public static void Cancel() => Set(Step.Idle, "cancelled");

        private static void Set(Step s, string msg)
        {
            Current = s;
            LastMessage = msg;
            stepStart = Time.realtimeSinceStartup;
            PicnicLog.Info($"TitleFlow: {s} at {stepStart:0.0} s ({msg})");
            Safe.Invoke(StepChanged, s, "TitleFlow.StepChanged");
        }

        internal static void Tick()
        {
            if (Current == Step.Idle || Current == Step.Done || Current == Step.Failed) return;
            float now = Time.realtimeSinceStartup;
            var state = Game.CurrentState;
            if (Game.InGameplay || state?.TryCast<LoadGameplayScenesState>() != null)
            {
                Set(Step.Done, "gameplay is loading");
                return;
            }
            var title = state?.TryCast<TitleScreenState>();
            if (title == null)
            {
                if (now - stepStart > 180f) Set(Step.Failed, "no title screen within 3 minutes");
                return;
            }

            switch (Current)
            {
                case Step.WaitPressStart:
                    // The handler is registered once the intro is over; a press before that is ignored anyway.
                    var input = SableGameManager.MenuInput;
                    if (now >= nextDiag) { nextDiag = now + 10f; PicnicLog.Info($"TitleFlow: menuInput={(input != null)} handler={(input?.broadcastAction != null)} initializing={title.initializing} slots={Saves.SlotCount} titleActive={(title.titleScreen != null && title.titleScreen.gameObject.activeInHierarchy)}"); }
                    // "Press any button" waits while initializing is still true; the press starts loading the saves.
                    if (tries > 0 && !title.initializing) { Set(Step.WaitSaves, "saves loaded, title menu open"); return; }
                    if (input == null || input.broadcastAction == null) return;
                    if (now < nextTry) return;
                    if (++tries > 10) { Set(Step.Failed, "press start had no effect"); return; }
                    // "Press any button" is OpeningSequenceState, pushed on top of the title screen. It waits for the
                    // game's ControllerInputBroadcast message (what a key press becomes), then pops itself, and the
                    // title screen loads the save index (TitleScreenState.OnPopEnter -> InitPlatformAndSaves).
                    Events.Publish(new Messages.UI.ControllerInputBroadcast(new UiPlayerInput { InputType = UiPlayerInputType.Select, WasPressed = true, IsBeingPressed = true }));
                    nextTry = now + 3f;
                    return;

                case Step.WaitSaves:
                    int slot = wantedSlot >= 0 ? wantedSlot : Saves.MostRecentSlot;
                    bool ready = !title.initializing && slot >= 0 && Saves.IsSlotUsed(slot) && Saves.GetSlot(slot).LastSaved.Year > 2000;
                    if (!ready) { savesReadySince = -1f; if (now - stepStart > 60f) Set(Step.Failed, "save index never showed the slot"); return; }
                    if (savesReadySince < 0f) savesReadySince = now;
                    if (now - savesReadySince < 2f) return; // let the title screen settle
                    if (Saves.Load(slot)) Set(Step.Loading, $"loading slot {slot}: {Saves.GetSlot(slot)}");
                    else Set(Step.Failed, $"load of slot {slot} refused");
                    return;

                case Step.Loading:
                    if (now - stepStart > 60f) Set(Step.Failed, "load did not start");
                    return;
            }
        }
    }
}
