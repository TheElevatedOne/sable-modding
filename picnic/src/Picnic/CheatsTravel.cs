using Core.GameManagerStates;
using UnityEngine;

namespace Picnic
{
    // Travelling and tuning: things that are applied over time by Cheats.Tick.
    public static partial class Cheats
    {
        // ---- travel

        private static bool travelPending;
        private static Vector3 travelPos, travelRot, travelBikePos, travelBikeRot;
        private static float travelRequested;

        // True from a Travel call until the game has started moving Sable.
        public static bool TravelPending => travelPending;

        // Moves Sable and the bike with the game's own fast travel (fade out, move, wait for the place to load,
        // fade in). Works from gameplay and from the pause menu, which is closed first. Rotations are euler angles.
        //
        // The game does this by giving its gameplay state a FastTravelState as the next state; the map screen ends up
        // there too. (Its developer command uses each location's trigger position instead of the stored arrival
        // points and can drop Sable through ground that has not loaded.)
        public static bool Travel(Vector3 position, Vector3 rotation, Vector3 bikePosition, Vector3 bikeRotation)
        {
            if (!Game.InGameplay && !Menus.PauseMenuOpen) return false;
            landing = null;
            travelPos = position; travelRot = rotation; travelBikePos = bikePosition; travelBikeRot = bikeRotation;
            travelPending = true;
            travelRequested = Time.realtimeSinceStartup;
            if (Menus.PauseMenuOpen) Menus.ClosePauseMenu();
            return true;
        }

        // Travels to a point, with the bike set down beside it.
        public static bool Travel(Vector3 position) => Travel(position, Player.Exists ? Player.Transform.eulerAngles : Vector3.zero,
            position + new Vector3(3f, 0.5f, 0f), Vector3.zero);

        // Travels to a point on the map (world x and z, see Map), e.g. a marker the player has set. The height of the
        // ground is only known there, so Sable arrives high up and is set down as soon as the ground has loaded.
        public static bool TravelToMap(Vector2 map)
        {
            var above = new Vector3(map.x, 600f, map.y);
            if (!Travel(above)) return false;
            landing = above;
            return true;
        }

        private static Vector3? landing;

        private static void TickLanding()
        {
            if (landing == null || travelPending || !Game.InGameplay || !Player.Exists) return;
            var above = landing.Value;
            if (Map.ToMap(Player.Position - above).magnitude > 100f) { if (Time.realtimeSinceStartup - travelRequested > 60f) landing = null; return; }
            if (!Map.Ground(Map.ToMap(above), out var ground))
            {
                // Held up there meanwhile, but not forever: there may be no ground at all.
                if (Time.realtimeSinceStartup - travelRequested > 60f) landing = null; else Player.Teleport(above);
                return;
            }
            landing = null;
            Player.Teleport(ground + Vector3.up);
            var bike = Bike.Exists ? Bike.Vehicle.GetComponent<Rigidbody>() : null;
            if (bike != null) { bike.position = ground + new Vector3(3f, 2f, 0f); bike.velocity = Vector3.zero; }
        }

        private static void TickTravel()
        {
            TickLanding();
            if (!travelPending) return;
            if (Time.realtimeSinceStartup - travelRequested > 15f) { travelPending = false; PicnicLog.Error("Travel: gameplay did not resume, cancelled"); return; }
            var gameplay = Game.CurrentState?.TryCast<GameplayState>();
            if (gameplay == null || gameplay.NextState != null) return;
            travelPending = false;
            gameplay.NextState = new FastTravelState(travelPos, travelRot, travelBikePos, travelBikeRot);
            PicnicLog.Info($"Travel: to {travelPos}");
        }

        // ---- tuning (1 = the game's own value; nothing here is saved)

        // Sable's speed on the ground (walking, running, sprinting).
        public static float MoveSpeed
        {
            get => moveSpeed;
            set { moveSpeed = value; if (value != 1f) MoveSpeedPatch.Install(); }
        }
        private static float moveSpeed = 1f;
        // Sideways speed while gliding.
        public static float GlideSpeed { get; set; } = 1f;
        // Steering speed in the air (jumping and falling).
        public static float AirSpeed { get; set; } = 1f;
        // The bike's top speed and engine power.
        public static float BikeSpeed { get; set; } = 1f;
        // Gravity for everything.
        public static float Gravity { get; set; } = 1f;

