using System;
using System.Collections.Generic;
using System.Linq;
using CollectiblesBehaviour;
using Collectibles.Chums;
using UnityEngine;

namespace Picnic
{
    // Chum eggs, the collectible that raises Sable's stamina.
    public static class Chums
    {
        // The eggs that are loaded around the player right now and not collected yet.
        public static IEnumerable<ChumBehaviour> Nearby
        {
            get
            {
                var all = ChumBehaviour.AllAvailableChums;
                if (all == null) yield break;
                for (int i = 0; i < all.Count; i++)
                    if (all[i] != null && !all[i].isCollected) yield return all[i];
            }
        }

        // The nearest of them, or null.
        public static ChumBehaviour Nearest => Nearby.OrderBy(c => (c.transform.position - Player.Position).sqrMagnitude).FirstOrDefault();

        // Eggs the player carries, not handed to the queen yet.
        public static int Carried => Item is { } item ? Inventory.Count(item) : 0;

        // Eggs given to the queen.
        public static int Delivered => Stats.GetInt("ChumsDelivered");

        // The inventory item of an egg, or null while none was ever loaded.
        public static Items.Item Item
        {
            get
            {
                if (item == null) item = Resources.FindObjectsOfTypeAll<ChumBehaviour>().Select(c => c.chumItem).FirstOrDefault(i => i != null);
                return item;
            }
        }

        private static Items.Item item;
    }
}
