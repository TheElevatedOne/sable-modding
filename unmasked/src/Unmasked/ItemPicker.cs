using System;
using System.Linq;
using Items;
using Picnic;
using Scarf;

namespace Unmasked
{
    // Giving one chosen item: pick a category, then an item from it.
    internal static class ItemPicker
    {
        private static readonly Category[] Categories = (Category[])Enum.GetValues(typeof(Category));
        private static int category, item, amount = 1;
        private static Item[] items = Array.Empty<Item>();
        private static string[] labels = Array.Empty<string>();
        private static int loadedCategory = -1;

        internal static void AddTo(ModPage page)
        {
            page.Choice("Items", "Category", "Which kind of item to pick from.", () => Categories.Select(c => c.ToString()).ToArray(), () => category,
                    i => { category = i; item = 0; page.Refresh(); })
                .Choice("Items", "Item", "The item to give.", Labels, () => item, i => item = i)
                .Stepper("Items", "Amount", "How many to give.", 1f, () => amount, v => amount = Math.Max(1, (int)v))
                .Button("Items", "Give this item", "Adds the chosen item to the inventory.", () =>
                {
                    Labels();
                    if (item < items.Length) UnmaskedPlugin.Cheat(() => Inventory.Add(items[item], amount));
                });
        }

        private static string[] Labels()
        {
            if (loadedCategory != category || items.Length == 0)
            {
                try
                {
                    items = ItemDb.InCategory(Categories[category]).ToArray();
                    labels = items.Select(i => ItemDb.DisplayName(i) is string s && s.Length > 0 ? s : ItemDb.NameOf(i) ?? "?").ToArray();
                    if (items.Length > 0) loadedCategory = category;
                }
                catch (Exception e) { UnmaskedPlugin.Logger.LogError(e); items = Array.Empty<Item>(); labels = Array.Empty<string>(); }
            }
            return labels.Length > 0 ? labels : new[] { "(none)" };
        }
    }
}
