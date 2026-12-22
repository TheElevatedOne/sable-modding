using System;
using Picnic;
using UnityEngine;

namespace Unmasked
{
    // Thin MonoBehaviour: hotkeys, game speed and the overlay.
    internal sealed class UnmaskedDriver : MonoBehaviour
    {
        public UnmaskedDriver(IntPtr ptr) : base(ptr) { }

        private bool speedApplied, hudHidden;

        private void Update()
        {
            try { Tick(); }
            catch (Exception e) { UnmaskedPlugin.Logger.LogError(e); enabled = false; }
        }

        private void Tick()
        {
            bool playing = Game.InGameplay;
            if (Down(UnmaskedPlugin.OverlayKey.Value)) UnmaskedPlugin.ShowOverlay.Value = !UnmaskedPlugin.ShowOverlay.Value;
            if (Down(UnmaskedPlugin.HudKey.Value)) UnmaskedPlugin.HideHud = !UnmaskedPlugin.HideHud;
            bool hide = UnmaskedPlugin.HideHud && playing;
            if (hide != hudHidden) { hudHidden = hide; Menus.HudVisible = !hide; }
            if (playing)
            {
                if (Down(UnmaskedPlugin.SavePositionKey.Value)) Travel.Save();
                if (Down(UnmaskedPlugin.ReturnKey.Value)) Travel.Return();
                if (Down(UnmaskedPlugin.NoClipKey.Value)) UnmaskedPlugin.Cheat(() => Cheats.NoClip = !Cheats.NoClip);
                if (Down(UnmaskedPlugin.SpeedKey.Value)) { UnmaskedPlugin.MarkCheated(); UnmaskedPlugin.GameSpeed = UnmaskedPlugin.GameSpeed == 1f ? 4f : 1f; }
                // Only while playing: the game's own pauses (menus, loading) keep their time scale.
                float speed = UnmaskedPlugin.GameSpeed;
                if (speed != 1f) { Time.timeScale = speed; speedApplied = true; }
                else if (speedApplied) { Time.timeScale = 1f; speedApplied = false; }
            }
            Overlay.Tick(UnmaskedPlugin.ShowOverlay.Value && playing);
        }

        private static bool Down(KeyCode key) => key != KeyCode.None && Input.GetKeyDown(key);
    }
}
