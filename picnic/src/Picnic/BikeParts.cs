using System.Collections.Generic;
using System.Linq;
using Items;
using Quadtree.PartConfiguration;
using Quadtree.Textures;
using Quadtree.Vehicle;
using UnityEngine;

namespace Picnic
{
    // How the bike is built and painted: a front, wings and a booster, each with its own colours. Parts are prefabs with
    // a VehiclePart component; each belongs to an item of the inventory. Cheats.SetBikeFront and the like do the same by
    // name through the game's debug commands.
    public static class BikeParts
    {
        // The game's list of all parts, or null before it is loaded.
        public static PartConfigurableRepo Workshop => Singletons.Get<PartConfigurableRepo>();

        // Every part for a slot (Front, Wings or Booster).
        public static IEnumerable<VehiclePart> All(VehiclePartType slot)
        {
            var workshop = Workshop;
            var parts = workshop == null ? null : slot switch
            {
                VehiclePartType.Front => workshop.Fronts,
                VehiclePartType.Wings => workshop.Wings,
                VehiclePartType.Booster => workshop.Boosters,
                _ => null,
            };
            return parts == null ? Enumerable.Empty<VehiclePart>() : parts.Where(p => p != null);
        }

        // The ones the player has found.
        public static IEnumerable<VehiclePart> Owned(VehiclePartType slot) => All(slot).Where(p => p.Item != null && Inventory.Has(p.Item));

        // The part (prefab) that is fitted in a slot, or null.
        public static VehiclePart Current(VehiclePartType slot)
        {
            var parts = Build?.Prefabs;
            int i = (int)slot - 1;
            return parts != null && i >= 0 && i < parts.Length && parts[i] != null ? parts[i].GetComponent<VehiclePart>() : null;
        }

        // Fits a part, owned or not. The change is saved with the game, like one made in the workshop.
        public static bool Fit(VehiclePart part)
        {
            if (part == null) return false;
            foreach (var slot in new[] { VehiclePartType.Front, VehiclePartType.Wings, VehiclePartType.Booster })
            {
                if (!All(slot).Any(p => p.Pointer == part.Pointer)) continue;
                var build = Build;
                int i = (int)slot - 1;
                if (build?.Prefabs == null || i >= build.Prefabs.Length) return false;
                build.Prefabs[i] = part.gameObject;
                build.UpdateConfigurable(Bike.Vehicle);
                return true;
            }
            return false;
        }

        // By the name of its item or its prefab.
        public static bool Fit(string name) => Fit(Find(name));

        public static VehiclePart Find(string name) => All(VehiclePartType.Front).Concat(All(VehiclePartType.Wings)).Concat(All(VehiclePartType.Booster))
            .FirstOrDefault(p => Same(ItemDb.NameOf(p.Item), name) || Same(p.name, name));

        // The colour sets a part can be painted with.
        public static IEnumerable<VehiclePaletteData> Paints => Singletons.Get<VehiclePaletteDataRepo>()?.PaletteDatas?.Where(p => p != null) ?? Enumerable.Empty<VehiclePaletteData>();

        // Paints the part in a slot.
        public static bool Paint(VehiclePartType slot, VehiclePaletteData paint)
        {
            var part = Current(slot);
            var build = Build;
            if (part == null || build == null || paint == null) return false;
            build.UpdateProfiles(part, paint);
            build.UpdateConfigurable(Bike.Vehicle);
            return true;
        }

        // Name in the player's language.
        public static string NameOf(VehiclePart part) => part == null ? null : (part.Item != null ? ItemDb.DisplayName(part.Item) : null) ?? GameText.Readable(part.name);

        // The bike's parts and paint.
        public static VehicleConfiguration Build => Bike.Exists ? Bike.Vehicle.Configuration : null;

        private static bool Same(string a, string b) => string.Equals(a, b, System.StringComparison.OrdinalIgnoreCase);
    }
}
