// Population/Interiors adapter for "is this world point inside someone else's house?".
//
// The live registry has no lot query, so containment is HouseRegistry.FindHousesNear at radius 0 plus
// an XZ test against the house's WorldBounds: this finds a house at any terrain height without guessing
// a Y (HouseInstance.ContainsWorld checks the storey's vertical band). The plan's "footprint or its lot"
// therefore degrades to "footprint"; see PROMOTED.md for the recorded disagreement.
using UnityEngine;
using Zombera.Interiors;
using Zombera.Landscaping;

namespace Zombera.World.Landscaping
{
    public sealed class HouseRegistryForeignLandQuery : IForeignLandQuery
    {
        private readonly HouseHandle[] _near = new HouseHandle[8];

        public bool TryGetForeignOwner(float x, float z, out long ownerKey)
        {
            ownerKey = 0L;
            var point = new Vector3(x, 0f, z);
            int count = HouseRegistry.FindHousesNear(point, 0f, _near);
            for (int i = 0; i < count; i++)
            {
                HouseHandle house = _near[i];
                if (!house.IsValid || !ContainsXZ(house, x, z))
                {
                    continue;
                }

                // The agreed rule (PLAN §8.5): foreign means GetOwner != HouseOwner.Player.
                if (HouseRegistry.GetOwner(house.Id) == HouseOwner.Player)
                {
                    continue;
                }

                ownerKey = house.Id;
                return true;
            }

            return false;
        }

        private static bool ContainsXZ(in HouseHandle house, float x, float z)
        {
            Bounds bounds = house.WorldBounds;
            return x >= bounds.min.x && x <= bounds.max.x &&
                   z >= bounds.min.z && z <= bounds.max.z;
        }
    }
}
