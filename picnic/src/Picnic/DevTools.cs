namespace Picnic
{
    // The developer switches the game still ships (DebugCommands) that work in the release build and don't touch the
    // save. (Its render debug views, DebugView and CamDebugMode, can be set but change nothing on screen.)
    public static class DevTools
    {
        // The game's built-in FPS counter.
        public static bool FpsCounter
        {
            get => DebugCommands.FPSCounter;
            set { if (Cheats.EnsureDebugCommands()) DebugCommands.FPSCounter = value; }
        }
    }
}
