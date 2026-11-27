using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public static partial class CityGroundModel
    {
        private static bool[] MarkStreetCells(LandformField field, IReadOnlyList<RoadPolyline> roads,
            float extra = 0.75f)
        {
            var mask = new bool[field.WorldHeights.Length];
            if (roads == null)
                return mask;
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                var points = road?.pointsXZ;
                if (points == null || points.Count < 2)
                    continue;
                var half = Mathf.Max(0.01f, (road.widthMeters > 0f ? road.widthMeters : 6f) * 0.5f) +
                           field.CellSize * extra;
                for (var i = 1; i < points.Count; i++)
                    MarkStreetSegment(field, mask, points[i - 1], points[i], half);
            }

            return mask;
        }

        private static void MarkStreetSegment(LandformField field, bool[] mask, Vector2 a, Vector2 b, float half)
        {
            var x0 = Mathf.Clamp(Mathf.FloorToInt((Mathf.Min(a.x, b.x) - half - field.OriginXZ.x) / field.CellSize),
                0, field.Width - 1);
            var z0 = Mathf.Clamp(Mathf.FloorToInt((Mathf.Min(a.y, b.y) - half - field.OriginXZ.y) / field.CellSize),
                0, field.Height - 1);
            var x1 = Mathf.Clamp(Mathf.CeilToInt((Mathf.Max(a.x, b.x) + half - field.OriginXZ.x) / field.CellSize),
                x0, field.Width - 1);
            var z1 = Mathf.Clamp(Mathf.CeilToInt((Mathf.Max(a.y, b.y) + half - field.OriginXZ.y) / field.CellSize),
                z0, field.Height - 1);
            var delta = b - a;
            var length = delta.sqrMagnitude;
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                var center = field.CellCenterXZ(x, z);
                var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(center - a, delta) / length);
                if (Vector2.Distance(center, a + delta * t) > half)
                    continue;
                mask[field.Index(x, z)] = true;
            }
        }

        private static bool[] MarkBuildingCells(LandformField field, IReadOnlyList<CityGroundLot> lots)
        {
            var mask = new bool[field.WorldHeights.Length];
            for (var l = 0; l < lots.Count; l++)
            {
                var footprint = lots[l]?.Building;
                if (footprint == null || footprint.Length < 3)
                    continue;
                var points = FootprintPoints(footprint);
                var x0 = Mathf.Clamp(Mathf.FloorToInt((MinX(footprint) - field.OriginXZ.x) / field.CellSize),
                    0, field.Width - 1);
                var z0 = Mathf.Clamp(Mathf.FloorToInt((MinZ(footprint) - field.OriginXZ.y) / field.CellSize),
                    0, field.Height - 1);
                var x1 = Mathf.Clamp(Mathf.CeilToInt((MaxX(footprint) - field.OriginXZ.x) / field.CellSize),
                    x0, field.Width - 1);
                var z1 = Mathf.Clamp(Mathf.CeilToInt((MaxZ(footprint) - field.OriginXZ.y) / field.CellSize),
                    z0, field.Height - 1);
                for (var z = z0; z <= z1; z++)
                for (var x = x0; x <= x1; x++)
                    if (Inside(field.CellCenterXZ(x, z), points))
                        mask[field.Index(x, z)] = true;
            }

            return mask;
        }

        private static List<Vector2> FootprintPoints(float[][] footprint)
        {
            var points = new List<Vector2>(footprint.Length);
            for (var i = 0; i < footprint.Length; i++)
                points.Add(new Vector2(footprint[i][0], footprint[i][1]));
            return points;
        }

        private static float MinX(float[][] points)
        {
            var value = points[0][0];
            for (var i = 1; i < points.Length; i++)
                value = Mathf.Min(value, points[i][0]);
            return value;
        }

        private static float MaxX(float[][] points)
        {
            var value = points[0][0];
            for (var i = 1; i < points.Length; i++)
                value = Mathf.Max(value, points[i][0]);
            return value;
        }

        private static float MinZ(float[][] points)
        {
            var value = points[0][1];
            for (var i = 1; i < points.Length; i++)
                value = Mathf.Min(value, points[i][1]);
            return value;
        }

        private static float MaxZ(float[][] points)
        {
            var value = points[0][1];
            for (var i = 1; i < points.Length; i++)
                value = Mathf.Max(value, points[i][1]);
            return value;
        }
    }
}
