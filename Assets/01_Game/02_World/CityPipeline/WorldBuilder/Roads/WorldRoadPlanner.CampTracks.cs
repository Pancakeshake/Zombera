using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Routes wilderness access from the regional road network to its planned landmark sites.
    public sealed partial class WorldRoadPlanner
    {
        private const int CampTrackIdBase = 40000;
        private const float MaximumTrackReach = 4200f;
        private const float MinimumTrackReach = 40f;
        private const float RouteMargin = 240f;
        private const float MainHighwayBranchPenalty = 250f;
        private const int MaximumBranchAttempts = 6;
        private const float MinimumSpurAngleSine = 0.45f;
        private const float LargeCampTrackSpacing = 1100f;
        private const int LegacyWildernessRouteAttempts = 24;

        internal static int ResolveCampTrackTarget(float width, float height) =>
            Mathf.Min(width, height) >= 11000f ? 12 : 1;

        private static void AddCampTracks(RoadNetworkRuntime network, WorldSitePlan sites,
            RoadNetworkSettings settings, IWorldTerrainQuery terrain, int trackTarget)
        {
            if (terrain == null)
                return;

            RemoveCampTracks(network);
            var approaches = new List<Vector2>(trackTarget);
            for (var i = 0; i < sites.LandmarkSites.Count; i++)
            {
                var landmark = sites.LandmarkSites[i];
                if (landmark == null)
                    continue;

                var path = FindCampTrack(network.Roads, landmark.CenterXZ, settings, terrain);
                if (path == null)
                    continue;

                AddCampTrack(network, settings, i, path);
                approaches.Add(path[0]);
            }

            if (approaches.Count < trackTarget)
                AddWildernessCampTracks(network, sites, settings, terrain, trackTarget, approaches);
        }

        private static void AddCampTrack(RoadNetworkRuntime network, RoadNetworkSettings settings, int index, List<Vector2> path)
        {
            network.AddRoad(new RoadPolyline
            {
                id = CampTrackIdBase + index,
                roadClass = RoadClass.Local,
                widthMeters = settings.DirtTrackWidthMeters,
                isDirtTrack = true,
                preserveWorldPath = true,
                pointsXZ = path
            });
        }

        private static void AddWildernessCampTracks(RoadNetworkRuntime network, WorldSitePlan sites,
            RoadNetworkSettings settings, IWorldTerrainQuery terrain, int trackTarget, List<Vector2> approaches)
        {
            var branches = new List<(Vector2 Point, Vector2 Axis, float Priority)>();
            var random = new System.Random(unchecked(network.Seed ^ 0x43706D70));
            foreach (var road in network.Roads)
            {
                if (road?.roadClass == RoadClass.Highway && road.pointsXZ?.Count >= 2)
                    CollectWildernessBranches(road, sites.CitySites, terrain, random, branches);
            }
            branches.Sort((a, b) => a.Priority.CompareTo(b.Priority));
            var routeAttempts = 0;
            var nextTrack = sites.LandmarkSites.Count;
            var limit = trackTarget == 1 ? LegacyWildernessRouteAttempts : trackTarget * 6;
            foreach (var branch in branches)
            {
                if (approaches.Count >= trackTarget || routeAttempts >= limit)
                    break;
                if (!ClearsCampApproaches(branch.Point, approaches))
                    continue;
                var path = RouteWildernessCamp(branch.Point, branch.Axis, sites.CitySites, settings, terrain, random,
                    ref routeAttempts, limit);
                if (path == null)
                    continue;
                AddCampTrack(network, settings, nextTrack++, path);
                approaches.Add(path[0]);
            }
        }

        private static bool ClearsCampApproaches(Vector2 point, List<Vector2> approaches)
        {
            foreach (var approach in approaches)
                if ((point - approach).sqrMagnitude < LargeCampTrackSpacing * LargeCampTrackSpacing)
                    return false;
            return true;
        }

        private static void CollectWildernessBranches(RoadPolyline road, IReadOnlyList<WorldCitySite> cities,
            IWorldTerrainQuery terrain, System.Random random, List<(Vector2 Point, Vector2 Axis, float Priority)> branches)
        {
            var points = road.pointsXZ;
            for (var i = 1; i < points.Count; i++)
            {
                var axis = points[i] - points[i - 1];
                if (axis.sqrMagnitude < 1f)
                    continue;

                var stations = Mathf.Clamp(Mathf.CeilToInt(axis.magnitude / 160f), 1, 16);
                for (var station = 0; station < stations; station++)
                {
                    var start = points[i - 1] + axis * ((station + 0.5f) / stations);
                    if (HasDryGround(terrain, start) && !IsNearCity(cities, start))
                        branches.Add((start, axis, (float)random.NextDouble() + (road.isRegionalConnector ? 0f : 1f)));
                }
            }
        }

        private static List<Vector2> RouteWildernessCamp(Vector2 start, Vector2 axis, IReadOnlyList<WorldCitySite> cities,
            RoadNetworkSettings settings, IWorldTerrainQuery terrain, System.Random random, ref int routeAttempts, int limit)
        {
            var outward = new Vector2(-axis.y, axis.x).normalized * (random.Next(2) == 0 ? -1f : 1f);
            for (var attempt = 0; attempt < 4 && routeAttempts < limit; attempt++)
            {
                var side = attempt % 2 == 0 ? outward : -outward;
                var end = start + side * random.Next(100, 281) + axis.normalized * random.Next(-45, 46);
                if (!HasSuitableCampSite(cities, terrain, end))
                    continue;

                routeAttempts++;
                var path = TryBuildCampApproach(start, end, side, settings, terrain) ??
                           RouteCampTrack(start, end, settings, terrain);
                if (LeavesPavedRoad(path, axis))
                    return path;
            }
            return null;
        }

        private static List<Vector2> TryBuildCampApproach(Vector2 start, Vector2 end, Vector2 outward,
            RoadNetworkSettings settings, IWorldTerrainQuery terrain)
        {
            var distance = Vector2.Distance(start, end);
            var turn = start + outward * (distance * 0.42f);
            var segments = Mathf.CeilToInt(distance / 12f);
            var path = new List<Vector2>(segments + 1);
            for (var i = 0; i <= segments; i++)
            {
                var t = i / (float)segments;
                path.Add(Vector2.Lerp(Vector2.Lerp(start, turn, t), Vector2.Lerp(turn, end, t), t));
            }

            return IsDryTrack(path, terrain) && MeetsCampGroundGrade(path, settings, terrain) ? path : null;
        }

        private static bool MeetsCampGroundGrade(IReadOnlyList<Vector2> path, RoadNetworkSettings settings,
            IWorldTerrainQuery terrain)
        {
            var maxRise = Mathf.Tan(settings.DirtTrackMaxGradeDegrees * Mathf.Deg2Rad);
            var previousPoint = path[0];
            if (!TrySampleCampHeight(terrain, previousPoint, out var previous))
                return false;

            for (var i = 1; i < path.Count; i++)
            {
                var point = path[i];
                if (terrain.SampleNoBuildMask(point) >= 0.5f)
                    return false;

                // Span more than one planning cell so nearest-cell sampling does not turn its step into a cliff.
                var distance = Vector2.Distance(point, previousPoint);
                if (distance < 24f && i < path.Count - 1)
                    continue;
                if (!TrySampleCampHeight(terrain, point, out var height) ||
                    Mathf.Abs(height - previous) > Mathf.Max(15f, distance) * maxRise)
                    return false;
                previousPoint = point;
                previous = height;
            }
            return true;
        }

        private static bool TrySampleCampHeight(IWorldTerrainQuery terrain, Vector2 point, out float height)
        {
            if (terrain is WorldTerrainQueryService query)
                return query.TrySampleInterpolatedHeight(point, out height);
            return terrain.TrySampleHeight(point, out height);
        }

        private static bool HasSuitableCampSite(IReadOnlyList<WorldCitySite> cities, IWorldTerrainQuery terrain,
            Vector2 end) => !IsNearCity(cities, end) && HasDryGround(terrain, end) &&
            terrain.TrySampleSlope(end, out var slope) && slope <= 15f && terrain.SampleNoBuildMask(end) < 0.5f;

        private static bool LeavesPavedRoad(IReadOnlyList<Vector2> path, Vector2 carrierAxis)
        {
            if (path == null || path.Count < 2)
                return false;

            var outward = (path[1] - path[0]).normalized;
            var tangent = carrierAxis.normalized;
            return Mathf.Abs(tangent.x * outward.y - tangent.y * outward.x) >= MinimumSpurAngleSine;
        }

        private static bool IsNearCity(IReadOnlyList<WorldCitySite> cities, Vector2 point)
        {
            foreach (var site in cities)
            {
                if (site == null)
                    continue;
                var delta = point - site.CenterXZ;
                if (Mathf.Abs(delta.x) < site.HalfWidthMeters + 120f &&
                    Mathf.Abs(delta.y) < site.HalfDepthMeters + 120f)
                    return true;
            }
            return false;
        }

        private static void RemoveCampTracks(RoadNetworkRuntime network)
        {
            for (var i = network.Roads.Count - 1; i >= 0; i--)
            {
                if (network.Roads[i].isDirtTrack)
                    network.RemoveRoad(network.Roads[i]);
            }
        }

        private static List<Vector2> FindCampTrack(IReadOnlyList<RoadPolyline> roads, Vector2 camp,
            RoadNetworkSettings settings, IWorldTerrainQuery terrain)
        {
            var branches = new List<(Vector2 Point, Vector2 Axis, float Score)>();
            if (!HasDryGround(terrain, camp))
                return null;

            foreach (var road in roads)
            {
                if (road?.roadClass == RoadClass.Highway && road.pointsXZ != null)
                    CollectCampBranches(road, camp, terrain, branches);
            }
            branches.Sort((a, b) => a.Score.CompareTo(b.Score));

            var tried = new List<Vector2>(MaximumBranchAttempts);
            foreach (var branch in branches)
            {
                if (tried.Exists(point => (point - branch.Point).sqrMagnitude < 160f * 160f))
                    continue;
                tried.Add(branch.Point);
                var path = RouteCampTrack(branch.Point, camp, settings, terrain);
                if (LeavesPavedRoad(path, branch.Axis))
                    return path;
                if (tried.Count >= MaximumBranchAttempts)
                    break;
            }
            return null;
        }

        private static void CollectCampBranches(RoadPolyline road, Vector2 camp, IWorldTerrainQuery terrain,
            List<(Vector2 Point, Vector2 Axis, float Score)> branches)
        {
            var points = road.pointsXZ;
            var preference = road.isRegionalConnector ? 0f : MainHighwayBranchPenalty;
            for (var i = 1; i < points.Count; i++)
            {
                var start = points[i - 1];
                var axis = points[i] - start;
                if (axis.sqrMagnitude < 1f)
                    continue;

                var t = Mathf.Clamp01(Vector2.Dot(camp - start, axis) / axis.sqrMagnitude);
                var branch = start + axis * t;
                var distance = Vector2.Distance(branch, camp);
                if (distance >= MinimumTrackReach && distance <= MaximumTrackReach && HasDryGround(terrain, branch))
                    branches.Add((branch, axis, distance + preference));
            }
        }

        private static List<Vector2> RouteCampTrack(Vector2 start, Vector2 camp,
            RoadNetworkSettings settings, IWorldTerrainQuery terrain)
        {
            var margin = Vector2.one * RouteMargin;
            var min = Vector2.Min(start, camp) - margin;
            var max = Vector2.Max(start, camp) + margin;
            var bounds = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            var options = new WorldCostFieldOptions
            {
                CellSizeMeters = 12f,
                MaxTraversableWaterDepthMeters = 0f,
                MaxBridgeableWaterDepthMeters = 0f,
                RoadSettings = settings
            };
            if (!terrain.TryBuildCostField(bounds, options, out var worldField))
                return null;

            var field = TerrainRoadCostField.FromWorldCostField(worldField);
            var path = TerrainRoadPathfinder.FindPath(field, start, camp, RoadClass.Local, settings, pinEndpoints: true);
            return path != null && IsDryTrack(path, terrain) && MeetsCampGroundGrade(path, settings, terrain) ? path : null;
        }

        private static bool IsDryTrack(IReadOnlyList<Vector2> path, IWorldTerrainQuery terrain)
        {
            for (var i = 1; i < path.Count; i++)
            {
                var previous = path[i - 1];
                var next = path[i];
                var steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(previous, next) / 4f));
                for (var step = 0; step <= steps; step++)
                {
                    if (!HasDryGround(terrain, Vector2.Lerp(previous, next, step / (float)steps)))
                        return false;
                }
            }
            return true;
        }

        private static bool HasDryGround(IWorldTerrainQuery terrain, Vector2 point) =>
            terrain.TrySampleHeight(point, out _) &&
            (!terrain.TrySampleWater(point, out var water) || water.Class == WorldWaterClass.None);
    }
}
