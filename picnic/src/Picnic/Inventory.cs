using System.Collections.Generic;
using Items;

namespace Picnic
{
    // Sable's money and items.
    public static class Inventory
    {
        // The game's inventory, or null before a save is loaded.
        public static PlayerInventory Instance => Singletons.Get<PlayerInventory>();

        // Money held. Setting it deposits or withdraws the difference, so the game's money UI and messages update.
        public static int Money
        {
            get => Instance?.MoneyHeld ?? 0;
            set
            {
                var inv = Instance;
                if (inv == null) return;
                int diff = value - inv.MoneyHeld;
                if (diff > 0) inv.DepositMoney(diff);
                else if (diff < 0) inv.WithdrawMoney(-diff);
            }
        }

        public static void AddMoney(int amount) => Instance?.DepositMoney(amount);
        public static void RemoveMoney(int amount) => Instance?.WithdrawMoney(amount);

        public static void Add(Item item, int amount = 1) => Instance?.Add(item, amount);
        public static void Remove(Item item, int amount = 1) => Instance?.Remove(item, amount);
        public static int Count(Item item) => Instance?.GetAmountHeld(item) ?? 0;
        public static bool Has(Item item) => Count(item) > 0;

        // By the game's internal item name. Returns false if there is no such item.
        public static bool Add(string itemName, int amount = 1)
        {
            var item = ItemDb.Find(itemName);
            if (item == null || Instance == null) return false;
            Instance.Add(item, amount);
            return true;
        }

        public static bool Remove(string itemName, int amount = 1)
        {
            var item = ItemDb.Find(itemName);
            if (item == null || Instance == null) return false;
            Instance.Remove(item, amount);
            return true;
        }

        public static int Count(string itemName) => Instance?.GetAmountHeld(itemName) ?? 0;

        public static bool CanAfford(Item item, int amount = 1) => Instance?.CanAfford(item, amount) ?? false;

        public static IEnumerable<InventorySlot> Slots
        {
            get
            {
                var slots = Instance?.InventorySlots;
                if (slots == null) yield break;
                foreach (var s in slots) yield return s;
            }
        }
    }
}
