using System.Collections.Generic;
using Core.GameManagerStates;
using GameTemplate;
using Messages.UI.ModalMessages;
using UIComponents;
using UIComponents.Layout.Components;
using UIComponents.Values.Enums;

namespace Picnic
{
    // Drives the game's menus from code, the same way a controller would, plus direct actions for the main screens.
    //
    //   Menus.Press(UiPlayerInputType.Down); Menus.Press(UiPlayerInputType.Select);
    //   Menus.OpenPauseMenu(); Menus.ClosePauseMenu(); Menus.ChooseModalOption(0);
    public static class Menus
    {
        public static UiController Controller => Game.Manager?.UiController;

        // Canvases that are open right now (pause menu, dialogue, trading, title screen, ...).
        public static IEnumerable<UiCanvas> OpenCanvases
        {
            get
            {
                var set = Controller?.activeScreens;
                if (set == null) yield break;
                foreach (var c in set) if (c != null) yield return c;
            }
        }

        // The canvas that receives input: the last one opened with exclusive input, else any open one.
        public static UiCanvas FocusedCanvas
        {
            get
            {
                var c = UiCanvas.lastOpenedCanvasWithExclusiveInput;
                if (c != null && c.IsOpened) return c;
                foreach (var open in OpenCanvases) if (open.IsOpened) return open;
                return null;
            }
        }

        public static bool AnyMenuOpen => FocusedCanvas != null;

        // Sends one button press (down + up) to the focused canvas. Returns false if no canvas takes input.
        public static bool Press(UiPlayerInputType input)
        {
            var canvas = FocusedCanvas;
            if (canvas == null) return false;
            canvas.TryHandleInput(new UiPlayerInput { InputType = input, WasPressed = true, IsBeingPressed = true });
            canvas.TryHandleInput(new UiPlayerInput { InputType = input, WasReleased = true });
            return true;
        }

        // Buttons of the game's menu input, sent the same way a real press arrives (see Send).
        public enum Button { AnyKey, Select, Back, Up, Down, Left, Right, NextTab, PreviousTab, NextTabInner, PreviousTabInner, OpenMenu, MenuOptions }

        // Sends a button through the game's own menu input (MenuInput), exactly like a controller or keyboard
        // press: the action is marked pressed for this input tick and broadcast to every listener. This reaches
        // everything a player can press, including "Press any button" and the title menu, which don't go
        // through the canvases that Press() talks to.
        public static bool Send(Button button)
        {
            var input = SableGameManager.MenuInput;
            var actions = input?.Actions;
            if (actions == null) return false;
            InControl.PlayerAction action = button switch
            {
                Button.AnyKey => actions.AnyKeyAction,
                Button.Select => actions.Select,
                Button.Back => actions.Back,
                Button.Up => actions.Up,
                Button.Down => actions.Down,
                Button.Left => actions.Left,
                Button.Right => actions.Right,
                Button.NextTab => actions.NextTab_Outer,
                Button.PreviousTab => actions.PreviousTab_Outer,
                Button.NextTabInner => actions.NextTab_Inner,
                Button.PreviousTabInner => actions.PreviousTab_Inner,
                Button.OpenMenu => actions.OpenMenu,
                Button.MenuOptions => actions.MenuOptions,
                _ => null,
            };
            if (action == null) return false;
            action.CommitWithState(true, InControl.InputManager.CurrentTick, UnityEngine.Time.unscaledDeltaTime);
            input.broadcastAction?.Invoke(action);
            return true;
        }

        // Title screen: gets past "Press any button to start" to the title menu (Continue is selected first).
        public static bool PressStart() => Send(Button.AnyKey);

        public static bool Select() => Press(UiPlayerInputType.Select);
        public static bool Back() => Press(UiPlayerInputType.Back);
        public static bool Up() => Press(UiPlayerInputType.Up);
        public static bool Down() => Press(UiPlayerInputType.Down);
        public static bool Left() => Press(UiPlayerInputType.Left);
        public static bool Right() => Press(UiPlayerInputType.Right);
        public static bool NextTab() => Press(UiPlayerInputType.NextTabOuter);
        public static bool PreviousTab() => Press(UiPlayerInputType.PreviousTabOuter);

