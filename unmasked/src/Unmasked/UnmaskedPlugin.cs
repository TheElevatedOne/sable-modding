using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Picnic;
using Scarf;
using UnityEngine;

namespace Unmasked
{
    // Debug and cheat menu. Everything is on its page in Settings > Mods (Scarf); the cheats themselves are Picnic's.
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency(PicnicPlugin.Guid)]
    [BepInDependency(ScarfPlugin.Guid)]
    public sealed class UnmaskedPlugin : BasePlugin
    {
        public const string Guid = "com.elevated.unmasked";
        public const string Name = "Unmasked";
        public const string Version = "0.1.0";

        internal static ManualLogSource Logger;
        internal static ConfigEntry<bool> AchievementsOff, ProtectAchievements, ShowOverlay;
        private static bool blockedBefore;
        internal static ConfigEntry<KeyCode> NoClipKey, OverlayKey, HudKey, SpeedKey, SavePositionKey, ReturnKey;
        internal static ConfigEntry<string> SavedPosition;

        // True once a cheat was used in this session.
        public static bool Cheated { get; private set; }
        // Game speed while playing (1 = normal). Menus are not affected.
        public static float GameSpeed { get; set; } = 1f;
        // The overlay with position, speed, state, time and frame rate (saved in the config).
        public static bool OverlayVisible { get => ShowOverlay.Value; set => ShowOverlay.Value = value; }
        // Hides the game's HUD while playing. Menus stay visible.
        public static bool HideHud { get; set; }

        public override void Load()
        {
            Logger = Log;
            AchievementsOff = Config.Bind("Achievements", "AchievementsOff", false,
                "Stop all achievements and stats from reaching Steam.");
            ProtectAchievements = Config.Bind("Achievements", "OffAfterCheating", true,
                "Once a cheat is used, stop achievements and stats from reaching Steam until the game is restarted.");
            blockedBefore = Achievements.BlockSteam;    // Picnic's own setting
            AchievementsOff.SettingChanged += (_, __) => ApplyAchievements();
            ProtectAchievements.SettingChanged += (_, __) => ApplyAchievements();
            ApplyAchievements();
            ShowOverlay = Config.Bind("Overlay", "ShowOverlay", false, "Show position, speed, state, time of day and frame rate while playing.");
            NoClipKey = Config.Bind("Hotkeys", "NoClip", KeyCode.None, "Toggles no clip while playing.");
            SpeedKey = Config.Bind("Hotkeys", "FastForward", KeyCode.None, "Switches the game speed between normal and 4x while playing.");
            OverlayKey = Config.Bind("Hotkeys", "Overlay", KeyCode.None, "Shows or hides the overlay.");
            HudKey = Config.Bind("Hotkeys", "HideHud", KeyCode.None, "Shows or hides the game's HUD.");
            SavePositionKey = Config.Bind("Hotkeys", "SavePosition", KeyCode.None, "Remembers where Sable stands.");
            ReturnKey = Config.Bind("Hotkeys", "ReturnToSavedPosition", KeyCode.None, "Travels back to the remembered position.");
            SavedPosition = Config.Bind("Travel", "SavedPosition", "", "The remembered positions (x y z name; ...), set with Save this position.");
            BuildPage();
            ModSettings.For(this).Hide(SavedPosition);
            AddComponent<UnmaskedDriver>();
            Log.LogInfo($"{Name} {Version} loaded");
        }

        // Runs a cheat: marks the session and, if wanted, puts the Steam block in place first.
        internal static void Cheat(Action action)
        {
            MarkCheated();
            action();
        }

        internal static void MarkCheated()
        {
            if (!Cheated) Logger.LogInfo("Cheat used" + (ProtectAchievements.Value ? ": Steam achievements are blocked for this session" : ""));
            Cheated = true;
            ApplyAchievements();
        }

        // Off if switched off here, after a cheat (when that is wanted), or by Picnic's own setting.
        private static void ApplyAchievements() =>
            Achievements.BlockSteam = blockedBefore || AchievementsOff.Value || (Cheated && ProtectAchievements.Value);

        private static string Times(float v) => v.ToString("0.##") + "x";

        private void BuildPage()
        {
            var page = ModSettings.For(this);
            page.Summary = "Cheats and debug tools. Cheats change the save you have loaded once the game saves.";

            page.Toggle("Player", "No clip", "Fly through everything. Move with the stick, up and down with jump and crouch.",
                    () => Cheats.NoClip, v => Cheat(() => Cheats.NoClip = v))
                .Slider("Player", "No clip speed", "How fast no clip moves.", 5f, 200f, 5f, () => Cheats.NoClipSpeed, v => Cheats.NoClipSpeed = v)
                .Toggle("Player", "Endless stamina", "Sprinting and climbing use no stamina.",
                    () => Cheats.InfiniteStamina, v => Cheat(() => Cheats.InfiniteStamina = v))
                .Stepper("Player", "Cuts", "Your money.", 100f, () => Inventory.Money, v => Cheat(() => Inventory.Money = Mathf.Max(0, (int)v)))
                .Slider("Player", "Movement speed", "How fast Sable walks, runs and sprints. 1 is normal.",
                    0.25f, 5f, 0.25f, () => Cheats.MoveSpeed, v => Cheat(() => Cheats.MoveSpeed = v), Times)
                .Slider("Player", "Glide speed", "Sideways speed while gliding. 1 is normal.", 0.5f, 5f, 0.25f, () => Cheats.GlideSpeed, v => Cheat(() => Cheats.GlideSpeed = v), Times)
                .Slider("Player", "Air control", "Steering while jumping and falling. 1 is normal.", 0.5f, 5f, 0.25f, () => Cheats.AirSpeed, v => Cheat(() => Cheats.AirSpeed = v), Times)
                .Slider("Player", "Gravity", "For everything in the world. 1 is normal.", 0.1f, 2f, 0.1f, () => Cheats.Gravity, v => Cheat(() => Cheats.Gravity = v), Times)
                .Button("Player", "Unlock all abilities", "Everything Sable can learn, including gliding.", () => Cheat(() => Cheats.UnlockAllAbilities()))
                .Button("Player", "Unlock the bike", "Makes the hoverbike callable and rideable as if the bike tutorial were done.", () => Cheat(() => Cheats.UnlockBike()));

            Travel.AddTo(page);

            page.Slider("Bike", "Bike speed", "Top speed and acceleration of the bike. 1 is normal.", 0.5f, 5f, 0.25f,
                    () => Cheats.BikeSpeed, v => Cheat(() => Cheats.BikeSpeed = v), Times)
                .Button("Bike", "Bring the bike here", "Sets the bike down next to Sable, wherever it is.", () => Cheat(() => Bike.Summon()))
                .Button("Bike", "Reset the bike", "The game's own bike reset.", () => Cheat(() => Cheats.ResetBike()))
                .Button("Bike", "Random bike", "Fits random bike parts.", () => Cheat(() => Cheats.RandomBike()));

            Looks.AddTo(page);
            QuestSkipper.AddTo(page);

            page.Button("Items", "Give all items", "One of every item.", () => Cheat(() => Cheats.GiveAllItems()))
                .Button("Items", "Unlock all clothing", "Every mask and piece of clothing.", () => Cheat(() => Cheats.UnlockAllClothing()))
                .Button("Items", "Unlock all bike parts", "Every bike part.", () => Cheat(() => Cheats.UnlockAllBikeParts()));
            ItemPicker.AddTo(page);

            page.Slider("World", "Time of day", "The hour, 0 to 24.", 0f, 24f, 0.25f, () => World.TimeOfDay, v => Cheat(() => Cheats.TimeOfDay = v),
                    v => $"{(int)v:00}:{(int)((v - (int)v) * 60f):00}")
                .Slider("World", "Day length", "Real minutes one in-game day takes. Shorter days pass faster.", 1f, 120f, 1f,
                    () => Cheats.DayLengthMinutes, v => Cheat(() => Cheats.DayLengthMinutes = v), v => v.ToString("0") + " min")
                .Toggle("World", "Day and night pass", "Off freezes the time of day.", () => Cheats.DayNightCycleRunning, v => Cheat(() => Cheats.DayNightCycleRunning = v))
                .Slider("World", "Game speed", "How fast time runs while playing. 1 is normal.", 0.25f, 8f, 0.25f, () => GameSpeed, v => { MarkCheated(); GameSpeed = v; },
                    v => v.ToString("0.##") + "x")
                .Button("World", "Open the start gate", "Opens the gate out of the starting canyon. No story progress is set.", () => Cheat(() => Cheats.OpenStartGate()))
                .Button("World", "Unlock all maps", "Every region's map, as if bought from its cartographer.", () => Cheat(() => Cheats.UnlockAllMaps()))
                .Button("World", "Reveal all map icons", "Marks every location on the map.", () => Cheat(() => Cheats.UnlockAllMapIcons()));

            page.Toggle("Camera", "Hide the HUD", "Hides the game's interface while playing. Menus stay visible.", () => HideHud, v => HideHud = v)
                .Toggle("Camera", "Photo camera without limits", "In the game's photo mode, lets the camera fly any distance and through walls.", () => PhotoMode.Unlimited, v => PhotoMode.Unlimited = v);

            // For looking into things: only shown with Scarf's "Show advanced settings".
            page.AdvancedSection("Debug", "Overlay");
            page.Toggle("Debug", "Game's FPS counter", "The frame counter the developers left in.", () => DevTools.FpsCounter, v => DevTools.FpsCounter = v)
                .Toggle("Debug", "Autosave", "Off stops the game from saving by itself.", () => Cheats.AutoSaveEnabled, v => Cheats.AutoSaveEnabled = v)
                .Button("Debug", "Save now", "Writes the save to disk.", () => Cheats.SaveToDisk())
                .Info("Debug", "Position", "Where Sable is.", () => Player.Exists ? Overlay.Format(Player.Position) : "-")
                ;
            page.Info("Achievements", "Steam achievements", "Off means nothing reaches Steam: no achievement, no stat.",
                () => !Achievements.SteamRunning ? "Steam isn't running" : Achievements.BlockSteam ? (Achievements.SteamBlockActive ? "off" : "switching off") : "on");
            page.Name(AchievementsOff, "Achievements off").Name(ProtectAchievements, "Off after cheating");
        }
    }
}
