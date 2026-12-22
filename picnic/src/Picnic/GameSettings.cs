namespace Picnic
{
    // The game's settings (audio, display, controls, accessibility). Change a property, then call Apply().
    public static class GameSettings
    {
        public static global::Settings.SettingsManager Manager => Singletons.Get<global::Settings.SettingsManager>();

        public static float MusicVolume { get => Manager?.NormalizedMusicVolume ?? 0f; set { if (Manager != null) Manager.NormalizedMusicVolume = value; } }
        public static float SfxVolume { get => Manager?.NormalizedSFXVolume ?? 0f; set { if (Manager != null) Manager.NormalizedSFXVolume = value; } }
        public static FramerateOption Framerate { get => Manager?.Framerate ?? FramerateOption.None; set { if (Manager != null) Manager.Framerate = value; } }
        public static DrawDistance DrawDistance { get => Manager?.DrawDistance ?? DrawDistance.Default; set { if (Manager != null) Manager.DrawDistance = value; } }
        public static ShadowQuality ShadowQuality { get => Manager?.ShadowQuality ?? ShadowQuality.Default; set { if (Manager != null) Manager.ShadowQuality = value; } }
        public static float FieldOfView { get => Manager?.NormalizedFOV ?? 0f; set { if (Manager != null) Manager.NormalizedFOV = value; } }
        public static bool PhotoModeEnabled { get => Manager?.PhotoModeEnabled ?? false; set { if (Manager != null) Manager.PhotoModeEnabled = value; } }
        public static bool EasyFishing { get => Manager?.EasyFishing ?? false; set { if (Manager != null) Manager.EasyFishing = value; } }

        // Applies changed settings to the game (audio, display, gameplay).
        public static void Apply()
        {
            var m = Manager;
            if (m == null) return;
            m.UpdateAudioSettings();
            m.UpdateDisplaySettings();
            m.UpdateGameplaySettings();
        }
    }
}
