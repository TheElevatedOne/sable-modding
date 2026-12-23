using System.Collections.Generic;
using System.Linq;
using Items;

namespace Picnic
{
    // Fishing (and catching butterflies): what can be caught, what is happening on the line, and help for the lazy.
    public static class Fishing
    {
        // The game's fishing system, or null before it is loaded.
        public static FishingManager Manager => Singletons.Get<FishingManager>();

        // Aiming, Charging, CastOff, Waiting, Reeling, Victory, Failure, or None while not fishing.
        public static FishRoutineState State => Manager?.CurrentState ?? FishRoutineState.None;
        public static bool Active => State != FishRoutineState.None;

        // Everything that can be caught, with its item, prefab and how likely it bites.
        public static IEnumerable<FishDefinition> Fish => Manager?.Fishies?.Where(f => f != null) ?? Enumerable.Empty<FishDefinition>();
        public static IEnumerable<FishingRodDefinition> Rods => Manager?.FishingRods?.Where(r => r != null) ?? Enumerable.Empty<FishingRodDefinition>();

        // Whether it was handed over to the researcher.
        public static bool Delivered(FishDefinition fish) => fish?.InventoryItem != null && (Manager?.HasDelivered(ItemDb.NameOf(fish.InventoryItem)) ?? false);

        // The next thing to bite is this one (item name), whatever the place. Null: up to chance again.
        public static string NextCatch
        {
            get => Manager?.DebugFish;
            set { var m = Manager; if (m != null) m.DebugFish = value; }
        }

        // The game's own easy mode: fish are reeled in without the timing game.
        public static bool Easy { get => GameSettings.EasyFishing; set => GameSettings.EasyFishing = value; }

        // Lands what is on the hook right now. Returns false unless something is being reeled in.
        public static bool Land()
        {
            var m = Manager;
            if (m == null || m.CurrentState != FishRoutineState.Reeling) return false;
            m.CatchProgress = 1f;
            m.Success = true;
            return true;
        }
    }
}
