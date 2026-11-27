using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder.State
{
    // Older regional layouts omit rail services. New saves must reference valid road approaches.
    public static partial class WorldStateValidator
    {
        private static void ValidateRegionalRailServices(RegionalLayoutState layout, WorldValidationReport report)
        {
            if (layout.railServices is not { Count: > 0 })
                return;
            var roads = new Dictionary<int, RoadPolyline>();
            foreach (var road in layout.roads)
                if (!road.isDirtTrack)
                    roads.TryAdd(road.id, road);
            var seen = new HashSet<(ulong, ulong)>();
            var stations = new Dictionary<ulong, (int Road, Vector2 Frontage, Vector2 Platform, Vector2 Track)>();
            foreach (var line in layout.railServices)
            {
                if (ValidRegionalRailLine(line, roads, seen, stations))
                    continue;
                Add(report, GeometryInvalid, default, "$.regionalLayout.railServices", "Invalid regional rail service or station approach.");
                return;
            }
        }

        private static bool ValidRegionalRailLine(RegionalLayoutRailService line, Dictionary<int, RoadPolyline> roads,
            HashSet<(ulong, ulong)> seen,
            Dictionary<ulong, (int Road, Vector2 Frontage, Vector2 Platform, Vector2 Track)> stations)
        {
            if (line == null || !TryRegionalStation(line.fromStation, out var from) ||
                !TryRegionalStation(line.toStation, out var to) || from == to ||
                !seen.Add(from < to ? (from, to) : (to, from)) || !ValidRailPath(line.track, 100f, 25000f))
                return false;
            return ValidRailStation(from, line.fromRoad, line.fromWalk, line.track[0], roads, stations) &&
                ValidRailStation(to, line.toRoad, line.toWalk, line.track[^1], roads, stations) &&
                ValidPhysicalRail(line);
        }

        private static bool ValidPhysicalRail(RegionalLayoutRailService line)
        {
            if (line.physicalTrack == null)
                return line.fromApproach == null && line.toApproach == null && line.trackGround == null && line.overpassEnds == null;
            if (line.physicalTrack.Length != line.track.Length || !ValidRailGround(line.trackGround, line.track.Length) ||
                !ValidRailApproach(line.fromApproach, line.fromAxis, line.fromWalk, line.physicalTrack[0]) ||
                !ValidRailApproach(line.toApproach, line.toAxis, line.toWalk, line.physicalTrack[^1]) ||
                !ValidRailOverpasses(line.overpassEnds, line.track))
                return false;
            for (var i = 0; i < line.track.Length; i++)
            {
                var point = line.physicalTrack[i];
                if (!IsFinite(point.y) || !IsFinite(point.x) || !IsFinite(point.z) ||
                    (RegionalTrainLayout.XZ(point) - line.track[i]).sqrMagnitude > 0.0001f)
                    return false;
            }
            return true;
        }

        private static bool ValidRailOverpasses(Vector2[] ends, Vector2[] track)
        {
            if (ends == null)
                return true;
            if (ends.Length > 32 || ends.Length % 2 != 0)
                return false;
            for (var i = 0; i < ends.Length; i += 2)
            {
                if (!ValidRailPoint(ends[i]) || !ValidRailPoint(ends[i + 1]) ||
                    Vector2.Distance(ends[i], ends[i + 1]) is < 8f or > 60f ||
                    System.Array.IndexOf(track, ends[i]) < 0 || System.Array.IndexOf(track, ends[i + 1]) < 0)
                    return false;
            }
            return true;
        }

        private static bool ValidRailPoint(Vector2 point) => IsFinite(point.x) && IsFinite(point.y);

        private static bool ValidRailGround(float[] ground, int count)
        {
            if (ground == null)
                return true;
            if (ground.Length != count)
                return false;
            foreach (var height in ground)
                if (!IsFinite(height))
                    return false;
            return true;
        }

        private static bool ValidRailApproach(Vector3[] approach, Vector2 axis, Vector2[] walk, Vector3 track)
        {
            if (approach is not { Length: >= 2 and <= 128 } || !IsFinite(axis.x) || !IsFinite(axis.y) ||
                axis.sqrMagnitude < 0.95f || axis.sqrMagnitude > 1.05f)
                return false;
            foreach (var point in approach)
                if (!IsFinite(point.x) || !IsFinite(point.y) || !IsFinite(point.z))
                    return false;
            return (RegionalTrainLayout.XZ(approach[0]) - walk[0]).sqrMagnitude < 0.02f &&
                (RegionalTrainLayout.XZ(approach[^1]) - walk[^1]).sqrMagnitude < 0.02f &&
                Mathf.Abs(approach[^1].y - RegionalTrainLayout.WorldRailDeckY(track)) < 0.02f;
        }

        private static bool TryRegionalStation(string id, out ulong value) =>
            ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value != 0;

        private static bool ValidRailStation(ulong id, int roadId, Vector2[] walk, Vector2 track,
            Dictionary<int, RoadPolyline> roads,
            Dictionary<ulong, (int Road, Vector2 Frontage, Vector2 Platform, Vector2 Track)> stations)
        {
            if (!ValidRailPath(walk, 2f, 100f) || !roads.TryGetValue(roadId, out var road) ||
                !IsRailFrontage(road, walk[0]) || (walk[^1] - track).sqrMagnitude > 30f * 30f)
                return false;
            if (!stations.TryGetValue(id, out var existing))
            {
                stations.Add(id, (roadId, walk[0], walk[^1], track));
                return true;
            }
            return existing.Road == roadId && (existing.Frontage - walk[0]).sqrMagnitude < 0.25f &&
                (existing.Platform - walk[^1]).sqrMagnitude < 0.25f && (existing.Track - track).sqrMagnitude < 1f;
        }

        private static bool IsRailFrontage(RoadPolyline road, Vector2 point)
        {
            for (var i = 1; i < road.pointsXZ.Count; i++)
            {
                var start = road.pointsXZ[i - 1];
                var run = road.pointsXZ[i] - start;
                if (run.sqrMagnitude < 0.0001f)
                    continue;
                var t = Mathf.Clamp01(Vector2.Dot(point - start, run) / run.sqrMagnitude);
                if ((point - start - run * t).sqrMagnitude <= 0.25f)
                    return true;
            }
            return false;
        }

        private static bool ValidRailPath(Vector2[] points, float minimumMeters, float maximumMeters)
        {
            if (points is not { Length: >= 2 and <= 16384 } || !ValidRegionalPoints(points))
                return false;
            var length = 0f;
            for (var i = 1; i < points.Length; i++)
                length += Vector2.Distance(points[i - 1], points[i]);
            return IsFinite(length) && length >= minimumMeters && length <= maximumMeters;
        }
    }
}
