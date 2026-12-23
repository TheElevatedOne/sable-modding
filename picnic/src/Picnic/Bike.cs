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

        // Sable is riding.
        public static bool Riding => Player.MovementState == "DrivingState";

        // Puts Sable on the bike or takes her off, as loading a save does: at once, without the animation. The bike has
        // to be near her; see Cheats.Travel or Summon.
        public static bool Mount()
        {
            if (!Exists || !Player.Exists || Riding || !Game.InGameplay) return false;
            Player.Character._stateMachine.ForceNextState(new DrivingState(Vehicle));
            return true;
        }

        public static bool Dismount()
        {
            if (!Riding || !Game.InGameplay) return false;
            Player.Character._stateMachine.ForceNextState(new GroundedState());
            return true;
        }

        // Sets the bike down next to Sable, standing still.
        public static bool Summon()
        {
            if (!Exists || !Player.Exists || Riding) return false;
            var at = Player.Position + Player.Transform.right * 3f + Vector3.up * 1.5f;
            var body = Vehicle.GetComponent<Rigidbody>();
            if (body != null) { body.velocity = Vector3.zero; body.angularVelocity = Vector3.zero; body.position = at; }
            Vehicle.transform.position = at;
            return true;
        }
    }
}
