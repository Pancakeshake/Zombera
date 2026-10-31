// Scope: the only bridge from Zombera.World.Riding to Zombera.World.Water, registered through Core.
using UnityEngine;
using Zombera.Riding;
using Zombera.World.Ocean;

namespace Zombera.World.Riding.Water
{
    /// <summary>
    ///     Implements the Core water seam with the world's live water query. This assembly references
    ///     <c>Zombera.World.Water</c>; the riding code in <c>Zombera.World</c> reads the seam instead and so
    ///     never needs that reference itself.
    /// </summary>
    public sealed class HorseWaterBridge : IHorseWaterQuery
    {
        /// <summary>Depth of the body at the point, or zero when no body covers it.</summary>
        public float WaterDepthAt(float x, float z)
        {
            var query = WorldWaterQueryRegistry.ResolveActive();
            return query != null && query.TrySample(new Vector3(x, 0f, z), out var sample)
                ? sample.WaterDepth
                : 0f;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Register()
        {
            HorseWaterQuery.SetQuery(new HorseWaterBridge());
        }
    }
}
