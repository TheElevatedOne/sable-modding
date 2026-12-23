using System.Collections.Generic;

namespace Picnic
{
    // The game's achievements. Unlocking goes through the game's platform layer, so on Steam it unlocks the
    // real Steam achievement.
    public static class Achievements
    {
        public static AchievementManager Manager => Singletons.Get<AchievementManager>();

        // While true, achievements and stats never reach Steam (the game still thinks they did). Also set by
        // [Safety] BlockSteamAchievements in Picnic's config. The block takes effect once the game has initialised
        // Steam (before the title screen); SteamBlockActive tells when it is in place.
        public static bool BlockSteam
        {
            get => AchievementBlocker.Wanted;
            set { AchievementBlocker.Wanted = value; if (value) AchievementBlocker.TryInstall(); }
        }

        // True when BlockSteam is on and the block is actually in place.
        public static bool SteamBlockActive => AchievementBlocker.Wanted && AchievementBlocker.Installed;

        // The game is connected to Steam. Without Steam there is nothing to block.
        public static bool SteamRunning => AchievementBlocker.SteamRunning;

        // Steam calls stopped by BlockSteam so far.
        public static int BlockedSteamCalls => AchievementBlocker.BlockedCalls;

        public static IEnumerable<AchievementDefinition> All
        {
            get
            {
                var defs = Manager?.AchievementDefinitions;
                if (defs == null) yield break;
                foreach (var d in defs) yield return d;
            }
        }

        public static AchievementDefinition Find(string id) => Manager?.FindDefinition(id);

        // As the game tracks it locally (condition met / unlocked flag).
        public static bool IsUnlocked(AchievementDefinition def) => def != null && (def.IsUnlocked || def.IsConditionMet);

        // 0..1
        public static float Progress(AchievementDefinition def) => def?.Progress ?? 0f;

        // Unlocks one achievement. Returns false if the achievement system isn't ready.
        public static bool Unlock(AchievementDefinition def)
        {
            var m = Manager;
            if (m == null || def == null) return false;
            m.SetAchievementProgress(def, 1f);
            m.HandleAchievementUpdated(def);
            m.UnlockAchievementsInQueue();
            return true;
        }

        public static bool Unlock(string id) => Unlock(Find(id));

        public static int UnlockAll()
        {
            int n = 0;
            foreach (var d in All) if (Unlock(d)) n++;
            return n;
        }

        public static void SetProgress(AchievementDefinition def, float progress) => Manager?.SetAchievementProgress(def, progress);
    }
}
