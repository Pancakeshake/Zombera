// One nearest-house stable-key lookup shared by farm structures and inventory tap hosts.
using UnityEngine;

namespace Zombera.Interiors
{
    public static class HouseKeyLookup
    {
        private const int BufferCapacity = 32;

        private static readonly HouseHandle[] Buffer = new HouseHandle[BufferCapacity];

        /// <summary>
        ///     The stable key of the house containing <paramref name="position" />, else of the nearest
        ///     house whose bounds are within <paramref name="maxDistanceM" />. Empty when none is found.
        /// </summary>
        public static string At(Vector3 position, float maxDistanceM)
        {
            if (HouseRegistry.TryGetHouseAt(position, out var inside) && inside.IsValid)
            {
                return HouseOwnershipStore.BuildStableKey(inside.Instance);
            }

            if (!(maxDistanceM > 0f))
            {
                return string.Empty;
            }

            var count = HouseRegistry.FindHousesNear(position, maxDistanceM, Buffer);
            var bestDistance = float.MaxValue;
            var bestKey = string.Empty;
            for (var i = 0; i < count; i++)
            {
                var house = Buffer[i];
                if (!house.IsValid)
                {
                    continue;
                }

                var distance = house.WorldBounds.SqrDistance(position);
                if (distance > maxDistanceM * maxDistanceM || distance >= bestDistance)
                {
                    continue;
                }

                bestDistance = distance;
                bestKey = HouseOwnershipStore.BuildStableKey(house.Instance);
            }

            return bestKey;
        }
    }
}