        private static float baseGlide, baseAir, baseAirForce;
        private static System.IntPtr tunedCharacter;        // the character that has scaled values now
        private static Vector3 baseGravity;
        private static bool gravityApplied;
        private static System.IntPtr tunedHandling;
        private static VehicleHandlingDefinition tunedHandlingObject;
        private static float baseMaxSpeed, baseEnginePower;

        private static void TickTuning()
        {
            if (Gravity != 1f || gravityApplied)
            {
                if (!gravityApplied) { baseGravity = Physics.gravity; gravityApplied = true; }
                Physics.gravity = baseGravity * Gravity;
                if (Gravity == 1f) gravityApplied = false;
            }

            var c = Player.Character;
            bool scale = GlideSpeed != 1f || AirSpeed != 1f;
            if (c != null && (scale || c.Pointer == tunedCharacter))
            {
                if (c.Pointer != tunedCharacter) { tunedCharacter = c.Pointer; baseGlide = c.HoverLateralSpeed; baseAir = c.MaxAirMoveSpeed; baseAirForce = c.AirMoveForce; }
                c.HoverLateralSpeed = baseGlide * GlideSpeed;
                c.MaxAirMoveSpeed = baseAir * AirSpeed;
                c.AirMoveForce = baseAirForce * AirSpeed;
                if (!scale) tunedCharacter = System.IntPtr.Zero;    // back to normal: nothing to do until the next change
            }

            // The bike's handling is an asset shared by a set of parts: scale whichever one is fitted, and put the
            // others back.
            var handling = Bike.Vehicle?.VehicleHandling;
            if (handling != null && (BikeSpeed != 1f || tunedHandling != System.IntPtr.Zero))
            {
                if (handling.Pointer != tunedHandling)
                {
                    RestoreHandling();
                    tunedHandling = handling.Pointer; tunedHandlingObject = handling;
                    baseMaxSpeed = handling.MaxSpeed; baseEnginePower = handling.EnginePower;
                }
                handling.MaxSpeed = baseMaxSpeed * BikeSpeed;
                handling.EnginePower = baseEnginePower * BikeSpeed;
                if (BikeSpeed == 1f) { tunedHandling = System.IntPtr.Zero; tunedHandlingObject = null; }
            }
        }

        private static void RestoreHandling()
        {
            if (tunedHandlingObject != null) { tunedHandlingObject.MaxSpeed = baseMaxSpeed; tunedHandlingObject.EnginePower = baseEnginePower; }
            tunedHandling = System.IntPtr.Zero; tunedHandlingObject = null;
        }

        // Sable is moved by her animation: each frame the game applies the animation's step to her position
        // (OnAnimatorMove). MoveSpeed adds the missing part of that step, stopping at walls.
        internal static void AfterAnimatorMove(SableCharacterController c)
        {
            if (MoveSpeed == 1f || c == null || !Game.InGameplay || Player.MovementState != "GroundedState") return;
            var animator = c.Animator;
            var body = c.rigidbody;
            if (animator == null || body == null) return;
            var step = animator.deltaPosition;
            step.y = 0f;
            var extra = step * (MoveSpeed - 1f);
            float distance = extra.magnitude;
            if (distance < 0.00001f) return;
            var direction = extra / distance;
            if (MoveSpeed > 1f && body.SweepTest(direction, out var hit, distance + 0.1f)) distance = Mathf.Max(0f, hit.distance - 0.1f);
            if (distance <= 0f) return;
            var position = body.position + direction * distance;
            body.position = position;
            c.transform.position = position;
        }

        // ---- day length

        // Real minutes one in-game day takes. Shorter = the day passes faster.
        public static float DayLengthMinutes
        {
            get => World.TimeOfDayManager?.MinutesPerDay?.Value ?? 0f;
            set { var m = World.TimeOfDayManager?.MinutesPerDay; if (m != null && value > 0f) m.Value = value; }
        }
    }
}
