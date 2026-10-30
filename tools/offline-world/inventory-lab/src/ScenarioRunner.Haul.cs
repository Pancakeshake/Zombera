using System.Collections.Generic;
using Zombera.Inventory;

namespace Zombera.InventoryLab
{
    internal static partial class ScenarioRunner
    {
        private static ScenarioResult Run8(LabData data, int[] seeds)
        {
            var ids = new ItemInstanceIdAllocator();
            var storeOne = LabFixtures.NewBag(
                data,
                "hauler-a-source",
                ItemOwner.None,
                1000f,
                ids);
            var storeTwo = LabFixtures.NewBag(
                data,
                "hauler-b-source",
                ItemOwner.None,
                1000f,
                ids);
            storeOne.TryAdd("mat_plank", 3);
            storeTwo.TryAdd("mat_plank", 2);
            var bagA = LabFixtures.NewBag(data, "hauler-a", ItemOwner.Player, 500f, ids);
            var bagB = LabFixtures.NewBag(data, "hauler-b", ItemOwner.Player, 500f, ids);

            var key = new ItemStackKey("mat_plank", (byte)ItemQuality.Common, 0L);
            var reserved = storeOne.TryReserve(in key, 0L, 3, 101L, out var reservationId);
            if (!reserved)
            {
                return Fail("S8", "Haul reservation", "hauler A reserves the stack", "reserve failed");
            }

            storeOne.ReservationViewOwnerKey = 102L;
            storeTwo.ReservationViewOwnerKey = 102L;
            var tx = new ItemTransaction();
            tx.Add(storeOne, bagB, "mat_plank", 1);
            var blocked = ItemTransactions.TryApply(in tx);
            if (blocked != ItemTransactionResult.Reserved)
            {
                return Fail("S8", "Haul reservation", "hauler B cannot take A's stack",
                    "result=" + blocked);
            }

            var set = new ItemStoreSet(new IItemStore[] { storeOne, storeTwo });
            var taken = new List<ItemInstance>();
            var moved = set.TryTake("mat_plank", 2, taken);
            storeOne.ReservationViewOwnerKey = 0L;
            storeTwo.ReservationViewOwnerKey = 0L;
            if (!moved || taken.Count != 1 || taken[0].Quantity != 2 ||
                storeOne.Count("mat_plank") != 3 || storeTwo.Count("mat_plank") != 0)
            {
                return Fail("S8", "Haul reservation", "hauler B uses the next store",
                    "moved=" + moved + ", taken=" + (taken.Count == 0 ? 0 : taken[0].Quantity));
            }

            storeOne.Release(reservationId);
            if (storeOne.Count("mat_plank") != 3)
            {
                return Fail("S8", "Haul reservation", "release restores the stack", "count changed");
            }

            return Pass("S8", "Haul reservation", "two haulers, one stack, next store",
                "B got 2 from store two; reserve/release round-tripped");
        }
    }
}
