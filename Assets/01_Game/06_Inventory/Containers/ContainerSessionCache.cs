using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    /// <summary>
    ///     Session-scoped store cache for house containers. A baked chunk is pooled and moves between
    ///     houses, so a prop re-enables with a new <c>house:&lt;key&gt;:&lt;index&gt;</c> id: a cached store
    ///     is reused only for the SAME id, and a stream-out/in of one house keeps its contents.
    /// </summary>
    /// <remarks>
    ///     Main-thread only; cleared on world-session end. The record itself is still unregistered on
    ///     disable — this cache only preserves contents, never registry ownership.
    /// </remarks>
    public static class ContainerSessionCache
    {
        private static readonly Dictionary<string, ItemContainer> _stores =
            new(StringComparer.Ordinal);

        public static ItemContainer Rent(
            string containerId,
            ItemOwner owner,
            float volumeL)
        {
            if (_stores.TryGetValue(containerId, out var existing) && existing.Owner == owner)
            {
                return existing;
            }

            var store = NewStore(containerId, owner, volumeL);
            if (existing != null)
            {
                CopyContents(existing, store);
            }

            _stores[containerId] = store;
            return store;
        }

        public static void Clear()
        {
            _stores.Clear();
        }

        private static ItemContainer NewStore(string containerId, ItemOwner owner, float volumeL)
        {
            return new ItemContainer(
                containerId,
                owner,
                new VolumeCapacity(volumeL, Array.Empty<string>()),
                InventoryRuntime.Ids,
                InventoryRuntime.Catalog);
        }

        private static void CopyContents(ItemContainer from, ItemContainer to)
        {
            var contents = from.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                var item = contents[i];
                if (!to.TryAdd(item, out _))
                {
                    return;
                }
            }
        }
    }
}
