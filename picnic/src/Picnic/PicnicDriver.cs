using System;
using GameTemplate;
using UnityEngine;

namespace Picnic
{
    // Runs Picnic's per-frame work and feeds its events. The game's state is polled instead of hooked because its
    // state machine changes state from native code that a hook on SetCurrentState doesn't see.
    internal sealed class PicnicDriver : MonoBehaviour
    {
        public PicnicDriver(IntPtr ptr) : base(ptr) { }

        private sealed class Work
        {
            public string Name;
            public Action Run;
            public int Errors;
        }

        // Each part runs on its own: one that fails doesn't take the others with it, and stops after three errors.
        private static readonly Work[] works =
        {
            new Work { Name = "achievement blocker", Run = AchievementBlocker.Tick },
            new Work { Name = "message bus", Run = Events.Tick },
            new Work { Name = "game events", Run = GameEvents.Tick },
            new Work { Name = "photo mode", Run = PhotoMode.Tick },
            new Work { Name = "game state", Run = WatchState },
            new Work { Name = "menus", Run = Menus.Tick },
            new Work { Name = "cheats", Run = Cheats.Tick },
            new Work { Name = "title screen", Run = TitleFlow.Tick },
            new Work { Name = "frame log", Run = FrameLog.Tick },
            new Work { Name = "scripted input", Run = Control.Tick },
        };

        private static StateMachine stateMachine;
        private static IntPtr lastState;
        private static int searchCooldown;

        private void Update()
        {
            foreach (var w in works)
            {
                if (w.Errors >= 3) continue;
                try { w.Run(); }
                catch (Exception e) { PicnicLog.Error($"{w.Name}{(++w.Errors >= 3 ? " stopped" : "")}: {e}"); }
            }
        }

        private static void WatchState()
        {
            if (stateMachine == null)
            {
                if (--searchCooldown > 0) return;
                searchCooldown = 30;
                stateMachine = FindObjectOfType<StateMachine>();
                if (stateMachine == null) return;
            }

            var state = stateMachine._currentState;
            var ptr = state?.Pointer ?? IntPtr.Zero;
            if (ptr == lastState) return;
            lastState = ptr;
            Game.OnStateChanged(state);
        }
    }
}
