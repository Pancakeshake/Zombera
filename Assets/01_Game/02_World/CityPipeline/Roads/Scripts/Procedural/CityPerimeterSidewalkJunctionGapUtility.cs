using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Finds where each highway leaves the city, so the perimeter sidewalk can be cut there.
    /// </summary>
    /// <remarks>
    ///     This class only ANSWERS the question "where are the mouths". Splitting a span by them lives in
    ///     <see cref="CityPerimeterSidewalkSpanSplitter"/>, and the polygon geometry that measures a crossing
    ///     lives in <see cref="CityPerimeterBandGeometry"/>. The three were one file until it passed 800
    ///     lines, all of it geometry; keeping the rule and the primitives apart is what makes the rule
    ///     readable.
    /// </remarks>
    internal static class CityPerimeterSidewalkJunctionGapUtility
    {
        internal readonly struct HighwayExitGap
        {
            public HighwayExitGap(Vector2 position, float gapWidthMeters, Vector2 cityCenter)
            {
                Position = position;
                GapWidthMeters = gapWidthMeters;
                CityCenter = cityCenter;
            }

            public Vector2 Position { get; }
            public float GapWidthMeters { get; }
            public Vector2 CityCenter { get; }
        }

        internal static List<HighwayExitGap> CollectHighwayExitGaps(
            IReadOnlyList<RoadPolyline> roads,
            IReadOnlyList<CityNamedArea> blocks,
            RoadNetworkSettings settings)
        {
            var gaps = new List<HighwayExitGap>(4);
            if (roads == null)
                return gaps;

            var cityCenters = CollectCityCenters(blocks);
            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (road?.roadClass != RoadClass.Highway || road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                var start = road.pointsXZ[0];
                var end = road.pointsXZ[^1];
                var width = road.widthMeters > 0f
                    ? road.widthMeters
                    : settings != null
                        ? settings.ResolveWidthMeters(RoadClass.Highway)
                        : 12f;

                for (var c = 0; c < cityCenters.Count; c++)
                {
                    var cityCenter = cityCenters[c];
                    var startNear = (start - cityCenter).sqrMagnitude <= (end - cityCenter).sqrMagnitude;
                    var ringPoint = startNear ? start : end;
                    TryAddGap(gaps, ringPoint, width, cityCenter);
                }
            }

            return gaps;
        }

        private static void TryAddGap(
            List<HighwayExitGap> gaps,
            Vector2 position,
            float width,
            Vector2 cityCenter)
        {
            for (var i = 0; i < gaps.Count; i++)
            {
                var existing = gaps[i];
                if ((existing.Position - position).sqrMagnitude >= 0.25f)
                    continue;
                if ((existing.CityCenter - cityCenter).sqrMagnitude >= 1f)
                    continue;

                return;
            }

            gaps.Add(new HighwayExitGap(position, width, cityCenter));
        }

        private static List<Vector2> CollectCityCenters(IReadOnlyList<CityNamedArea> blocks)
        {
            var centers = new List<Vector2>(4);
            if (blocks == null)
                return centers;

            for (var i = 0; i < blocks.Count; i++)
            {
                var block = blocks[i];

                // cityCenterXZ is only ever assigned by CityDistrictClusterPlanner, so on a build that
                // does not run that planner it is the zero vector on every block. Falling back to
                // centerXZ is what CityPerimeterSidewalkBuilder and CityPerimeterFootpathBuilder already
                // do; this method was the one place that did not, and skipping every block meant this
                // returned an EMPTY list, so no highway exit gap was ever produced.
                //
                // Measured through that: every perimeter span logged "highway gaps considered=0", and
                // three successive attempts to fix the gap ANCHORING each measured as an exact no-op
                // because they were downstream of a list that was already empty. The visible symptom was
                // the sidewalk running straight across each highway at the city edge.
                var center = block.cityCenterXZ.sqrMagnitude > 0.01f ? block.cityCenterXZ : block.centerXZ;
                if (center.sqrMagnitude < 0.01f)
                    continue;

                var duplicate = false;
                for (var c = 0; c < centers.Count; c++)
                {
                    if ((centers[c] - center).sqrMagnitude >= 1f)
                        continue;

                    duplicate = true;
                    break;
                }

                if (!duplicate)
                    centers.Add(center);
            }

            return centers;
        }
    }
}
