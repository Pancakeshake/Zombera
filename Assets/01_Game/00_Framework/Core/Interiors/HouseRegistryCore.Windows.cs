// Window half of the registry: the stable index lives on HouseInstance (baked plan edges), so proxy and real
// chunks of the same archetype share one ordered list. Unknown houses and bad indices are a clean false.

using UnityEngine;

namespace Zombera.Interiors
{
    public sealed partial class HouseRegistryCore
    {
        public bool TryGetWindowCount(int houseId, out int count)
        {
            count = 0;
            if (!_index.TryGet(houseId, out var instance)) return false;

            count = instance.WindowCount;
            return count > 0;
        }

        public bool TryGetWindowWorld(int houseId, int index, out Vector3 centre, out Vector3 outward)
        {
            centre = default;
            outward = default;
            if (!_index.TryGet(houseId, out var instance)) return false;

            return instance.TryGetWindowWorld(index, out centre, out outward);
        }
    }
}