        // Answers the open two-option / confirmation modal (0 = first option).
        public static void ChooseModalOption(int index) => Events.Publish(new OnModalChoiceMade(index));

        // The game opens its pause menu only while nothing else has the stage: no conversation or cutscene, no loading
        // screen, no tutorial page.
        public static bool CanOpenPauseMenu
        {
            get
            {
                var loading = GameManagerCore.LoadingScreen;
                return Game.InGameplay && !Game.InScene && !TutorialManager.BlockingMainMenu &&
                    (loading == null || loading.CurrentState == EAnimateOnOffState.Off);
            }
        }

        // Gameplay: opens the pause menu (journal/inventory/map/settings) on the next frame. False if the game wouldn't.
        public static bool OpenPauseMenu()
        {
            var gameplay = Game.CurrentState?.TryCast<GameplayState>();
            if (gameplay == null || !CanOpenPauseMenu) return false;
            gameplay._tryMainMenuState = true;
            return true;
        }

        // Gameplay: opens the map screen on the next frame. False if the game wouldn't.
        public static bool OpenMap()
        {
            var gameplay = Game.CurrentState?.TryCast<GameplayState>();
            if (gameplay == null || !CanOpenPauseMenu) return false;
            gameplay._tryMainMenuState = true;
            gameplay._tryOpenMapScreen = true;
            return true;
        }

        public static bool PauseMenuOpen => MainMenuState.IsActive;

        // Closes the pause menu and returns to gameplay, from any page of it.
        //
        // The way the back button does it at the top of the menu: the canvas closes its screens first, which take
        // their lists down, and then tells the state. (The state's own OnCloseRequested alone leaves the screens
        // open: the next opening fills the clothing lists a second time, the clothing page throws, and the menu
        // never appears while the world stands still.) Where the canvas refuses, inside a page, it is closed the way
        // the game does before a fast travel from the map.
        public static bool ClosePauseMenu()
        {
            var menu = Game.CurrentState?.TryCast<MainMenuState>();
            if (menu == null) return false;
            if (closing != null && closing.Pointer == menu.Pointer) return true;
            var canvas = menu.menuCanvas;
            if (canvas != null && canvas.IsOpened)
            {
                canvas.Close();
                if (!canvas.IsOpened) { closing = menu; closingForced = false; return true; }     // it calls the state itself
            }
            if (canvas != null) canvas.ForceClose();
            closing = menu; closingForced = true; closingSince = UnityEngine.Time.frameCount;
            return true;
        }

        private static MainMenuState closing;
        private static bool closingForced;
        private static int closingSince;

        // Called every frame by PicnicDriver: lets a forced close finish before the state is told.
        internal static void Tick()
        {
            if (closing == null) return;
            var menu = Game.CurrentState?.TryCast<MainMenuState>();
            if (menu == null || menu.Pointer != closing.Pointer) { closing = null; return; }
            if (!closingForced || UnityEngine.Time.frameCount <= closingSince) return;
            var canvas = menu.menuCanvas;
            if (canvas != null && canvas.IsAnimating && UnityEngine.Time.frameCount - closingSince < 120) return;
            closing = null;
            menu.OnCloseRequested();
        }

        // Pause menu: quits to the title screen without saving.
        public static bool QuitToTitle()
        {
            var menu = Game.CurrentState?.TryCast<MainMenuState>();
            if (menu == null) return false;
            menu.QuitToTitle();
            return true;
        }

        // Title screen: quits the game.
        public static bool QuitGame()
        {
            var title = Game.CurrentState?.TryCast<TitleScreenState>();
            if (title == null) return false;
            title.QuitGame();
            return true;
        }

        // Hides or shows the whole HUD/UI, like the game's debug "ui" toggle.
        public static bool HudVisible
        {
            get => DebugCommands.UiEnabled;
            set { Cheats.EnsureDebugCommands(); DebugCommands.UiEnabled = value; }
        }
    }
}
