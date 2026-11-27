using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.Crowd
{
    /// <summary>
    ///     Builds the civilian sidewalk graph from the city's cached road polylines: one path per
    ///     road side at <c>widthMeters * 0.5 + sidewalkWidthMeters * 0.5</c>, plus corner links.
    /// </summary>
    public static class SidewalkGraphBuilder
    {
        private const float MinimumOffsetMeters = 0.1f;

        /// <summary>
        ///     Builds the graph once from <paramref name="roads" />. The sidewalk width is resolved
        ///     by the caller from <c>CityMathBlockLayoutGenerator.ResolveCrowdSidewalkWidthMeters()</c>,
        ///     because this assembly's pure logic must stay free of scene settings.
        /// </summary>
        public static SidewalkGraph Build(
            IReadOnlyList<RoadPolyline> roads,
            float sidewalkWidthMeters,
            float cornerLinkRadiusMeters)
        {
            if (roads == null || roads.Count == 0) return SidewalkGraph.Empty;

            var sidewalk = Mathf.Max(0f, sidewalkWidthMeters);
            var paths = new List<SidewalkPath>(roads.Count * 2);
            for (var i = 0; i < roads.Count; i++)
                AddRoad(paths, roads[i], sidewalk);

            return paths.Count == 0 ? SidewalkGraph.Empty : new SidewalkGraph(paths.ToArray(), cornerLinkRadiusMeters);
        }

        private static void AddRoad(List<SidewalkPath> paths, RoadPolyline road, float sidewalkWidthMeters)
        {
            var points = road?.pointsXZ;
            if (points == null || points.Count < 2) return;

            var offset = Mathf.Max(0f, road.widthMeters) * 0.5f + sidewalkWidthMeters * 0.5f;
            if (offset < MinimumOffsetMeters) return;

            // RoadMeshBuilder.OffsetPolyline is internal to Zombera.World.City on purpose; this
            // builder lives in that assembly, so the shared miter math is reused, not widened.
            AddSide(paths, road.id, 1, RoadMeshBuilder.OffsetPolyline(points, offset));
            AddSide(paths, road.id, -1, RoadMeshBuilder.OffsetPolyline(points, -offset));
        }

        private static void AddSide(List<SidewalkPath> paths, int roadId, int side, List<Vector2> points)
        {
            if (points == null || points.Count < 2) return;
            paths.Add(new SidewalkPath(roadId, side, points.ToArray()));
        }
    }
}
