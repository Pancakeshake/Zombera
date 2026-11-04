// Port over the host's item stores: the pure farm rules never see ItemStoreSet or Unity.
namespace Zombera.Farming
{
    public interface IFarmStores
    {
        bool TryTake(string itemId, int qty);

        bool CanTake(string itemId, int qty);

        bool TryAdd(string itemId, int qty);

        int Count(string itemId);

        /// <summary>True when the host registry knows this item id, so a deposit cannot create a broken stack.</summary>
        bool IsKnownItem(string itemId);
    }
}
