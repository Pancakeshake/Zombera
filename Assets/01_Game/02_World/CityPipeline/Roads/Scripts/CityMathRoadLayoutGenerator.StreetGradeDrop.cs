using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    public static partial class CityMathRoadLayoutGenerator
    {
        // A block outline is inset from the road centreline, so matching has to tolerate that gap.
        private const float GradeFrontageMatchMeters = 14f;
        private const float GradeTypicalLotWidthMeters = 18f;
        private const float GradeBuildableReliefMeters = 12f;
        // WB-FIX 17 round 3: the brief-13 rear-lane width; a lane's own hard grade lives on
        // PartialCityRoadProfiles.StreetLaneHardGradePercent so there is one value.
        internal const float StreetLaneWidthMeters = 6f;

        private readonly struct GradeBlockEdge
        {
            public readonly int Block;
            public readonly Vector2 Start;
            public readonly Vector2 End;

            public GradeBlockEdge(int block, Vector2 start, Vector2 end)
            {
                Block = block;
                Start = start;
                End = end;
            }
        }

        /// <summary>
        ///     WB-FIX 46: a road the profile cannot hold under the hard cap still has lots on it, so
        ///     removing it from the graded bed only is not enough. This drops it from the street
        ///     layout before blocks, lots and the road mesh are built. A too-steep road is kept only
        ///     when a buildable block beside it has no other road or lane (the access rule); other
        ///     blocks lose that frontage and are refaced from their remaining edges.
        /// </summary>
        internal static void ApplyStreetGradeDrops(OrganicStreetLayout streets, float width,
            RoadNetworkSettings settings, Func<Vector2, float> sampleTerrain)
        {
            if (streets == null || sampleTerrain == null || settings?.StreetCapOn != true)
                return;
            var roadWidth = Mathf.Max(1f, width);
            var nextId = CurrentOrganicStreetIdBase;
            streets.StreetIds.Clear();
            foreach (var _ in streets.Streets)
                streets.StreetIds.Add(nextId++);
            foreach (var road in streets.DetailStreets)
                if (road.id == 0)
                    road.id = nextId++;

            var roads = new List<RoadPolyline>(streets.Streets.Count + streets.DetailStreets.Count);
            var streetRoads = new RoadPolyline[streets.Streets.Count];
            for (var i = 0; i < streets.Streets.Count; i++)
            {
                var street = streets.Streets[i];
                var road = new RoadPolyline
                {
                    id = streets.StreetIds[i],
                    roadClass = RoadClass.Local,
                    widthMeters = roadWidth
                };
                road.pointsXZ.Add(street.Start);
                road.pointsXZ.Add(street.End);
                streetRoads[i] = road;
                roads.Add(road);
            }
            roads.AddRange(streets.DetailStreets.FindAll(road => road != null && road.pointsXZ != null && road.pointsXZ.Count >= 2));

            var cap = new PartialCityRoadProfiles.StreetGradeCap(
                settings.StreetMaxGradePercent, settings.StreetHardGradePercent);
            var maxFill = settings.StreetMaxFillMeters;
            var maxCut = settings.StreetMaxCutMeters;
            var solved = PartialCityRoadProfiles.Solve(roads, sampleTerrain, out var diagnostics,
                _ => settings.StreetHardGradeDegrees, null, maxFill, maxCut, cap, LaneHardPercent(settings));

            var overHard = new HashSet<int>(diagnostics.GradeOverHardRoads);
            if (overHard.Count == 0) return;

            var blockEdges = CollectBlockEdges(streets, sampleTerrain, out var buildable);

            // WB-FIX 17 round 3: an over-cap street with lots becomes a narrow lane instead of
            // dropping, so its lots keep frontage. A lane is only kept when the same cut/fill
            // envelope holds it under the 20% lane cap; otherwise it is still a drop candidate.
            var laneRoads = FindLaneRoads(streets, roads, overHard, buildable);
            streets.GradeLaneCandidates += laneRoads.Count;
            var laneWidth = Mathf.Clamp(StreetLaneWidthMeters, 3f, roadWidth);
            if (laneRoads.Count > 0)
            {
                foreach (var road in roads)
                {
                    if (!laneRoads.Contains(road.id)) continue;
                    road.isStreetGradeLane = true;
                    road.widthMeters = laneWidth;
                }
                solved = PartialCityRoadProfiles.Solve(roads, sampleTerrain, out diagnostics,
                    _ => settings.StreetHardGradeDegrees, null, maxFill, maxCut, cap, LaneHardPercent(settings));
                var overLaneCap = new List<int>();
                foreach (var id in laneRoads)
                {
                    if (solved.TryGetValue(id, out var laneProfile) &&
                        MaxGradePercent(laneProfile) <= PartialCityRoadProfiles.StreetLaneHardGradePercent + 0.01f)
                        continue;
                    overLaneCap.Add(id);
                    if (solved.TryGetValue(id, out var rejected))
                        streets.GradeLaneRejectedMaxPercent = Mathf.Max(
                            streets.GradeLaneRejectedMaxPercent, MaxGradePercent(rejected));
                    foreach (var road in roads)
                        if (road.id == id)
                        {
                            road.isStreetGradeLane = false;
                            road.widthMeters = roadWidth;
                        }
                }
                streets.GradeLaneOverCap += overLaneCap.Count;
                foreach (var id in overLaneCap) laneRoads.Remove(id);
                // Re-solve with only the lanes that fit the 20% cap; the rest are normal drops.
                solved = PartialCityRoadProfiles.Solve(roads, sampleTerrain, out diagnostics,
                    _ => settings.StreetHardGradeDegrees, null, maxFill, maxCut, cap, LaneHardPercent(settings));
                overHard = new HashSet<int>(diagnostics.GradeOverHardRoads);
            }

            var overEdges = new List<int>();
            for (var e = 0; e < blockEdges.Count; e++)
            {
                var edge = blockEdges[e];
                foreach (var road in roads)
                {
                    if (!overHard.Contains(road.id) || road.pointsXZ.Count < 2) continue;
                    if (MatchesGradeRoad(edge.Start, edge.End, road))
                    {
                        overEdges.Add(e);
                        break;
                    }
                }
            }

            // Serve every buildable block from the roads that survive; only a block with no other
            // road gets one over-hard edge kept for access.
            var keptForAccess = new HashSet<int>();
            var served = new bool[streets.Blocks.Count];
            MarkServedBlocks(streets, roads, overHard, keptForAccess, blockEdges, served);
            var guard = 0;
            while (guard++ < 128)
            {
                var changed = false;
                for (var b = 0; b < streets.Blocks.Count; b++)
                {
                    if (served[b]) continue;
                    var best = -1;
                    var bestLength = -1f;
                    for (var e = 0; e < blockEdges.Count; e++)
                    {
                        if (blockEdges[e].Block != b || !overEdges.Contains(e)) continue;
                        var road = FindGradeRoad(roads, overHard, blockEdges[e]);
                        if (road == null) continue;
                        var length = Vector2.Distance(blockEdges[e].Start, blockEdges[e].End);
                        if (length <= bestLength) continue;
                        bestLength = length;
                        best = road.id;
                    }
                    if (best < 0) continue;
                    keptForAccess.Add(best);
                    MarkServedBlocks(streets, roads, overHard, keptForAccess, blockEdges, served);
                    changed = true;
                    break;
                }
                if (!changed) break;
            }

            var dropped = new List<int>();
            foreach (var id in overHard)
                if (!keptForAccess.Contains(id))
                    dropped.Add(id);
            dropped.Sort();
            var kept = new List<int>(keptForAccess);
            kept.Sort();

            var lost = 0;
            var refaced = 0;
            for (var e = 0; e < blockEdges.Count; e++)
            {
                if (!overEdges.Contains(e)) continue;
                var edge = blockEdges[e];
                var road = FindGradeRoad(roads, overHard, edge);
                if (road == null || !dropped.Contains(road.id)) continue;
                var lots = Mathf.Max(1, Mathf.RoundToInt(
                    Vector2.Distance(edge.Start, edge.End) / GradeTypicalLotWidthMeters));
                if (buildable[edge.Block])
                    refaced += lots;
                else
                    lost += lots;
                RemoveFrontageEdge(streets.Blocks[edge.Block], edge.Start, edge.End);
            }

            streets.GradeDroppedSegments.Clear();
            foreach (var road in roads)
            {
                if (!dropped.Contains(road.id) || road.pointsXZ.Count < 2) continue;
                for (var i = 1; i < road.pointsXZ.Count; i++)
                    streets.GradeDroppedSegments.Add((road.pointsXZ[i - 1], road.pointsXZ[i]));
            }

            foreach (var road in streets.DetailStreets)
                if (keptForAccess.Contains(road.id))
                    road.isGradeKeptForAccess = true;
            for (var i = streets.Streets.Count - 1; i >= 0; i--)
            {
                if (!dropped.Contains(streets.StreetIds[i])) continue;
                streets.Streets.RemoveAt(i);
                streets.StreetIds.RemoveAt(i);
            }
            streets.DetailStreets.RemoveAll(road => dropped.Contains(road.id));

            // A surviving lane leaves the straight-street list (fixed width) and joins the detail
            // roads with the brief-13 lane width, so the network and mesh keep its frontage.
            var lanes = new List<int>(laneRoads);
            lanes.Sort();
            foreach (var id in lanes)
            {
                var road = roads.Find(candidate => candidate.id == id);
                if (road == null) continue;
                var streetIndex = streets.StreetIds.IndexOf(id);
                if (streetIndex >= 0)
                {
                    streets.Streets.RemoveAt(streetIndex);
                    streets.StreetIds.RemoveAt(streetIndex);
                    if (!streets.DetailStreets.Contains(road))
                        streets.DetailStreets.Add(road);
                }
            }

            streets.GradeDroppedRoads.Clear();
            streets.GradeDroppedRoads.AddRange(dropped);
            streets.GradeKeptForAccessRoads.Clear();
            streets.GradeKeptForAccessRoads.AddRange(kept);
            streets.GradeLaneRoads.Clear();
            streets.GradeLaneRoads.AddRange(lanes);
            streets.LostFrontageCases = lost;
            streets.RefacedCases = refaced;
        }

        private static List<GradeBlockEdge> CollectBlockEdges(OrganicStreetLayout streets,
            Func<Vector2, float> sampleTerrain, out bool[] buildable)
        {
            var edges = new List<GradeBlockEdge>();
            buildable = new bool[streets.Blocks.Count];
            for (var b = 0; b < streets.Blocks.Count; b++)
            {
                var outline = streets.Blocks[b].Outline;
                if (outline == null || outline.Count < 3) continue;
                var min = outline[0];
                var max = outline[0];
                for (var i = 0; i < outline.Count; i++)
                {
                    min = Vector2.Min(min, outline[i]);
                    max = Vector2.Max(max, outline[i]);
                    var next = outline[(i + 1) % outline.Count];
                    edges.Add(new GradeBlockEdge(b, outline[i], next));
                }
                buildable[b] = BlockBuildable(min, max, sampleTerrain);
            }
            return edges;
        }

        /// <summary>
        ///     A block with more relief than the lot cut/fill can absorb produces no buildings, so
        ///     its dropped frontage is a lost lot rather than a reason to keep a road.
        /// </summary>
        private static bool BlockBuildable(Vector2 min, Vector2 max, Func<Vector2, float> sampleTerrain)
        {
            var low = float.PositiveInfinity;
            var high = float.NegativeInfinity;
            for (var z = 0; z <= 2; z++)
            for (var x = 0; x <= 2; x++)
            {
                var height = sampleTerrain(new Vector2(
                    Mathf.Lerp(min.x, max.x, x * 0.5f),
                    Mathf.Lerp(min.y, max.y, z * 0.5f)));
                low = Mathf.Min(low, height);
                high = Mathf.Max(high, height);
            }
            return high - low < GradeBuildableReliefMeters;
        }

        private static void MarkServedBlocks(OrganicStreetLayout streets, List<RoadPolyline> roads,
            HashSet<int> overHard, HashSet<int> keptForAccess, List<GradeBlockEdge> blockEdges, bool[] served)
        {
            for (var i = 0; i < served.Length; i++) served[i] = false;
            foreach (var edge in blockEdges)
            {
                if (served[edge.Block]) continue;
                foreach (var road in roads)
                {
                    if (road.pointsXZ.Count < 2) continue;
                    if (overHard.Contains(road.id) && !keptForAccess.Contains(road.id)) continue;
                    if (!MatchesGradeRoad(edge.Start, edge.End, road)) continue;
                    served[edge.Block] = true;
                    break;
                }
            }
        }

        /// <summary>
        ///     WB-FIX 17 round 3: only a buildable block's open (lot-facing) edge justifies keeping an
        ///     over-cap street as a lane. A street with no lots can still be dropped.
        /// </summary>
        private static HashSet<int> FindLaneRoads(OrganicStreetLayout streets, List<RoadPolyline> roads,
            HashSet<int> overHard, bool[] buildable)
        {
            var lanes = new HashSet<int>();
            for (var b = 0; b < streets.Blocks.Count; b++)
            {
                if (!buildable[b]) continue;
                var block = streets.Blocks[b];
                var outline = block.Outline;
                if (outline == null) continue;
                for (var i = 0; i < outline.Count; i++)
                {
                    var start = outline[i];
                    var end = outline[(i + 1) % outline.Count];
                    // ExteriorEdges are the block sides with no street; every other side is a
                    // street or row that lots front, including row edges not in OpenEdges.
                    if (IsNoLotEdge(block, start, end)) continue;
                    foreach (var road in roads)
                    {
                        if (!overHard.Contains(road.id) || road.pointsXZ.Count < 2 ||
                            road.isOrganicRiverBridge || road.turnaroundRadiusMeters > 0f)
                            continue;
                        if (MatchesGradeRoad(start, end, road))
                            lanes.Add(road.id);
                    }
                }
            }
            return lanes;
        }

        private static bool IsNoLotEdge(OrganicStreetBlock block, Vector2 start, Vector2 end)
        {
            foreach (var edge in block.ExteriorEdges)
                if (SegmentsNear(start, end, edge.Start, edge.End))
                    return true;
            return false;
        }

        private static Func<RoadPolyline, float> LaneHardPercent(RoadNetworkSettings settings) =>
            road => road.isStreetGradeLane
                ? PartialCityRoadProfiles.StreetLaneHardGradePercent
                : settings.StreetHardGradePercent;

        private static float MaxGradePercent(IReadOnlyList<Vector3> profile)
        {
            var maximum = 0f;
            for (var i = 1; i < profile.Count; i++)
            {
                var run = Vector2.Distance(
                    new Vector2(profile[i - 1].x, profile[i - 1].z),
                    new Vector2(profile[i].x, profile[i].z));
                if (run < 0.5f) continue;
                maximum = Mathf.Max(maximum, Mathf.Abs(profile[i].y - profile[i - 1].y) / run * 100f);
            }
            return maximum;
        }

        private static RoadPolyline FindGradeRoad(List<RoadPolyline> roads, HashSet<int> overHard,
            GradeBlockEdge edge)
        {
            foreach (var road in roads)
                if (overHard.Contains(road.id) && road.pointsXZ.Count >= 2 &&
                    MatchesGradeRoad(edge.Start, edge.End, road))
                    return road;
            return null;
        }

        private static bool MatchesGradeRoad(Vector2 start, Vector2 end, RoadPolyline road)
        {
            for (var i = 1; i < road.pointsXZ.Count; i++)
            {
                if (SegmentsNear(start, end, road.pointsXZ[i - 1], road.pointsXZ[i]))
                    return true;
            }
            return false;
        }

        private static bool SegmentsNear(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            const float tolerance = GradeFrontageMatchMeters;
            return DistanceToSegment((a + b) * 0.5f, c, d) <= tolerance
                && DistanceToSegment(c, a, b) <= tolerance
                && DistanceToSegment(d, a, b) <= tolerance;
        }

        private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var axis = b - a;
            if (axis.sqrMagnitude < 1e-6f) return Vector2.Distance(point, a);
            var t = Mathf.Clamp01(Vector2.Dot(point - a, axis) / axis.sqrMagnitude);
            return Vector2.Distance(point, a + axis * t);
        }

        private static void RemoveFrontageEdge(OrganicStreetBlock block, Vector2 start, Vector2 end)
        {
            block.OpenEdges.RemoveAll(edge =>
                SegmentsNear(start, end, edge.Start, edge.End));
            block.ExteriorEdges.RemoveAll(edge =>
                SegmentsNear(start, end, edge.Start, edge.End));
        }
    }
}
