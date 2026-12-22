using UnityEngine;

namespace Picnic
{
    // Sable's glider (the hoverbike).
    public static class Bike
    {
        // The vehicle, or null outside gameplay / before it is built.
        public static Vehicle Vehicle => SableGameManager.MainVehicle;

        public static bool Exists => Vehicle != null;
        public static GameObject GameObject => Exists ? Vehicle.gameObject : null;
        public static Transform Transform => Exists ? Vehicle.transform : null;
        public static Vector3 Position => Exists ? Vehicle.transform.position : Vector3.zero;
        public static bool EngineOn => Exists && Vehicle.EngineOn;
        public static bool Grounded => Exists && Vehicle.Grounded;
    }
}
