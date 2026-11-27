using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // CityLotFlow partial: late passes leave open ends; join a 1-40 m gap when the link misses lots and water, then trim lotless stubs (P9 R76a/R76c).
    public static partial class CityLotFlow
    {
        private const float LateNearMissMinMeters = 1f;
        private const float LateNearMissMaxMeters = 40f;
        private const float LateNearMissTurnDegrees = 95f; // a side join is a plain corner; roadZigzag starts at 100
        private const float LateNearMissLineDegrees = 45f;
        private const float LateTrimMinMeters = 4f;
        private const float LateTrimMaxStubMeters = 100f;
        private const float LateTrimLotMeters = 10f;
        private const float LateTrimJunctionMeters = 4f; // the checks' join reach
        /// <summary>Stub ends trimmed by the last <see cref="JoinLateNearMissEnds" /> call, for logging.</summary>
        public static int LateNearMissTrimmed;
        /// <summary>Open ends still 4-40 m from another road after the last call, for logging.</summary>
        public static int LateNearMissLeft;

        private static int CountLateNearMissEnds(List<RoadPolyline> roads)
        {
            var left = 0;
            foreach (var road in roads)
            {
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;
                left += LateNearMissEnd(roads, road, road.pointsXZ[0]) + LateNearMissEnd(roads, road, road.pointsXZ[^1]);
            }
            return left;
        }

        private static int LateNearMissEnd(List<RoadPolyline> roads, RoadPolyline road, Vector2 end) =>
            IsOpenLateEnd(roads, road, end) && TryLateNearestFoot(roads, road, end, out var foot, out _, out _) &&
            Vector2.Distance(end, foot) > LateTrimMinMeters ? 1 : 0;
        /// <summary>Link rejects of the last call: length, turn, line angle, lot, wet, crossing.</summary>
        public static readonly int[] LateNearMissRejects = new int[6];

        private static bool LateReject(int reason)
        {
            LateNearMissRejects[reason]++;
            return false;
        }
        /// <summary>Joins open town street ends 1-40 m from another road; returns the number joined.</summary>
        public static int JoinLateNearMissEnds(List<RoadPolyline> roads, List<Vector2[]> lotOutlines,
            Func<Vector2, bool> wet, List<CityGroundLot> lots = null)
        {
            LateNearMissTrimmed = 0;
            System.Array.Clear(LateNearMissRejects, 0, LateNearMissRejects.Length);
            if (roads == null || lotOutlines == null || wet == null)
                return 0;
            var snapshot = new List<RoadPolyline>(roads);
            var joined = 0;
            for (var i = 0; i < snapshot.Count; i++)
            {
                var road = snapshot[i];
                if (road == null || LateEndLocked(road))
                    continue;
                if (TryJoinLateEnd(roads, road, true, lotOutlines, wet))
                    joined++;
                if (TryJoinLateEnd(roads, road, false, lotOutlines, wet))
                    joined++;
            }
            TrimLateNearMissStubs(roads, lotOutlines);
            DropLateEndHooks(roads, lotOutlines);
            DropLateDoubledStreets(roads, lots);
            LateNearMissLeft = CountLateNearMissEnds(roads);
            return joined;
        }

        // Arterials are KeptWhole (never trimmed) but may still close a near-miss end.
        private static bool LateEndLocked(RoadPolyline road) =>
            (LotlessProtected(road) && !LateJoinArterial(road)) || road.turnaroundRadiusMeters > 0f;

        private static bool LateJoinArterial(RoadPolyline road) =>
            road.roadClass == RoadClass.Arterial && !road.isOrganicRiverBridge && !road.isRegionalConnector && !road.isDirtTrack;

        // Two dead ends facing each other join in line; the angle test is for side joins only.
        private static bool LateFootAtEnd(RoadPolyline target, Vector2 foot) =>
            Vector2.Distance(foot, target.pointsXZ[0]) < LateNearMissMinMeters ||
            Vector2.Distance(foot, target.pointsXZ[^1]) < LateNearMissMinMeters;

        private static bool TryJoinLateEnd(List<RoadPolyline> roads, RoadPolyline road, bool first,
            List<Vector2[]> lotOutlines, Func<Vector2, bool> wet)
        {
            var points = road.pointsXZ;
            if (points == null || points.Count < 2)
                return false;
            var end = first ? points[0] : points[^1];
            if (!IsOpenLateEnd(roads, road, end))
                return false;
            var inner = first ? points[1] : points[^2];
            var heading = end - inner;
            if (heading.sqrMagnitude < 1e-6f)
                return false;
            heading.Normalize();
            var halfWidth = Mathf.Max(2f, 0.5f * road.widthMeters);
            if (TryLateExtension(roads, road, end, heading, out var foot, out var target, out var segment) &&
                AcceptLateLink(roads, road, end, heading, foot, target, segment, halfWidth, lotOutlines, wet))
            {
                AddEndPoint(road, foot, first);
                return true;
            }
            if ((!TryLateNearestFoot(roads, road, end, out foot, out target, out segment) ||
                 !AcceptLateLink(roads, road, end, heading, foot, target, segment, halfWidth, lotOutlines, wet)) &&
                !TryLateSampledFoot(roads, road, end, heading, halfWidth, lotOutlines, wet, out foot))
                return false;
            AddEndPoint(road, foot, first);
            return true;
        }

        // An end is open when no other road point or segment reaches within 1 m of it.
        private static bool IsOpenLateEnd(List<RoadPolyline> roads, RoadPolyline road, Vector2 end)
        {
            for (var i = 0; i < roads.Count; i++)
            {
                var other = roads[i];
                if (other == road || other?.pointsXZ == null || other.pointsXZ.Count < 2)
                    continue;
                var points = other.pointsXZ;
                for (var p = 1; p < points.Count; p++)
                    if (PointSegmentDistance(end, points[p - 1], points[p]) <= LateNearMissMinMeters)
                        return false;
            }
            return true;
        }

        // The nearest foot can sit behind the end; a point further along a street may still take a side join.
        private static bool TryLateSampledFoot(List<RoadPolyline> roads, RoadPolyline road, Vector2 end, Vector2 heading,
            float halfWidth, List<Vector2[]> lotOutlines, Func<Vector2, bool> wet, out Vector2 foot)
        {
            foot = default;
            var best = LateNearMissMaxMeters;
            foreach (var other in roads)
            {
                if (!LateTarget(other, road) || !BoundsContain(Expanded(RoadBounds(other.pointsXZ), LateNearMissMaxMeters), end))
                    continue;
                for (var p = 1; p < other.pointsXZ.Count; p++)
                    LateSampleSegment(roads, road, end, heading, other, p - 1, halfWidth, lotOutlines, wet, ref foot, ref best);
            }
            return best < LateNearMissMaxMeters;
        }

        private static void LateSampleSegment(List<RoadPolyline> roads, RoadPolyline road, Vector2 end, Vector2 heading, RoadPolyline other,
            int segment, float halfWidth, List<Vector2[]> lotOutlines, Func<Vector2, bool> wet, ref Vector2 foot, ref float best)
        {
            var a = other.pointsXZ[segment];
            var b = other.pointsXZ[segment + 1];
            var steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / 4f));
            for (var s = 0; s <= steps; s++)
            {
                var candidate = Vector2.Lerp(a, b, s / (float)steps);
                var length = Vector2.Distance(end, candidate);
                if (length >= best || Vector2.Angle(heading, candidate - end) > LateNearMissTurnDegrees ||
                    !AcceptLateLink(roads, road, end, heading, candidate, other, segment, halfWidth, lotOutlines, wet))
                    continue;
                best = length;
                foot = candidate;
            }
        }

        private static bool TryLateExtension(List<RoadPolyline> roads, RoadPolyline road, Vector2 end,
            Vector2 heading, out Vector2 foot, out RoadPolyline target, out int segment)
        {
            foot = end;
            target = null;
            segment = -1;
            var reach = end + heading * LateNearMissMaxMeters;
            var best = float.MaxValue;
            for (var i = 0; i < roads.Count; i++)
            {
                var other = roads[i];
                if (!LateTarget(other, road))
                    continue;
                var points = other.pointsXZ;
                for (var p = 1; p < points.Count; p++)
                {
                    if (!CrossesInclusive(end, reach, points[p - 1], points[p], out var hit))
                        continue;
                    var distance = Vector2.Distance(end, hit);
                    if (distance <= LateNearMissMinMeters || distance >= best)
                        continue;
                    best = distance;
                    foot = hit;
                    target = other;
                    segment = p - 1;
                }
            }
            return target != null;
        }

        private static bool TryLateNearestFoot(List<RoadPolyline> roads, RoadPolyline road, Vector2 end,
            out Vector2 foot, out RoadPolyline target, out int segment)
        {
            foot = default;
            var gap = float.MaxValue;
            target = null;
            for (var i = 0; i < roads.Count; i++)
            {
                var other = roads[i];
                if (!LateTarget(other, road) ||
                    !BoundsContain(Expanded(RoadBounds(other.pointsXZ), LateNearMissMaxMeters), end))
                    continue;
                var before = gap;
                ClosestFootOnRoad(other.pointsXZ, end, ref foot, ref gap);
                if (gap < before)
                    target = other;
            }
            segment = target == null ? -1 : NearestLateSegment(target.pointsXZ, end);
            return target != null && segment >= 0 && gap > LateNearMissMinMeters && gap <= LateNearMissMaxMeters;
        }

        private static int NearestLateSegment(List<Vector2> points, Vector2 point)
        {
            var best = -1;
            var gap = float.MaxValue;
            for (var p = 1; p < points.Count; p++)
            {
                var distance = Vector2.Distance(point, ClosestPointOnSegment(point, points[p - 1], points[p]));
                if (distance >= gap)
                    continue;
                gap = distance;
                best = p - 1;
            }
            return best;
        }

        private static bool LateTarget(RoadPolyline other, RoadPolyline road) =>
            other != null && other != road && other.pointsXZ != null && other.pointsXZ.Count >= 2 &&
            other.roadClass != RoadClass.Highway && !other.isOrganicRiverBridge;

        private static bool AcceptLateLink(List<RoadPolyline> roads, RoadPolyline road, Vector2 end, Vector2 heading,
            Vector2 foot, RoadPolyline target, int segment, float halfWidth, List<Vector2[]> lotOutlines,
            Func<Vector2, bool> wet)
        {
            var link = foot - end;
            var length = link.magnitude;
            if (length < LateNearMissMinMeters || length > LateNearMissMaxMeters)
                return LateReject(0);
            if (Vector2.Angle(heading, link) > LateNearMissTurnDegrees)
                return LateReject(1);
            var targetSegment = target.pointsXZ[segment + 1] - target.pointsXZ[segment];
            var angle = Vector2.Angle(link, targetSegment);
            if (Mathf.Min(angle, 180f - angle) < LateNearMissLineDegrees && !LateFootAtEnd(target, foot))
                return LateReject(2);
            if (LateLinkNearLot(end, foot, halfWidth, lotOutlines))
                return LateReject(3);
            if (LateLinkWet(end, foot, wet))
                return LateReject(4);
            return !LateLinkCrossesRoad(roads, road, end, foot) || LateReject(5);
        }

        private static bool LateLinkNearLot(Vector2 end, Vector2 foot, float reach, List<Vector2[]> lotOutlines)
        {
            var samples = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(end, foot) / 2f));
            for (var s = 1; s < samples; s++) // both link ends sit on streets that lots front by design
            {
                var point = Vector2.Lerp(end, foot, s / (float)samples);
                for (var l = 0; l < lotOutlines.Count; l++)
                    if (LatePointNearLot(point, lotOutlines[l], reach))
                        return true;
            }
            return false;
        }

        private static bool LatePointNearLot(Vector2 point, Vector2[] outline, float reach)
        {
            if (outline == null || outline.Length < 3)
                return false;
            if (InsideOutline(point, outline))
                return true;
            for (var i = 0; i < outline.Length; i++)
                if (PointSegmentDistance(point, outline[i], outline[(i + 1) % outline.Length]) <= reach)
                    return true;
            return false;
        }

        private static bool LateLinkWet(Vector2 end, Vector2 foot, Func<Vector2, bool> wet)
        {
            var samples = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(end, foot) / 2f));
            for (var s = 0; s <= samples; s++)
                if (wet(Vector2.Lerp(end, foot, s / (float)samples)))
                    return true;
            return false;
        }

        private static bool LateLinkCrossesRoad(List<RoadPolyline> roads, RoadPolyline road, Vector2 end, Vector2 foot)
        {
            for (var i = 0; i < roads.Count; i++)
            {
                var other = roads[i];
                if (other == road || other?.pointsXZ == null || other.pointsXZ.Count < 2)
                    continue;
                var points = other.pointsXZ;
                for (var p = 1; p < points.Count; p++)
                    if (CrossesInclusive(end, foot, points[p - 1], points[p], out var hit) &&
                        Vector2.Distance(hit, foot) > 0.5f)
                        return true;
            }
            return false;
        }

        private struct LateStubCut
        {
            public int Index;
            public bool Crossing;
            public Vector2 Point;
            public float Y;
        }
        private static void TrimLateNearMissStubs(List<RoadPolyline> roads, List<Vector2[]> lotOutlines)
        {
            var trimmed = 0;
            for (var i = roads.Count - 1; i >= 0; i--)
            {
                var road = roads[i];
                if (road == null || road.turnaroundRadiusMeters > 0f || LotlessProtected(road) || road.isOrganicRiverBridge)
                    continue;
                var firstFound = TryLateStubCut(roads, road, true, lotOutlines, out var first);
                var lastFound = TryLateStubCut(roads, road, false, lotOutlines, out var last);
                if (!firstFound && !lastFound) continue;
                trimmed += (firstFound ? 1 : 0) + (lastFound ? 1 : 0);
                ApplyLateStubCuts(roads, i, road, first, last);
            }
            LateNearMissTrimmed = trimmed;
        }
        private static bool TryLateStubCut(List<RoadPolyline> roads, RoadPolyline road, bool first,
            List<Vector2[]> lotOutlines, out LateStubCut cut)
        {
            cut = new LateStubCut { Index = -1 };
            var points = road.pointsXZ;
            var end = first ? points[0] : points[^1];
            if (!IsOpenLateEnd(roads, road, end) ||
                !TryLateNearestFoot(roads, road, end, out var foot, out _, out _) ||
                Vector2.Distance(end, foot) < LateTrimMinMeters ||
                !FindLateStubJunction(roads, road, first, out var index, out var t, out var junction))
                return false;
            var path = LateStubPath(points, first, index, t, junction);
            if (LatePolylineLength(path) > LateTrimMaxStubMeters || LateStubNearLot(path, lotOutlines))
                return false;
            cut = BuildLateStubCut(road, first, index, t, junction);
            return true;
        }
        // J is the first vertex (or exact crossing) on the walk from the open end towards the other end.
        private static bool FindLateStubJunction(List<RoadPolyline> roads, RoadPolyline road, bool first,
            out int index, out float t, out Vector2 junction)
        {
            var points = road.pointsXZ;
            index = -1;
            t = 0f;
            junction = default;
            var step = first ? 0 : points.Count - 2;
            var end = first ? points.Count - 1 : -1;
            var delta = first ? 1 : -1;
            for (; step != end; step += delta)
            {
                if (TryLateCrossing(roads, road, points[step], points[step + 1], first, out _, out var u))
                {
                    NormalizeLateJunction(points, step, u, out index, out t, out junction);
                    return true;
                }
                var vertex = first ? points[step + 1] : points[step];
                if (!LateVertexNearRoad(roads, road, vertex)) continue;
                index = first ? step + 1 : step;
                junction = vertex;
                return true;
            }
            return false;
        }
        private static void NormalizeLateJunction(List<Vector2> points, int step, float u, out int index,
            out float t, out Vector2 junction)
        {
            index = u <= 0.0001f ? step : u >= 0.9999f ? step + 1 : step; t = u > 0.0001f && u < 0.9999f ? u : 0f;
            junction = t > 0f ? Vector2.Lerp(points[step], points[step + 1], u) : points[index];
        }
        private static bool TryLateCrossing(List<RoadPolyline> roads, RoadPolyline road, Vector2 a, Vector2 b,
            bool fromA, out Vector2 hit, out float t)
        {
            hit = default;
            t = fromA ? float.MaxValue : float.MinValue;
            var found = false;
            var delta = b - a;
            var length = delta.sqrMagnitude;
            for (var i = 0; i < roads.Count; i++)
            {
                var other = roads[i];
                if (!LateTarget(other, road)) continue;
                var points = other.pointsXZ;
                for (var p = 1; p < points.Count; p++)
                {
                    if (!CrossesInclusive(a, b, points[p - 1], points[p], out var point)) continue;
                    var u = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, delta) / length);
                    if (found && (fromA ? u >= t : u <= t)) continue;
                    found = true;
                    t = u;
                    hit = point;
                }
            }
            return found;
        }
        private static bool LateVertexNearRoad(List<RoadPolyline> roads, RoadPolyline road, Vector2 vertex)
        {
            for (var i = 0; i < roads.Count; i++)
            {
                var other = roads[i];
                if (!LateTarget(other, road)) continue;
                var points = other.pointsXZ;
                for (var p = 1; p < points.Count; p++)
                    if (PointSegmentDistance(vertex, points[p - 1], points[p]) <= LateTrimJunctionMeters) return true;
            }
            return false;
        }
        private static List<Vector2> LateStubPath(List<Vector2> points, bool first, int index, float t,
            Vector2 junction)
        {
            var path = new List<Vector2>();
            if (first)
                for (var i = 0; i <= index; i++) path.Add(points[i]);
            else
                for (var i = points.Count - 1; i > index; i--) path.Add(points[i]);
            if (!first || t > 0f) path.Add(junction);
            return path;
        }
        private static float LatePolylineLength(List<Vector2> points)
        {
            var length = 0f;
            for (var i = 1; i < points.Count; i++) length += Vector2.Distance(points[i - 1], points[i]);
            return length;
        }
        private static bool LateStubNearLot(List<Vector2> path, List<Vector2[]> lotOutlines)
        {
            for (var i = 1; i < path.Count; i++)
            {
                var steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(path[i - 1], path[i]) / 2f));
                for (var s = 0; s <= steps; s++)
                {
                    var point = Vector2.Lerp(path[i - 1], path[i], s / (float)steps);
                    for (var l = 0; l < lotOutlines.Count; l++)
                        if (LatePointNearLot(point, lotOutlines[l], LateTrimLotMeters)) return true;
                }
            }
            return false;
        }
        private static LateStubCut BuildLateStubCut(RoadPolyline road, bool first, int index, float t,
            Vector2 junction)
        {
            var profile = road.profileY;
            var y = profile == null || profile.Count != road.pointsXZ.Count ? 0f
                : t > 0f ? Mathf.Lerp(profile[index], profile[index + 1], t) : profile[index];
            return new LateStubCut { Index = first ? index + 1 : index, Crossing = t > 0f, Point = junction, Y = y };
        }
        private static void ApplyLateStubCuts(List<RoadPolyline> roads, int roadIndex, RoadPolyline road,
            LateStubCut first, LateStubCut last)
        {
            var points = road.pointsXZ;
            var profile = road.profileY;
            var aligned = profile != null && profile.Count == points.Count;
            var start = first.Index >= 0 ? first.Index : 0;
            var end = last.Index >= 0 ? last.Index : points.Count - 1;
            if (first.Index >= 0 && last.Index >= 0 && start > end + 1) { roads.RemoveAt(roadIndex); return; }
            var trimmed = new List<Vector2>();
            var trimmedProfile = aligned ? new List<float>() : null;
            if (first.Index >= 0) { trimmed.Add(first.Point); trimmedProfile?.Add(first.Y); }
            for (var i = start; i <= end; i++) { trimmed.Add(points[i]); trimmedProfile?.Add(profile[i]); }
            if (last.Index >= 0 && last.Crossing) { trimmed.Add(last.Point); trimmedProfile?.Add(last.Y); }
            if (trimmed.Count < 2 || LatePolylineLength(trimmed) < 1f) { roads.RemoveAt(roadIndex); return; }
            road.pointsXZ = trimmed;
            road.profileY = trimmedProfile;
        }
    }
}
