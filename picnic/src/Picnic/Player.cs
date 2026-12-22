using UnityEngine;

namespace Picnic
{
    // Sable herself.
    public static class Player
    {
        // The character controller, or null outside gameplay.
        public static SableCharacterController Character => SableGameManager.MainCharacter;

        public static bool Exists => Character != null;
        public static GameObject GameObject => Exists ? Character.gameObject : null;
        public static Transform Transform => Exists ? Character.transform : null;
        public static Vector3 Position => Exists ? Character.transform.position : Vector3.zero;

        public static PlayerCameras Cameras => Game.Manager?.PlayerCameras;

        // Name of the character's movement state, e.g. "GroundedState", "ClimbingState", "DrivingState", "HoverState".
        public static string MovementState => Exists ? Character.CurrentStateName?.Name : null;

        // True if the given object is (part of) the player.
        public static bool Is(GameObject obj) => obj != null && SableGameManager.IsThisThePlayer(obj);

        // What Sable is allowed to do (jump, climb, glide, drive, run, call the bike, compass, markers, ...).
        public static CharacterCapabilities Abilities
        {
            get => Exists ? Character.Actions : 0;
            set { if (Exists) Character.Actions = value; }
        }

        public static bool Can(CharacterCapabilities ability) => Exists && Character.CanDoAction(ability);

        public static void Grant(CharacterCapabilities ability) => Abilities |= ability;
        public static void Revoke(CharacterCapabilities ability) => Abilities &= ~ability;

        // Moves Sable. Off the bike only; physics may nudge her onto the ground.
        public static void Teleport(Vector3 position)
        {
            if (!Exists) return;
            var rb = Character.GetComponent<Rigidbody>();
            if (rb != null) { rb.position = position; rb.velocity = Vector3.zero; }
            Character.transform.position = position;
        }

        // Stamina regeneration and sprint drain (per second, as the game uses them).
        public static float StaminaRechargeRate
        {
            get => Exists ? Character.StaminaRechargeRate : 0f;
            set { if (Exists) Character.StaminaRechargeRate = value; }
        }

        public static float SprintStaminaRate
        {
            get => Exists ? Character.SprintStaminaRate : 0f;
            set { if (Exists) Character.SprintStaminaRate = value; }
        }
    }
}
