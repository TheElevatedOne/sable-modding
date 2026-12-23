using System;
using System.Collections.Generic;
using System.Linq;
using Picnic;
using Quadtree.Vehicle;
using Scarf;

namespace Unmasked
{
    // The Looks section: clothes, bike parts and paint, found or not. And Fishing, which is just as cosmetic.
    internal static class Looks
    {
        internal static void AddTo(ModPage page)
        {
            Clothes(page, "Mask", ClothingPartType.Head);
            Clothes(page, "Top", ClothingPartType.Body);
            Clothes(page, "Trousers", ClothingPartType.Legs);
            Part(page, "Bike front", VehiclePartType.Front);
            Part(page, "Bike wings", VehiclePartType.Wings);
            Part(page, "Bike booster", VehiclePartType.Booster);

            page.Toggle("Fishing", "Easy fishing", "The game's own setting: reels fish in without the timing game.", () => Fishing.Easy, v => { Fishing.Easy = v; GameSettings.Apply(); })
                .Choice("Fishing", "Next catch", "What bites next, wherever Sable fishes.", Catches, () => Math.Max(0, Array.IndexOf(CatchNames(), Fishing.NextCatch ?? "")),
                    i => UnmaskedPlugin.Cheat(() => Fishing.NextCatch = i <= 0 ? null : CatchNames()[i]))
                .Button("Fishing", "Land the fish", "Pulls in what is on the hook right now.", () => UnmaskedPlugin.Cheat(() => Fishing.Land()));
        }

        private static void Clothes(ModPage page, string label, ClothingPartType slot)
        {
            var list = new Lazily<ClothingItem>(() => Outfit.All(slot), Outfit.NameOf);
            page.Choice("Looks", label, "Everything there is to wear, found or not.", () => list.Labels,
                () => list.IndexOf(c => c.Pointer == (Outfit.Current(slot)?.Pointer ?? IntPtr.Zero)),
                i => { if (list[i] is { } c) UnmaskedPlugin.Cheat(() => Outfit.Wear(c)); });
        }

        private static void Part(ModPage page, string label, VehiclePartType slot)
        {
            var parts = new Lazily<VehiclePart>(() => BikeParts.All(slot), BikeParts.NameOf);
            page.Choice("Looks", label, "Every part for the bike, found or not.", () => parts.Labels,
                () => parts.IndexOf(p => p.Pointer == (BikeParts.Current(slot)?.Pointer ?? IntPtr.Zero)),
                i => { if (parts[i] is { } p) UnmaskedPlugin.Cheat(() => BikeParts.Fit(p)); });
            var paints = new Lazily<VehiclePaletteData>(() => BikeParts.Paints, p => (p.bikePartItem != null ? ItemDb.DisplayName(p.bikePartItem) : null) ?? GameText.Readable(p.name));
            int chosen = 0;
            page.Choice("Looks", label + " paint", "The colours of this part.", () => paints.Labels, () => chosen,
                i => { chosen = i; if (paints[i] is { } p) UnmaskedPlugin.Cheat(() => BikeParts.Paint(slot, p)); });
        }

        private static string[] catchNames = Array.Empty<string>();
        private static string[] CatchNames()
        {
            if (catchNames.Length < 2) catchNames = new[] { "" }.Concat(Fishing.Fish.Select(f => ItemDb.NameOf(f.InventoryItem) ?? "").Where(n => n.Length > 0)).ToArray();
            return catchNames;
        }

        private static string[] Catches() => CatchNames().Select(n => n.Length == 0 ? "Up to chance" : ItemDb.DisplayName(ItemDb.Find(n)) ?? n).ToArray();

        // A list of the game's things and their names, read when a page first needs it: they load with the first save.
        private sealed class Lazily<T> where T : class
        {
            private readonly Func<IEnumerable<T>> read;
            private readonly Func<T, string> name;
            private T[] items = Array.Empty<T>();
            private string[] labels = Array.Empty<string>();

            internal Lazily(Func<IEnumerable<T>> read, Func<T, string> name) { this.read = read; this.name = name; }

            internal T this[int i] { get { Load(); return i >= 0 && i < items.Length ? items[i] : null; } }
            internal string[] Labels { get { Load(); return labels.Length > 0 ? labels : new[] { "(load a save first)" }; } }
            internal int IndexOf(Predicate<T> which) { Load(); return Math.Max(0, Array.FindIndex(items, which)); }

            private void Load()
            {
                if (items.Length > 0) return;
                try
                {
                    var found = read().Select(x => (x, label: name(x) ?? "?")).OrderBy(x => x.label, StringComparer.OrdinalIgnoreCase).ToArray();
                    items = found.Select(x => x.x).ToArray();
                    labels = found.Select(x => x.label).ToArray();
                }
                catch (Exception e) { UnmaskedPlugin.Logger.LogError(e); }
            }
        }
    }
}
