// River ribbons in the water trim: a street on the river the game renders is over water even where the hydrology cell is dry.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public static partial class CityGroundModel
    {
        private const float RibbonCellMeters = 32f;
        private const float RibbonRoadMarginMaxMeters = 10f;
        [ThreadStatic] private static Dictionary<long, List<(Vector2 A, Vector2 B, float RadiusA, float RadiusB)>> _ribbons;
        // R48: the road's half width, so a street whose drawn edge lies on the river counts as over it.
        [ThreadStatic] private static float _ribbonMargin;

        /// <summary>The cell-based trim, with the rendered river ribbons (ResolveRenderedHalfWidth, as the layout export draws them) counted as river water too.</summary>
        public static List<RoadPolyline> TrimWaterRoads(IReadOnlyList<RoadPolyline> roads, InlandWaterFootprintPlan water)
        {
            _ribbons = new Dictionary<long, List<(Vector2, Vector2, float, float)>>();
            foreach (var feature in water?.Features ?? new List<InlandWaterFootprintPlan.Feature>())
                for (var i = 1; i < (feature?.Points?.Count ?? 0); i++)
                    AddRibbonSegment(feature.Points[i - 1], feature.Points[i]);
            try { return TrimWaterRoads(roads, water?.SourcePlan); }
            finally { _ribbons = null; }
        }

        private static void AddRibbonSegment(InlandWaterFootprintPlan.Point from, InlandWaterFootprintPlan.Point to)
        {
            var segment = (from.CenterXZ, to.CenterXZ, from.ResolveRenderedHalfWidth(), to.ResolveRenderedHalfWidth());
            var pad = Mathf.Max(segment.Item3, segment.Item4) + RibbonRoadMarginMaxMeters;
            var min = Vector2.Min(from.CenterXZ, to.CenterXZ) - Vector2.one * pad;
            var max = Vector2.Max(from.CenterXZ, to.CenterXZ) + Vector2.one * pad;
            for (var x = Mathf.FloorToInt(min.x / RibbonCellMeters); x <= Mathf.FloorToInt(max.x / RibbonCellMeters); x++)
                for (var z = Mathf.FloorToInt(min.y / RibbonCellMeters); z <= Mathf.FloorToInt(max.y / RibbonCellMeters); z++)
                {
                    var key = ((long)x << 32) ^ (uint)z;
                    if (!_ribbons.TryGetValue(key, out var list))
                        _ribbons[key] = list = new List<(Vector2, Vector2, float, float)>();
                    list.Add(segment);
                }
        }

        private static bool OnRibbon(Vector2 point)
        {
            var key = ((long)Mathf.FloorToInt(point.x / RibbonCellMeters) << 32) ^ (uint)Mathf.FloorToInt(point.y / RibbonCellMeters);
            if (_ribbons == null || !_ribbons.TryGetValue(key, out var list))
                return false;
            foreach (var (a, b, radiusA, radiusB) in list)
            {
                var ab = b - a;
                var t = ab.sqrMagnitude > 1e-9f ? Mathf.Clamp01(Vector2.Dot(point - a, ab) / ab.sqrMagnitude) : 0f;
                if (Vector2.Distance(point, a + ab * t) < Mathf.Lerp(radiusA, radiusB, t) + _ribbonMargin)
                    return true;
            }
            return false;
        }
    }
}
