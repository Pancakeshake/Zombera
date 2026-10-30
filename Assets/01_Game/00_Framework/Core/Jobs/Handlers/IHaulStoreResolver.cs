// Gameplay seam the haul handler reads stores, carry weight and nearest-store searches through.
// Pure: no Unity types, so the handler stays offline-testable.
using Zombera.Inventory;

namespace Zombera.Jobs.Handlers
{
    public interface IHaulStoreResolver
    {
        // Keyed lookup (a container id from Inventory's registry).
        bool TryGetStore(string storeKey, out IItemStore store);

        // Ground position of a keyed store, used as the haul's travel target.
        bool TryGetStorePosition(string storeKey, out JobVec2 position);

        // The worker's own bag that a haul carries stock in.
        bool TryGetWorkerBag(long workerId, out IItemStore bag);

        // CarryCapacity.FreeKg for the worker (kg still free after bag + equipment).
        float FreeKg(long workerId);

        // Item weight in kg; a def's weight decides how many units one trip can carry.
        float UnitWeightKg(string defId);

        // Nearest store whose kind carries the filter tag (Materials/General/Bulk) and can accept
        // defId. excludeStore (may be null) is skipped, so a destination is never the source itself.
        bool TryFindNearestAccepting(
            JobVec2 from,
            string filterTag,
            string defId,
            IItemStore excludeStore,
            out string storeKey,
            out JobVec2 position);
    }
}
