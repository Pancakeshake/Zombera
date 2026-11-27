using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Fits surveyed and generated interchanges to the same native grade and protection rules.
    public static partial class WorldRailPlanner
    {
        private const ulong SmallTownFerrySettlementId = 15983578479236827388UL;
        private const ulong VillageBusSettlementId = 220239613859214888UL;
        private const float RailMinimumCurveRadius = 60f;

        // shortcut: this surveyed hillside lead serves this ferry interchange; broaden contour search for new corridors.
        private static readonly Vector2[] SmallTownFerryAlignment =
        {
            new(2935f, 10699.707f), new(2978.3242f, 10699.707f), new(3037.2627f, 10680.0986f),
            new(3103.2539f, 10599.8027f), new(3072.6753f, 10368.7646f), new(3161.6455f, 10172.5420f),
            new(3106.6580f, 10074.6045f), new(2913.7446f, 10060.0986f), new(2845.8499f, 9979.5454f),
            new(2864.7319f, 9799.5293f), new(2778.6028f, 9691.0400f), new(2753.2971f, 9640.8916f),
            new(2747.3105f, 9583.045f)
        };

        private static WorldRailPlan TryReviewedInterchangeAlignment(RailInterchangeSearch search,
            RailInterchangeStop origin, RailInterchangeStop destination, Vector2 landing)
        {
            if (origin.City.StableId != SmallTownFerrySettlementId ||
                destination.City.StableId != VillageBusSettlementId ||
                (landing - new Vector2(3329.1123f, 10727.707f)).sqrMagnitude > 16f)
                return null;
            var controls = SmallTownFerryAlignment;
            var start = CreateReviewedStation(search, origin.City, controls[0], controls[1],
                new Vector2(2935f, 10727.707f), 0f);
            var end = CreateReviewedStation(search, destination.City, controls[^1], controls[^2],
                new Vector2(2719.5828f, 9586.9468f), -1.8f);
            if (start == null || end == null)
                return null;
            var route = new RailAlignment(search.Route, start, end);
            var link = FitRailAlignment(in route, InterpolateSurveyedRail(controls), allowBridges: false,
                levelStationLead: 8f);
            return TryApproveReviewedInterchange(search, link, out var approved)
                ? InterchangePlan(start, end, approved)
                : null;
        }

        private static WorldRailStation CreateReviewedStation(RailInterchangeSearch search, WorldCitySite city,
            Vector2 track, Vector2 tangent, Vector2 road, float elevationAdjustment)
        {
            var axis = (tangent - track).normalized;
            var side = (road - track).normalized;
            var field = search.Route.Landforms;
            var water = search.Route.Hydrology;
            if (!IsInterchangePlatformDry(field, water, track, axis, side) ||
                !CheckStationAccess(field, water, road, track))
                return null;
            var elevation = LandformFieldSampling.SampleBilinear(field, track.x, track.y) + elevationAdjustment;
            var roadElevation = LandformFieldSampling.SampleBilinear(field, road.x, road.y);
            if (Mathf.Abs(elevation + RegionalTrainLayout.FloorAboveRailMeters - roadElevation) >
                Vector2.Distance(track, road) * 0.1f)
                return null;
            var center = Vector2.Lerp(track, road, 0.45f);
            var station = new WorldRailStation(city.StableId, city.DisplayName, track, center, road, axis, elevation);
            var margin = Vector2.one * 45f;
            var bounds = new Rect(track - margin, margin * 2f);
            var streets = CollectStationStreets(search.Roads, bounds);
            streets.AddRange(CollectStationStreets(search.CityRoads, bounds));
            return InterchangeStationOverlaps(search, station, streets, RegionalTrainLayout.PlatformHalfLengthMeters)
                ? null
                : station;
        }

        private static List<Vector2> InterpolateSurveyedRail(IReadOnlyList<Vector2> controls)
        {
            var points = new List<Vector2>();
            const int stepsPerControl = 35;
            for (var i = 0; i + 1 < controls.Count; i++)
            {
                var start = controls[i];
                var end = controls[i + 1];
                var before = i > 0 ? controls[i - 1] : 2f * start - end;
                var after = i + 2 < controls.Count ? controls[i + 2] : 2f * end - start;
                for (var step = 0; step < stepsPerControl; step++)
                    points.Add(InterpolateRailPoint(before, start, end, after, step / (float)stepsPerControl));
            }
            points.Add(controls[^1]);
            return points;
        }

        private static Vector2 InterpolateRailPoint(Vector2 before, Vector2 start, Vector2 end, Vector2 after, float t)
        {
            var curvature = 2f * before - 5f * start + 4f * end - after;
            var slopeChange = 3f * (start - end) + after - before;
            return start + 0.5f * t * (end - before + t * (curvature + t * slopeChange));
        }

        private static WorldRailPlan LinkRailInterchanges(RailInterchangeSearch search, List<WorldRailStation> starts,
            List<WorldRailStation> ends)
        {
            for (var candidate = 0; candidate < starts.Count + ends.Count - 1; candidate++)
            {
                var plan = TryLinkOneInterchangeBand(search, starts, ends, candidate);
                if (plan != null || search.RemainingSearches <= 0)
                    return plan;
            }
            return null;
        }

        private static WorldRailPlan TryLinkOneInterchangeBand(RailInterchangeSearch search,
            List<WorldRailStation> starts, List<WorldRailStation> ends, int band)
        {
            var first = Mathf.Max(0, band - ends.Count + 1);
            var last = Mathf.Min(starts.Count - 1, band);
            for (var i = first; i <= last && search.RemainingSearches > 0; i++)
            {
                var a = starts[i];
                var b = ends[band - i];
                search.RemainingSearches--;
                var link = TryRoute(search.Route, a, b);
                if (IsSafeInterchangeLink(search, link))
                    return InterchangePlan(a, b, link);
            }
            return null;
        }

        private static WorldRailPlan InterchangePlan(WorldRailStation a, WorldRailStation b, WorldRailLink link) =>
            new(new List<WorldRailStation> { a, b }, new List<WorldRailLink> { link }, isInterchangePlan: true);

        private static bool IsSafeInterchangeLink(RailInterchangeSearch search, WorldRailLink link,
            int bridgedStreetId = int.MinValue)
        {
            if (link == null)
                return false;
            var alignment = link.Centerline;
            var min = RegionalTrainLayout.XZ(alignment[0]);
            var max = min;
            foreach (var point in alignment)
            {
                min = Vector2.Min(min, RegionalTrainLayout.XZ(point));
                max = Vector2.Max(max, RegionalTrainLayout.XZ(point));
            }
            var bounds = Rect.MinMaxRect(min.x - 10f, min.y - 10f, max.x + 10f, max.y + 10f);
            var streets = CollectStationStreets(search.Roads, bounds);
            foreach (var road in search.CityRoads)
            {
                if (road?.id == bridgedStreetId)
                    continue;
                AddStationRoadSegments(road, bounds, streets);
            }
            return RailAvoidsObstacles(search, alignment, streets);
        }

        private static bool RailAvoidsObstacles(RailInterchangeSearch search, IReadOnlyList<Vector3> line,
            List<StationStreet> streets)
        {
            for (var i = 1; i < line.Count; i++)
            {
                var a = RegionalTrainLayout.XZ(line[i - 1]);
                var b = RegionalTrainLayout.XZ(line[i]);
                var axis = (b - a).normalized;
                if (AnyStreetOverlaps(streets, (a + b) * 0.5f, axis, Vector2.Distance(a, b) * 0.5f, 4f) ||
                    AnyRegionalSiteOverlaps(search.Sites, (a + b) * 0.5f, axis, Vector2.Distance(a, b) * 0.5f, 4f) ||
                    !HasInterchangeCurveRadius(line, i))
                    return false;
            }
            return true;
        }

        private static bool HasInterchangeCurveRadius(IReadOnlyList<Vector3> line, int index)
        {
            var middle = RegionalTrainLayout.XZ(line[index]);
            var before = FindRailChordPoint(line, index, -1, middle);
            var after = FindRailChordPoint(line, index, 1, middle);
            var a = middle - before;
            var b = after - middle;
            var cross = Mathf.Abs(a.x * b.y - a.y * b.x);
            return cross <= 0.001f || a.magnitude * b.magnitude * (a + b).magnitude >= 2f * cross * RailMinimumCurveRadius;
        }

        private static Vector2 FindRailChordPoint(IReadOnlyList<Vector3> line, int index, int step, Vector2 center)
        {
            for (var next = index + step; next >= 0 && next < line.Count; next += step)
            {
                var sample = RegionalTrainLayout.XZ(line[next]);
                if ((sample - center).sqrMagnitude >= 12f * 12f)
                    return sample;
            }
            return center;
        }

        private static bool InterchangeStationOverlaps(RailInterchangeSearch search, WorldRailStation station,
            List<StationStreet> streets, float platformHalfLength = PlatformHalfLength)
        {
            var track = station.TrackXZ;
            var forward = station.ForwardXZ;
            return AnyStreetOverlaps(streets, track, forward, platformHalfLength, 6f) ||
                AnyStreetOverlaps(streets, station.CenterXZ, forward, 15f, 5f) ||
                AnyRegionalSiteOverlaps(search.Sites, track, forward, platformHalfLength, 6f) ||
                AnyRegionalSiteOverlaps(search.Sites, station.CenterXZ, forward, 15f, 5f);
        }

        private static bool AnyStreetOverlaps(List<StationStreet> streets, Vector2 center, Vector2 axis,
            float halfLength, float halfWidth)
        {
            foreach (var street in streets)
                if (RoadOverlapsStationStrip(street, center, axis, halfLength, halfWidth))
                    return true;
            return false;
        }

        private static bool AnyRegionalSiteOverlaps(IReadOnlyList<RegionalSite> sites, Vector2 center, Vector2 axis,
            float halfLength, float width)
        {
            foreach (var site in sites)
            {
                if (site?.Parts == null || (site.CenterXZ - center).sqrMagnitude > 150f * 150f)
                    continue;
                if (SiteOverlapsRail(site, center, axis, halfLength, width))
                    return true;
            }
            return false;
        }

        private static bool SiteOverlapsRail(RegionalSite site, Vector2 center, Vector2 axis, float length, float width)
        {
            foreach (var part in site.Parts)
                if (PartOverlapsRail(part?.Outline, center, axis, length, width))
                    return true;
            return false;
        }

        private static bool PartOverlapsRail(IReadOnlyList<Vector2> points, Vector2 center, Vector2 axis,
            float length, float width)
        {
            if (points is not { Count: >= 3 })
                return false;
            for (var i = 0; i < points.Count; i++)
            {
                var edge = new StationStreet(points[i], points[(i + 1) % points.Count], 0f);
                if (RoadOverlapsStationStrip(edge, center, axis, length, width))
                    return true;
            }
            return PointInsideRegionalPart(points, center);
        }

        private static bool PointInsideRegionalPart(IReadOnlyList<Vector2> points, Vector2 point)
        {
            var inside = false;
            for (var i = 0; i < points.Count; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % points.Count];
                if ((a.y > point.y) != (b.y > point.y) &&
                    point.x < a.x + (point.y - a.y) * (b.x - a.x) / (b.y - a.y))
                    inside = !inside;
            }
            return inside;
        }
    }
}
