using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Finds dry station sites with frontage on a paved settlement road.
    public static partial class WorldRailPlanner
    {
        private const int StationCandidateCount = 8;
        private const float PlatformHalfLength = 20f;
        private const float StationTrackClearance = 4f;
        private const float StationFootprintSetback = 5f;
        private const float StationToTrackOffset = 13f;
        private const float StationCandidateSpacing = 75f;

        private static readonly Vector2[] FallbackStationOffsets =
        {
            new(0f, 0f), new(-0.4f, -0.4f), new(0f, -0.4f), new(0.4f, -0.4f),
            new(-0.4f, 0f), new(0.4f, 0f), new(-0.4f, 0.4f), new(0f, 0.4f), new(0.4f, 0.4f),
            new(-0.7f, 0f)
        };

        internal static LandformField StationScoringField(LandformField field)
        {
            if (field == null || field.HighwayCarveDelta == null)
                return field;
            var scoring = new LandformField(field.Width, field.Height, field.CellSize, field.OriginXZ);
            for (var i = 0; i < scoring.WorldHeights.Length; i++)
                scoring.WorldHeights[i] = field.WorldHeights[i] - field.HighwayCarveDelta[i];
            return scoring;
        }

        private readonly struct StationStreet
        {
            public readonly Vector2 Start;
            public readonly Vector2 End;
            public readonly float HalfWidth;

            public StationStreet(Vector2 start, Vector2 end, float halfWidth)
            {
                Start = start;
                End = end;
                HalfWidth = halfWidth;
            }
        }

        private static List<WorldRailStation> FindStationCandidates(WorldCitySite site, LandformField field,
            LandformField scoreField, HydrologyPlan hydrology, IReadOnlyList<RoadPolyline> roads)
        {
            var result = new List<WorldRailStation>(StationCandidateCount);
            if (site == null || field == null || scoreField == null || hydrology == null || roads == null)
                return result;

            var half = new Vector2(site.HalfWidthMeters, site.HalfDepthMeters);
            var search = new Rect(site.CenterXZ - half - Vector2.one * 100f, (half + Vector2.one * 100f) * 2f);
            var streets = CollectStationStreets(roads, search);
            var ranked = new List<(WorldRailStation Station, float Score)>();
            foreach (var street in streets)
                CollectFrontageCandidates(site, field, scoreField, hydrology, street, search, ranked);

            ranked.Sort(CompareStationCandidates);
            var sectors = new bool[StationCandidateCount];
            foreach (var candidate in ranked)
            {
                var sector = StationSector(site, candidate.Station);
                if (sectors[sector] || !AcceptStationCandidate(result, streets, candidate.Station))
                    continue;
                sectors[sector] = true;
            }
            foreach (var candidate in ranked)
            {
                if (result.Count >= StationCandidateCount)
                    break;
                AcceptStationCandidate(result, streets, candidate.Station);
            }
            // Lowest dry candidate first: the 2.5% grade is easier from a valley-floor station.
            result.Sort((a, b) =>
            {
                var comparison = LandformFieldSampling.SampleBilinear(scoreField, a.TrackXZ.x, a.TrackXZ.y)
                    .CompareTo(LandformFieldSampling.SampleBilinear(scoreField, b.TrackXZ.x, b.TrackXZ.y));
                if (comparison != 0)
                    return comparison;
                comparison = a.TrackXZ.x.CompareTo(b.TrackXZ.x);
                return comparison != 0 ? comparison : a.TrackXZ.y.CompareTo(b.TrackXZ.y);
            });
            return result;
        }

        // A city with no station frontage on the arterial roads still gets an interior station on dry, flat ground.
        private static WorldRailStation FindFallbackStation(WorldCitySite site, LandformField field,
            LandformField scoreField, HydrologyPlan hydrology)
        {
            var inward = site.HasHighwayEntry ? site.CenterXZ - site.HighwayEntryXZ : Vector2.up;
            if (inward.sqrMagnitude < 1f)
                inward = Vector2.up;
            inward.Normalize();
            var tangent = new Vector2(-inward.y, inward.x);
            var reach = Mathf.Min(site.HalfWidthMeters, site.HalfDepthMeters);
            WorldRailStation best = null;
            for (var offset = 0; offset < FallbackStationOffsets.Length; offset++)
            {
                var candidate = BuildFallbackStation(site, field, scoreField, hydrology, inward, tangent, reach,
                    FallbackStationOffsets[offset], 3f);
                if (candidate != null && (best == null || FallbackScore(site, candidate, scoreField) <
                        FallbackScore(site, best, scoreField)))
                    best = candidate;
            }
            // A delta city can have its only dry ground in a narrow strip between channels, outside every
            // fixed offset. Search the pad on a grid before declaring the major unreachable.
            if (best == null)
                best = FindGridFallbackStation(site, field, scoreField, hydrology, inward, tangent);
            return best;
        }

        private static WorldRailStation BuildFallbackStation(WorldCitySite site, LandformField field,
            LandformField scoreField, HydrologyPlan hydrology, Vector2 inward, Vector2 tangent, float reach,
            Vector2 offset, float clearance)
        {
            var track = site.CenterXZ + (inward * offset.x + tangent * offset.y) * reach;
            if (!IsInsideSite(site, track, 2f) || !IsDryRailPoint(scoreField, hydrology, track, clearance))
                return null;
            var center = track + tangent * StationToTrackOffset;
            if (!IsInsideSite(site, center, 2f))
                center = track - tangent * StationToTrackOffset;
            if (!IsInsideSite(site, center, 2f))
                return null;
            var frontage = track - inward * 20f;
            if (!IsInsideSite(site, frontage, 2f))
                frontage = track;
            var elevation = LandformFieldSampling.SampleBilinear(field, track.x, track.y);
            return new WorldRailStation(site.StableId, site.DisplayName, track, center, frontage,
                -inward, elevation);
        }

        private static WorldRailStation FindGridFallbackStation(WorldCitySite site, LandformField field,
            LandformField scoreField, HydrologyPlan hydrology, Vector2 inward, Vector2 tangent)
        {
            WorldRailStation best = null;
            const float step = 40f;
            var columns = Mathf.Max(1, Mathf.FloorToInt(site.HalfWidthMeters * 2f / step));
            var rows = Mathf.Max(1, Mathf.FloorToInt(site.HalfDepthMeters * 2f / step));
            for (var z = 0; z <= rows; z++)
            for (var x = 0; x <= columns; x++)
            {
                var local = new Vector2(
                    (x / (float)columns * 2f - 1f) * 0.95f,
                    (z / (float)rows * 2f - 1f) * 0.95f);
                var candidate = BuildFallbackStation(site, field, scoreField, hydrology, inward, tangent,
                    Mathf.Min(site.HalfWidthMeters, site.HalfDepthMeters), local, 0.5f);
                if (candidate != null && (best == null || FallbackScore(site, candidate, scoreField) <
                        FallbackScore(site, best, scoreField)))
                    best = candidate;
            }
            return best;
        }

        // A delta site's lowest dry spot can be an island. Prefer a station on the side the city's
        // road entry reaches, so a surface or bore route can actually join the network.
        private static float FallbackScore(WorldCitySite site, WorldRailStation station, LandformField scoreField)
        {
            var entry = site.HasHighwayEntry ? site.HighwayEntryXZ : site.CenterXZ;
            var elevation = LandformFieldSampling.SampleBilinear(scoreField, station.TrackXZ.x, station.TrackXZ.y);
            return elevation * 0.5f + Vector2.Distance(station.TrackXZ, entry) * 0.05f;
        }

        private static bool IsInsideSite(WorldCitySite site, Vector2 point, float margin) =>
            Mathf.Abs(point.x - site.CenterXZ.x) <= site.HalfWidthMeters - margin &&
            Mathf.Abs(point.y - site.CenterXZ.y) <= site.HalfDepthMeters - margin;

        private static List<StationStreet> CollectStationStreets(IReadOnlyList<RoadPolyline> roads, Rect bounds)
        {
            var segments = new List<StationStreet>();
            foreach (var road in roads)
                AddStationRoadSegments(road, bounds, segments);
            return segments;
        }

        private static void AddStationRoadSegments(RoadPolyline road, Rect bounds, List<StationStreet> segments)
        {
            if (road?.pointsXZ == null || road.isDirtTrack)
                return;
            var radius = road.widthMeters * 0.5f + 40f;
            for (var i = 1; i < road.pointsXZ.Count; i++)
            {
                var a = road.pointsXZ[i - 1];
                var b = road.pointsXZ[i];
                var min = Vector2.Min(a, b) - Vector2.one * radius;
                var max = Vector2.Max(a, b) + Vector2.one * radius;
                if (bounds.Overlaps(Rect.MinMaxRect(min.x, min.y, max.x, max.y)))
                    segments.Add(new StationStreet(a, b, road.widthMeters * 0.5f));
            }
        }

        private static void CollectFrontageCandidates(WorldCitySite site, LandformField field,
            LandformField scoreField, HydrologyPlan hydrology, StationStreet street, Rect search,
            List<(WorldRailStation Station, float Score)> ranked)
        {
            var delta = street.End - street.Start;
            var length = delta.magnitude;
            if (length < 12f)
                return;

            var forward = delta / length;
            var side = new Vector2(-forward.y, forward.x);
            var count = Mathf.Clamp(Mathf.CeilToInt(length / 35f), 1, 48);
            for (var i = 0; i < count; i++)
            {
                var frontage = street.Start + delta * ((i + 0.5f) / count);
                if (!search.Contains(frontage))
                    continue;
                TryAddStationCandidate(site, field, scoreField, hydrology, street, frontage, forward, side, ranked);
                TryAddStationCandidate(site, field, scoreField, hydrology, street, frontage, forward, -side, ranked);
            }
        }

        private static void TryAddStationCandidate(WorldCitySite site, LandformField field,
            LandformField scoreField, HydrologyPlan hydrology, StationStreet street, Vector2 frontage,
            Vector2 forward, Vector2 side, List<(WorldRailStation Station, float Score)> ranked)
        {
            var center = frontage + side * (street.HalfWidth + StationFootprintSetback + WorldRailStation.WidthMeters * 0.5f);
            var track = center + side * StationToTrackOffset;
            if (!IsInsideSite(site, frontage, 0f) || !IsInsideSite(site, center, 2f) ||
                !IsInsideSite(site, track, 2f))
                return;
            if (!CheckStationAccess(scoreField, hydrology, frontage, track))
                return;
            if (!TryGradeStationStrip(scoreField, hydrology, center, forward, side,
                    WorldRailStation.LengthMeters * 0.5f, WorldRailStation.WidthMeters * 0.5f, 2.4f,
                    out var buildingRise))
                return;
            if (!TryGradeStationStrip(scoreField, hydrology, track, forward, side, PlatformHalfLength,
                    StationTrackClearance, 2.4f, out var trackRise))
                return;

            var elevation = LandformFieldSampling.SampleBilinear(field, track.x, track.y);
            var scoreElevation = LandformFieldSampling.SampleBilinear(scoreField, track.x, track.y);
            var priority = ScoreStation(site, frontage, scoreElevation, buildingRise, trackRise);
            ranked.Add((new WorldRailStation(site.StableId, site.DisplayName, track, center, frontage, forward, elevation),
                priority));
        }

        private static bool CheckStationAccess(LandformField field, HydrologyPlan hydrology, Vector2 frontage, Vector2 track)
        {
            var previous = LandformFieldSampling.SampleBilinear(field, frontage.x, frontage.y);
            for (var i = 0; i <= 4; i++)
            {
                var point = Vector2.Lerp(frontage, track, i * 0.25f);
                if (!IsDryRailPoint(field, hydrology, point, 1f))
                    return false;
                var height = LandformFieldSampling.SampleBilinear(field, point.x, point.y);
                if (Mathf.Abs(height - previous) > 2f)
                    return false;
                previous = height;
            }
            return true;
        }

        private static bool TryGradeStationStrip(LandformField field, HydrologyPlan hydrology, Vector2 center,
            Vector2 forward, Vector2 side, float halfLength, float halfWidth, float maximumRise, out float rise)
        {
            var low = float.PositiveInfinity;
            var high = float.NegativeInfinity;
            rise = 0f;
            for (var station = -2; station <= 2; station++)
            {
                var middle = center + forward * (station * halfLength * 0.5f);
                for (var edge = -1; edge <= 1; edge++)
                {
                    var point = middle + side * (edge * halfWidth);
                    if (!IsDryRailPoint(field, hydrology, point, 2.5f))
                        return false;
                    var height = LandformFieldSampling.SampleBilinear(field, point.x, point.y);
                    low = Mathf.Min(low, height);
                    high = Mathf.Max(high, height);
                }
            }
            rise = high - low;
            return rise <= maximumRise;
        }

        private static float ScoreStation(WorldCitySite site, Vector2 frontage, float elevation, float buildingRise, float trackRise)
        {
            var relative = frontage - site.CenterXZ;
            var setback = Mathf.Max(Mathf.Abs(relative.x) / Mathf.Max(1f, site.HalfWidthMeters),
                Mathf.Abs(relative.y) / Mathf.Max(1f, site.HalfDepthMeters));
            return Mathf.Abs(setback - 0.8f) * 1.5f + buildingRise + trackRise * 2f + elevation * 0.006f;
        }

        private static int CompareStationCandidates((WorldRailStation Station, float Score) a,
            (WorldRailStation Station, float Score) b)
        {
            var comparison = a.Score.CompareTo(b.Score);
            if (comparison != 0)
                return comparison;
            comparison = a.Station.TrackXZ.x.CompareTo(b.Station.TrackXZ.x);
            return comparison != 0 ? comparison : a.Station.TrackXZ.y.CompareTo(b.Station.TrackXZ.y);
        }

        private static int StationSector(WorldCitySite site, WorldRailStation station)
        {
            var offset = station.TrackXZ - site.CenterXZ;
            var unit = (Mathf.Atan2(offset.y, offset.x) + Mathf.PI) / (2f * Mathf.PI);
            return Mathf.Min(StationCandidateCount - 1, Mathf.FloorToInt(unit * StationCandidateCount));
        }

        private static bool AcceptStationCandidate(List<WorldRailStation> selected, List<StationStreet> streets,
            WorldRailStation station)
        {
            foreach (var other in selected)
                if ((other.TrackXZ - station.TrackXZ).sqrMagnitude < StationCandidateSpacing * StationCandidateSpacing)
                    return false;

            foreach (var street in streets)
            {
                if (RoadOverlapsStationStrip(street, station.CenterXZ, station.ForwardXZ,
                        WorldRailStation.LengthMeters * 0.5f, WorldRailStation.WidthMeters * 0.5f) ||
                    RoadOverlapsStationStrip(street, station.TrackXZ, station.ForwardXZ,
                        PlatformHalfLength, StationTrackClearance))
                    return false;
            }
            selected.Add(station);
            return true;
        }

        private static bool RoadOverlapsStationStrip(StationStreet street, Vector2 center, Vector2 forward,
            float halfLength, float halfWidth)
        {
            var start = street.Start - center;
            var end = street.End - center;
            var side = new Vector2(-forward.y, forward.x);
            var enter = 0f;
            var exit = 1f;
            return ClipStationStreetAxis(Vector2.Dot(start, forward), Vector2.Dot(end, forward),
                       halfLength + street.HalfWidth + 1f, ref enter, ref exit) &&
                   ClipStationStreetAxis(Vector2.Dot(start, side), Vector2.Dot(end, side),
                       halfWidth + street.HalfWidth + 1f, ref enter, ref exit);
        }

        private static bool ClipStationStreetAxis(float start, float end, float extent, ref float enter, ref float exit)
        {
            var direction = end - start;
            if (Mathf.Abs(direction) < 0.001f)
                return Mathf.Abs(start) <= extent;
            var a = (-extent - start) / direction;
            var b = (extent - start) / direction;
            enter = Mathf.Max(enter, Mathf.Min(a, b));
            exit = Mathf.Min(exit, Mathf.Max(a, b));
            return enter <= exit;
        }
    }
}
