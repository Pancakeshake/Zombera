// w3b-inventory adapter — Inventory's stolen-goods confiscation. Ships only in w3b-inventory.diff because the
// main stack has no Core/Inventory or UnitItemStores. The evidence-locker item store is supplied by whoever
// creates the station locker (W5); this adapter only moves the unit's stolen stacks into it.
using Zombera.Characters;
using Zombera.Inventory;
using Zombera.Inventory.Runtime;

namespace Zombera.Wanted.Host
{
    public sealed class InventoryStolenGoodsConfiscator : IStolenGoodsConfiscator
    {
        private readonly IItemStore _locker;

        public InventoryStolenGoodsConfiscator(IItemStore locker)
        {
            _locker = locker;
        }

        public int ConfiscateStolen(Unit from, string stationHouseId)
        {
            if (from == null || _locker == null) return 0;
            if (!UnitItemStores.TryGet(from, out IItemStore bag) || bag == null) return 0;
            return ItemStoreOps.ConfiscateStolen(bag, _locker);
        }
    }
}
