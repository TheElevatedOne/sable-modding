using UnityEngine;

namespace Picnic
{
    // Time of day, days and weather.
    public static class World
    {
        public static TimeOfDayManager TimeOfDayManager => SableGameManager.TimeOfDayManager;

        // Current time of day as the game stores it.
        public static float TimeOfDay => global::TimeOfDayManager.TimeOfDay;

        // Number of in-game days that have passed.
        public static int Day => global::TimeOfDayManager.CurrentDayCount;

        // Current wind vector used by the shaders and cloth.
        public static Vector3 Wind => WeatherManager.CurrentWind;

        public static WeatherManager Weather => Singletons.Get<WeatherManager>();
    }
}
