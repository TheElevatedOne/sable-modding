using System;
using GameTemplate;
using Core.GameManagerStates;
using UnityEngine;

namespace Picnic
{
    // Game state and lifecycle events. Everything here is main-thread only, like the game itself.
    public static class Game
    {
        private static SableGameManager manager;
        private static Action ready;

        // The game's central manager (holds the character, vehicle, cameras, UI canvases, ...). Null very early on.
        public static SableGameManager Manager
        {
            get
            {
                if (manager == null) manager = UnityEngine.Object.FindObjectOfType<SableGameManager>();
                return manager;
            }
        }

        // The game's current top-level state (title screen, main menu, gameplay, ...), or null before the first one.
        public static AbstractState CurrentState { get; private set; }

        // Short name of the current state, e.g. "TitleScreenState", "GameplayState", "MainMenuState".
        public static string CurrentStateName => CurrentState?.GetIl2CppType().Name;

        // True while the player is in the world (not on the title screen or in the pause menu).
        public static bool InGameplay => CurrentState?.TryCast<GameplayState>() != null;

        // True while a conversation or a cutscene runs: the player can't move and the pause menu can't be opened.
        public static bool InScene => CurrentState?.TryCast<GameplayState>() is { } gameplay && gameplay.CurrentlyInInkOrTimeline;

        // True once a save has been loaded and the player has been in the world at least once.
        public static bool IsReady { get; private set; }

        // Raised once, the first time gameplay starts. Handlers added later are called immediately.
        public static event Action Ready
        {
            add
            {
                if (IsReady) Safe.Invoke(value, "Game.Ready");
                else ready += value;
            }
            remove => ready -= value;
        }

        // Raised on every top-level state change, with the new state.
        public static event Action<AbstractState> StateChanged;

        // Raised every time the player enters the world (after loading a save or leaving the pause menu).
        public static event Action GameplayEntered;

        // Raised every time the player leaves the world (pause menu, title screen, ...).
        public static event Action GameplayExited;

        internal static void OnStateChanged(AbstractState state)
        {
            bool wasGameplay = InGameplay;
            CurrentState = state;
            bool isGameplay = InGameplay;
            PicnicLog.Info($"State: {CurrentStateName}");

            Safe.Invoke(StateChanged, state, "Game.StateChanged");
            if (isGameplay && !wasGameplay)
            {
                if (!IsReady) MarkReady();
                Safe.Invoke(GameplayEntered, "Game.GameplayEntered");
            }
            else if (wasGameplay && !isGameplay)
            {
                Safe.Invoke(GameplayExited, "Game.GameplayExited");
            }
        }

        private static void MarkReady()
        {
            IsReady = true;
            var handlers = ready;
            ready = null;
            Safe.Invoke(handlers, "Game.Ready");
        }
    }
}
