using UIComponents.Screens;
using UnityEngine;

namespace Picnic
{
    // The game's photo mode. The player opens it; this tells about it and lifts its limits.
    public static class PhotoMode
    {
        public static bool Active => PhotoModeState.IsActive;

        // Its screen, with the camera's settings, or null while it is closed.
        public static PhotoModeScreen Screen => Active ? Object.FindObjectOfType<PhotoModeScreen>() : null;

        // Lets the photo camera fly as far as it likes and through walls. (The game keeps it within 150 m.)
        public static bool Unlimited { get; set; }

        private static PhotoModeScreen screen;
        private static Pose start;
        private static int mask;

        internal static void Tick()
        {
            bool on = Unlimited && Active;
            if (!on)
            {
                if (screen != null) { screen.collisionMask = mask; if (Active) screen.startingCameraPose = start; }
                screen = null;
                return;
            }
            if (screen == null)
            {
                screen = Screen;
                if (screen == null) return;
                start = screen.startingCameraPose;
                mask = screen.collisionMask;
            }
            screen.collisionMask = 0;
            var cam = Camera.main;
            // The distance is measured from where the camera started: that point comes along.
            if (cam != null) screen.startingCameraPose = new Pose(cam.transform.position, start.rotation);
        }
    }
}
