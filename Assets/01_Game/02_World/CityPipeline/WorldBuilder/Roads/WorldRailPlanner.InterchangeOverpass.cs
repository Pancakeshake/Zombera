using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Certifies the surveyed short viaduct across the SmallTown approach street.
    public static partial class WorldRailPlanner
    {
        private const int SmallTownCrossingStreetId = 694000;
        private const float RoadOverpassMinimumRailClearance = 6.8f;

        private static bool TryApproveReviewedInterchange(RailInterchangeSearch search, WorldRailLink link,
            out WorldRailLink approved)
        {
            approved = link;
            if (IsSafeInterchangeLink(search, link))
                return true;
            if (link == null || !TryFindSurveyedStreet(search, out var street) ||
                !TryDetermineOverpass(search, link.Centerline, street, out var span) ||
                !IsSafeInterchangeLink(search, link, street.id))
                return false;
            approved = new WorldRailLink(link.FromSiteId, link.ToSiteId, link.Centerline, link.Bridges,
                roadOverpasses: new[] { span });
            return true;
        }

        private static bool TryFindSurveyedStreet(RailInterchangeSearch search, out RoadPolyline street)
        {
            street = null;
            foreach (var candidate in search.CityRoads)
            {
                if (candidate?.id != SmallTownCrossingStreetId || candidate.roadClass == RoadClass.Highway ||
                    candidate.isDirtTrack || candidate.pointsXZ is not { Count: 2 } path ||
                    (path[0] - new Vector2(3051.267f, 10617.948f)).sqrMagnitude > 1f ||
                    (path[1] - new Vector2(3102.5723f, 10622.119f)).sqrMagnitude > 1f)
                    continue;
                street = candidate;
                return true;
            }
            return false;
        }

        private static bool TryDetermineOverpass(RailInterchangeSearch search, IReadOnlyList<Vector3> line,
            RoadPolyline road, out WorldRailBridge span)
        {
            span = default;
            var street = new StationStreet(road.pointsXZ[0], road.pointsXZ[1], road.widthMeters * 0.5f);
            var range = FindOverpassFootprint(line, street);
            if (range.first < 0 || range.last >= line.Count - 1)
                return false;
            var begin = RegionalTrainLayout.XZ(line[range.first]);
            var end = RegionalTrainLayout.XZ(line[range.last]);
            var length = Vector2.Distance(begin, end);
            if (length < 12f || length > 30f || !HasRoadOverpassClearance(search, line, range, road))
                return false;
            span = new WorldRailBridge(begin, end);
            return true;
        }

        private static (int first, int last) FindOverpassFootprint(IReadOnlyList<Vector3> line, StationStreet street)
        {
            var first = -1;
            var last = -1;
            for (var i = 1; i < line.Count; i++)
            {
                var a = RegionalTrainLayout.XZ(line[i - 1]);
                var b = RegionalTrainLayout.XZ(line[i]);
                var length = Vector2.Distance(a, b);
                if (!RoadOverlapsStationStrip(street, (a + b) * 0.5f, (b - a).normalized, length * 0.5f, 5f))
                    continue;
                if (last >= 0 && i > last + 1)
                    return (-1, -1);
                if (first < 0)
                    first = i - 1;
                last = i;
            }
            return (first, last);
        }

        private static bool HasRoadOverpassClearance(RailInterchangeSearch search, IReadOnlyList<Vector3> line,
            (int first, int last) range, RoadPolyline road)
        {
            var cityProfile = SolveCrossingRoadGrade(search, road);
            if (cityProfile == null)
                return false;
            for (var i = range.first; i <= range.last; i++)
            {
                var rail = RegionalTrainLayout.XZ(line[i]);
                var roadCenter = ProjectToCrossingRoad(rail, road);
                var roadHeight = MaximumCrossingRoadHeight(search, road, roadCenter, cityProfile);
                if (line[i].y - roadHeight < RoadOverpassMinimumRailClearance)
                    return false;
            }
            return true;
        }

        private static PolylineHeightProfile SolveCrossingRoadGrade(RailInterchangeSearch search, RoadPolyline road)
        {
            var city = UrbanBusStreetPlan.RoadGroup(road.id);
            var roads = new List<RoadPolyline>();
            foreach (var candidate in search.CityRoads)
                if (candidate?.pointsXZ is { Count: >= 2 } && candidate.widthMeters > 0f && !candidate.isDirtTrack &&
                    candidate.roadClass != RoadClass.Highway && UrbanBusStreetPlan.RoadGroup(candidate.id) == city)
                    roads.Add(candidate);
            var profiles = PartialCityRoadProfiles.Solve(roads, point => SampleRailTerrain(search, point),
                candidate => candidate.roadClass == RoadClass.Local
                    ? search.Route.Settings.maxLocalRoadSlopeDegrees
                    : search.Route.Settings.maxArterialRoadSlopeDegrees);
            if (!profiles.TryGetValue(road.id, out var grade))
                return null;
            var locations = new List<Vector2>(grade.Count);
            var elevations = new List<float>(grade.Count);
            foreach (var sample in grade)
            {
                locations.Add(RegionalTrainLayout.XZ(sample));
                elevations.Add(sample.y);
            }
            return PolylineHeightProfile.FromHeights(locations, elevations.ToArray());
        }

        private static Vector2 ProjectToCrossingRoad(Vector2 point, RoadPolyline road)
        {
            var start = road.pointsXZ[0];
            var axis = road.pointsXZ[1] - start;
            return start + axis * Mathf.Clamp01(Vector2.Dot(point - start, axis) / axis.sqrMagnitude);
        }

        private static float MaximumCrossingRoadHeight(RailInterchangeSearch search, RoadPolyline road,
            Vector2 center, PolylineHeightProfile grade)
        {
            var axis = (road.pointsXZ[1] - road.pointsXZ[0]).normalized;
            var side = new Vector2(-axis.y, axis.x) * (road.widthMeters * 0.5f + 0.8f);
            var height = grade.SampleHeightAlongPath(center);
            for (var along = -1; along <= 1; along++)
            {
                var point = center + axis * (along * 2f);
                height = Mathf.Max(height, SampleRailTerrain(search, point));
                height = Mathf.Max(height, SampleRailTerrain(search, point + side));
                height = Mathf.Max(height, SampleRailTerrain(search, point - side));
            }
            return height + Mathf.Max(0.25f, search.Route.Settings.roadSurfaceLiftMeters +
                search.Route.Settings.roadGroundClearanceMeters);
        }

        private static float SampleRailTerrain(RailInterchangeSearch search, Vector2 point) =>
            LandformFieldSampling.SampleBilinear(search.Route.Landforms, point.x, point.y);
    }
}
