using System.Collections.Generic;
using System.Linq;
using Items;
using Quadtree.PartConfiguration;
using UnityEngine;

namespace Picnic
{
    // What Sable wears: a mask, a top and trousers. Clothes are prefabs with a ClothingItem component; each belongs to an
    // item of the inventory, which decides whether the player owns it.
    public static class Outfit
    {
        // The game's list of all clothes, or null before it is loaded.
        public static PartConfigurableRepo Wardrobe => Singletons.Get<PartConfigurableRepo>();

        // Every piece of clothing for a slot (Head, Body or Legs) that the player can wear.
        public static IEnumerable<ClothingItem> All(ClothingPartType slot)
        {
            var wardrobe = Wardrobe;
            var items = wardrobe == null ? null : slot switch
            {
                ClothingPartType.Head => wardrobe.Masks,
                ClothingPartType.Body => wardrobe.BodyItems,
                ClothingPartType.Legs => wardrobe.LegItems,
                _ => null,
            };
            return items == null ? Enumerable.Empty<ClothingItem>() : items.Where(i => i != null);
        }

        // The ones the player has found.
        public static IEnumerable<ClothingItem> Owned(ClothingPartType slot) => All(slot).Where(c => c.item != null && Inventory.Has(c.item));

        // What she is wearing in a slot, or null.
        public static ClothingItem Current(ClothingPartType slot)
        {
            var parts = Look?.Prefabs;
            int i = (int)slot - 1;
            return parts != null && i >= 0 && i < parts.Length && parts[i] != null ? parts[i].GetComponent<ClothingItem>() : null;
        }

        // Puts something on, owned or not. The change is saved with the game, like one made on the clothing screen.
        public static bool Wear(ClothingItem clothing)
        {
            if (clothing == null) return false;
            foreach (var slot in new[] { ClothingPartType.Head, ClothingPartType.Body, ClothingPartType.Legs })
                if (All(slot).Any(c => c.Pointer == clothing.Pointer)) return Set(slot, clothing.gameObject);
            return false;
        }

        // By the name of its item or its prefab.
        public static bool Wear(string name) => Wear(Find(name));

        // Takes off what is in a slot.
        public static bool Remove(ClothingPartType slot) => Set(slot, null);

        public static ClothingItem Find(string name) => All(ClothingPartType.Head).Concat(All(ClothingPartType.Body)).Concat(All(ClothingPartType.Legs))
            .FirstOrDefault(c => Same(ItemDb.NameOf(c.item), name) || Same(c.name, name));

        // Name in the player's language.
        public static string NameOf(ClothingItem clothing) => clothing == null ? null : (clothing.item != null ? ItemDb.DisplayName(clothing.item) : null) ?? GameText.Readable(clothing.name);

        // Sable's body, with the parts she wears.
        public static CharacterConfiguration Look => Body?.Configuration;

        private static Character Body => Player.Exists ? Player.Character.GetComponentInChildren<Character>() : null;

        private static bool Set(ClothingPartType slot, GameObject prefab)
        {
            var body = Body;
            var look = body?.Configuration;
            int i = (int)slot - 1;
            if (look?.Prefabs == null || i < 0 || i >= look.Prefabs.Length) return false;
            look.Prefabs[i] = prefab;
            look.UpdateConfigurable(body);
            return true;
        }

        private static bool Same(string a, string b) => string.Equals(a, b, System.StringComparison.OrdinalIgnoreCase);
    }
}
