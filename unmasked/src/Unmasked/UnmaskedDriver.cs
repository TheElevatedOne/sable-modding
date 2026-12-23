using System;
using Il2CppInterop.Runtime.Attributes;
using Picnic;
using UnityEngine;

namespace Unmasked
{
    // Thin MonoBehaviour: hotkeys, game speed and the overlay.
    internal sealed class UnmaskedDriver : MonoBehaviour
    {
        public UnmaskedDriver(IntPtr ptr) : base(ptr) { }

        private bool speedApplied, hudHidden;
        private readonly int[] errors = new int[3];

        private void Update()
        {
            // Separately, so that a failing part doesn't take the others with it.
            Run(0, "hotkeys", Hotkeys);
            Run(1, "game speed and HUD", Apply);
            Run(2, "overlay", ShowOverlay);
        }

        [HideFromIl2Cpp]
        private void Run(int part, string name, Action tick)
        {
            if (errors[part] >= 3) return;
            try { tick(); }
            catch (Exception e) { UnmaskedPlugin.Logger.LogError($"{name}{(++errors[part] >= 3 ? " switched off" : "")}: {e}"); }
        }

        private void Hotkeys()
        {
            if (Down(UnmaskedPlugin.OverlayKey.Value)) UnmaskedPlugin.ShowOverlay.Value = !UnmaskedPlugin.ShowOverlay.Value;
            if (Down(UnmaskedPlugin.HudKey.Value)) UnmaskedPlugin.HideHud = !UnmaskedPlugin.HideHud;
            if (!Game.InGameplay) return;
            if (Down(UnmaskedPlugin.SavePositionKey.Value)) Travel.Save();
            if (Down(UnmaskedPlugin.ReturnKey.Value)) Travel.Return();
            if (Down(UnmaskedPlugin.NoClipKey.Value)) UnmaskedPlugin.Cheat(() => Cheats.NoClip = !Cheats.NoClip);
            if (Down(UnmaskedPlugin.SpeedKey.Value)) { UnmaskedPlugin.MarkCheated(); UnmaskedPlugin.GameSpeed = UnmaskedPlugin.GameSpeed == 1f ? 4f : 1f; }
        }

        private void Apply()
        {
            bool playing = Game.InGameplay;
            bool hide = UnmaskedPlugin.HideHud && playing;
            if (hide != hudHidden) { hudHidden = hide; Menus.HudVisible = !hide; }
            if (!playing) return;
            // Only while playing: the game's own pauses (menus, loading) keep their time scale.
            float speed = UnmaskedPlugin.GameSpeed;
            if (speed != 1f) { Time.timeScale = speed; speedApplied = true; }
            else if (speedApplied) { Time.timeScale = 1f; speedApplied = false; }
        }

        private void ShowOverlay() => Overlay.Tick(UnmaskedPlugin.ShowOverlay.Value && Game.InGameplay);

        private static bool Down(KeyCode key) => key != KeyCode.None && Input.GetKeyDown(key);
    }
}
