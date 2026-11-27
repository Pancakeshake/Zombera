// Foreshore reserve: a home lot at the sea or lake edge is public open space, as on a real foreshore.
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.City
{
    public static partial class CityLotProfilePlanner
    {
        private const float ForeshoreReachMeters = 10f;

        /// <summary>True when a sea or lake cell centre lies within the reach of the footprint's box (the lot box without one).</summary>
        internal static bool IsForeshore(float[][] footprint, float[] lotBounds, HydrologyPlan water)
        {
            var bounds = footprint != null && footprint.Length >= 3 ? BoxOf(footprint) : lotBounds;
            if (water?.WaterClass == null || bounds == null || bounds.Length != 4 ||
                water.WaterClass.Length != water.Width * water.Height)
                return false;
            var cell = water.CellSizeMeters;
            var x0 = Mathf.Max(0, Mathf.CeilToInt((bounds[0] - ForeshoreReachMeters - water.OriginXZ.x) / cell - 0.5f));
            var x1 = Mathf.Min(water.Width - 1, Mathf.FloorToInt((bounds[2] + ForeshoreReachMeters - water.OriginXZ.x) / cell - 0.5f));
            var z0 = Mathf.Max(0, Mathf.CeilToInt((bounds[1] - ForeshoreReachMeters - water.OriginXZ.y) / cell - 0.5f));
            var z1 = Mathf.Min(water.Height - 1, Mathf.FloorToInt((bounds[3] + ForeshoreReachMeters - water.OriginXZ.y) / cell - 0.5f));
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                var waterClass = water.WaterClass[z * water.Width + x];
                if (waterClass == WorldWaterClass.Ocean || waterClass == WorldWaterClass.Lake)
                    return true;
            }
            return false;
        }

        private static float[] BoxOf(float[][] polygon)
        {
            var box = new[] { polygon[0][0], polygon[0][1], polygon[0][0], polygon[0][1] };
            foreach (var p in polygon)
            {
                box[0] = Mathf.Min(box[0], p[0]);
                box[1] = Mathf.Min(box[1], p[1]);
                box[2] = Mathf.Max(box[2], p[0]);
                box[3] = Mathf.Max(box[3], p[1]);
            }
            return box;
        }
    }
}
