// Inventory I4 registers every LootContainer, so "search" is the only container route and the legacy
// loot bridge is retired. Pure (no UnityEngine) per-container routing; the runtime host and the offline
// JobsCore lab share this one decision.
using Zombera.Inventory;

namespace Zombera.Jobs.Handlers
{
    public enum LootRouteAction
    {
        None = 0,
        PostSearch = 1,
        CancelSearch = 2
    }

    public static class LootRouting
    {
        // Registration posts exactly one "search" job; unregister and destroy cancel the open one.
        public static LootRouteAction ActionFor(ContainerRegistryChangeKind kind) =>
            kind == ContainerRegistryChangeKind.Registered
                ? LootRouteAction.PostSearch
                : LootRouteAction.CancelSearch;
    }
}
