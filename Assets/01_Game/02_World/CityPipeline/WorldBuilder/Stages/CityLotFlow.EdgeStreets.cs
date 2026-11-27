using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CityLotFlow
    {
        /// <summary>
        ///     An edge estate is placed clear of every road, so it needs its own perimeter street and a
        ///     spur to the nearest existing road; otherwise its parcels have no frontage or access.
        /// </summary>
        private static void AddEdgeBlockStreets(List<RoadPolyline> roads, Rect rect, int siteIndex, int blockIndex)
        {
            var x0 = rect.xMin - 4f;
            var x1 = rect.xMax + 4f;
            var z0 = rect.yMin - 4f;
            var z1 = rect.yMax + 4f;
            var baseId = 800000 + siteIndex * 1000 + blockIndex * 2;
            roads.Add(new RoadPolyline
            {
                id = baseId,
                roadClass = RoadClass.Local,
                widthMeters = 8f,
                pointsXZ = new List<Vector2>
                {
                    new(x0, z0), new(x1, z0), new(x1, z1), new(x0, z1), new(x0, z0)
                }
            });
            var corner = NearestRoadCorner(roads, rect, out var target);
            if (corner is not { } start)
                return;
            roads.Add(new RoadPolyline
            {
                id = baseId + 1,
                roadClass = RoadClass.Local,
                widthMeters = 8f,
                pointsXZ = new List<Vector2> { start, target }
            });
        }

        private static Vector2? NearestRoadCorner(List<RoadPolyline> roads, Rect rect,
            out Vector2 target)
        {
            target = rect.center;
            Vector2? bestCorner = null;
            var best = float.MaxValue;
            var corners = new[]
            {
                new Vector2(rect.xMin - 4f, rect.yMin - 4f), new Vector2(rect.xMax + 4f, rect.yMin - 4f),
                new Vector2(rect.xMax + 4f, rect.yMax + 4f), new Vector2(rect.xMin - 4f, rect.yMax + 4f)
            };
            foreach (var corner in corners)
            {
                var point = NearestRoadPoint(roads, corner, out var distance);
                if (distance >= best)
                    continue;
                best = distance;
                bestCorner = corner;
                target = point;
            }
            return bestCorner;
        }

        private static Vector2 NearestRoadPoint(List<RoadPolyline> roads, Vector2 point,
            out float best)
        {
            best = float.MaxValue;
            var result = point;
            for (var r = 0; r < roads.Count; r++)
            {
                // Edge estates chain to the town grid, not to another new estate's loop.
                if (roads[r].id >= 800000)
                    continue;
                var points = roads[r].pointsXZ;
                for (var i = 1; i < points.Count; i++)
                {
                    var candidate = ClosestPointOnRoad(point, points[i - 1], points[i]);
                    var distance = (candidate - point).sqrMagnitude;
                    if (distance >= best)
                        continue;
                    best = distance;
                    result = candidate;
                }
            }
            return result;
        }

        private static Vector2 ClosestPointOnRoad(Vector2 point, Vector2 a, Vector2 b)
        {
            var delta = b - a;
            var length = delta.sqrMagnitude;
            if (length <= 1e-6f)
                return a;
            var t = Mathf.Clamp01(Vector2.Dot(point - a, delta) / length);
            return a + delta * t;
        }
    }
}
