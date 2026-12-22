namespace Picnic
{
    // The game keeps most of its global systems as singleton assets (PlayerInventory, QuestLog, SaveManager,
    // WeatherManager, AudioManager, AchievementManager, FishingManager, ItemDatabase, ...). This gets any of them.
    public static class Singletons
    {
        // The loaded instance of a singleton asset, or null if it isn't loaded yet.
        public static T Get<T>() where T : SingletonAsset
        {
            try { return SingletonAsset.Instance<T>(); }
            catch { return null; }
        }
    }
}
