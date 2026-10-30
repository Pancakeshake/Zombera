// Gameplay seam the scavenge handler builds ContainerSearch instances and reads stores through.
// Pure: the host supplies Inventory's registry/catalog/factory, tests supply a real or fake registry.
using Zombera.Inventory;

namespace Zombera.Jobs.Handlers
{
    public interface IScavengeSearchSource
    {
        // One ContainerSearch per handler pool slot; called once per slot at warm-up/reuse.
        ContainerSearch CreateSearch();

        // The kind's unscaled search length, so the handler can align the board and search timers.
        float BaseSearchSeconds(string containerId);

        // Inventory's opaque "who searched" token for noise/theft reporting.
        int UnitIdOf(long workerId);

        // The container's item store, for moving the looted stacks into the worker's bag.
        bool TryGetStore(string containerId, out IItemStore store);

        // The worker's own bag (over Unity Items, an adapter over UnitItemStores.TryGet).
        bool TryGetWorkerBag(long workerId, out IItemStore bag);
    }
}
