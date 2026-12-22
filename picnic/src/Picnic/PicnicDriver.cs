using System;
using GameTemplate;
using UnityEngine;

namespace Picnic
{
    // Watches the game each frame and feeds Picnic's events. Polling instead of a Harmony hook because the game's
    // state machine changes state from native code that a hook on SetCurrentState doesn't see.
    internal sealed class PicnicDriver : MonoBehaviour
    {
        public PicnicDriver(IntPtr ptr) : base(ptr) { }

        private StateMachine stateMachine;
        private IntPtr lastState;
        private int searchCooldown;

        private void Update()
        {
            AchievementBlocker.Tick();
            Cheats.Tick();
            TitleFlow.Tick();
            FrameLog.Tick();
            Control.Tick();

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
