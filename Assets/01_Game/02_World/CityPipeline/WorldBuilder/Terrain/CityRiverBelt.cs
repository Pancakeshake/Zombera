using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     The ground a town must leave to a river or lake: the wet cells plus a dry bank margin.
    /// </summary>
    /// <remarks>
    ///     The river course is fixed by hydrology before any town is laid out, so the town reads it
    ///     rather than the other way round. Lots and buildings stay out of this belt; roads may cross
    ///     it on the bridges the water-crossing stage already plans.
    /// </remarks>
    public static partial class CityRiverBelt
    {
        /// <summary>
        ///     Dry setback from the water edge that a lot or building may not enter. The grading
        ///     bank band is wider; this is the building setback, not the whole land reservation.
        /// </summary>
        public const float BankMarginMeters = 15f;

        /// <summary>Lot filtering plan while the lot builder runs; null means no reservation.</summary>
        internal static HydrologyPlan ActivePlan;

        public static bool Overlaps(HydrologyPlan hydrology, Rect bounds, float marginMeters) =>
            Overlaps(hydrology, bounds, marginMeters, allowOcean: false);

        public static bool Overlaps(HydrologyPlan hydrology, IReadOnlyList<Vector2> polygon, float marginMeters)
        {
            if (polygon == null || polygon.Count == 0)
                return false;
            var min = polygon[0];
            var max = polygon[0];
            for (var i = 1; i < polygon.Count; i++)
            {
                min = Vector2.Min(min, polygon[i]);
                max = Vector2.Max(max, polygon[i]);
            }
            return Overlaps(hydrology, Rect.MinMaxRect(min.x, min.y, max.x, max.y), marginMeters);
        }

        public static bool Overlaps(HydrologyPlan hydrology, Rect bounds, float marginMeters, bool allowOcean)
        {
            if (hydrology?.WaterClass == null || hydrology.Width <= 0 || hydrology.Height <= 0)
                return false;
            var cell = hydrology.CellSizeMeters;
            var marginCells = Mathf.Max(0, Mathf.CeilToInt(marginMeters / cell));
            var x0 = Mathf.Max(0, Mathf.FloorToInt((bounds.xMin - hydrology.OriginXZ.x) / cell) - marginCells);
            var x1 = Mathf.Min(hydrology.Width - 1, Mathf.CeilToInt((bounds.xMax - hydrology.OriginXZ.x) / cell) + marginCells);
            var z0 = Mathf.Max(0, Mathf.FloorToInt((bounds.yMin - hydrology.OriginXZ.y) / cell) - marginCells);
            var z1 = Mathf.Min(hydrology.Height - 1, Mathf.CeilToInt((bounds.yMax - hydrology.OriginXZ.y) / cell) + marginCells);
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                var water = hydrology.WaterClass[hydrology.Index(x, z)];
                if (water == WorldWaterClass.River || water == WorldWaterClass.Lake ||
                    (allowOcean && water == WorldWaterClass.Ocean))
                    return true;
            }
            return false;
        }

        /// <summary>True when the point is in the belt; used by the block-layout dry test.</summary>
        public static bool Contains(HydrologyPlan hydrology, Vector2 point, float marginMeters) =>
            Overlaps(hydrology, new Rect(point.x, point.y, 0.01f, 0.01f), marginMeters);
    }
}
