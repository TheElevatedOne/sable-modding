using System.Collections.Generic;
using System.Linq;
using Items;

namespace Picnic
{
    // Every item in the game (badges, clothing, bike parts, quest items, fish, ...).
    public static class ItemDb
    {
        public static ItemDatabase Database => Singletons.Get<ItemDatabase>();

        public static IEnumerable<Item> All
        {
            get
            {
                var items = Database?.Items;
                if (items == null) yield break;
                foreach (var i in items) if (i != null) yield return i;
            }
        }

        // By the game's internal item name (ItemDefinition.Name).
        public static Item Find(string name) => Database?.GetItemFromName(name);

        public static IEnumerable<Item> InCategory(Category category) => All.Where(i => i.ItemDef != null && i.ItemDef.Category == category);

        public static string NameOf(Item item) => item?.ItemDef?.Name;

        // Display name in the current game language.
        public static string DisplayName(Item item) => item?.ItemDef?.GetName(GameSettings.Manager?.GameLanguage ?? default);
    }
}
