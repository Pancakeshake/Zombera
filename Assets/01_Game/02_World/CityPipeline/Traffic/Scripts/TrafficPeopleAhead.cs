using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>One person the traffic sees this tick: current horizontal position and velocity (m/s).</summary>
    public readonly struct TrafficPerson
    {
        public TrafficPerson(Vector3 position, Vector3 velocity)
        {
            Position = new Vector3(position.x, 0f, position.z);
            Velocity = new Vector3(velocity.x, 0f, velocity.z);
        }

        public Vector3 Position { get; }
        public Vector3 Velocity { get; }
    }

    /// <summary>
    ///     Pure "is somebody on my route" search. Unlike the old straight box it walks the lane the car is
    ///     on and then the successor it has already chosen, so a person just around a corner is in the
    ///     corridor; the lateral test is against that route, not the car's tangent. A person also counts when
    ///     their position a short time ahead lands in the corridor, so a car slows before somebody steps out.
    /// </summary>
    /// <remarks>
    ///     Allocation-free: the caller supplies the list, every walk is over the graph's arrays, and the
    ///     segment walk is bounded by <see cref="MaxRouteSegments" /> so 40 cars x 40 people stays cheap. A
    ///     straight-line squared-distance prefilter runs before any route projection.
    /// </remarks>
    public static class TrafficPeopleAhead
    {
        /// <summary>Upper bound on lane segments examined for one person; keeps the worst case bounded.</summary>
        public const int MaxRouteSegments = 96;

        private const float MinimumSegmentLengthSquared = 0.000001f;

        /// <summary>
        ///     Nearest person on the route within <paramref name="aheadMeters" /> and
        ///     <paramref name="halfWidthMeters" /> of the route. Returns false for an empty list, a disabled
        ///     corridor (zero half width) or nobody in the corridor.
        /// </summary>
        public static bool TryFindNearest(TrafficLaneGraph graph, in TrafficCarKinematics car,
            IReadOnlyList<TrafficPerson> people, float aheadMeters, float halfWidthMeters,
            float predictionSeconds, out float gapMeters, out Vector3 personPosition)
        {
            gapMeters = float.PositiveInfinity;
            personPosition = default;
            if (people == null || people.Count == 0) return false;
            if (graph == null || !graph.IsValidLane(car.LaneId)) return false;

            var scan = Mathf.Max(0f, aheadMeters);
            var halfWidth = Mathf.Max(0f, halfWidthMeters);
            if (scan <= 0f || halfWidth <= 0f) return false;

            var lane = graph.Lanes[car.LaneId];
            var carPosition = lane.SamplePosition(car.DistanceAlong);
            var halfWidthSquared = halfWidth * halfWidth;
            var prediction = Mathf.Max(0f, predictionSeconds);
            var best = float.PositiveInfinity;
            var bestPosition = default(Vector3);

            for (var i = 0; i < people.Count; i++)
            {
                ConsiderPerson(graph, car, people[i], carPosition, scan, prediction, halfWidthSquared,
                    ref best, ref bestPosition);
            }

            if (float.IsPositiveInfinity(best)) return false;
            gapMeters = best;
            personPosition = bestPosition;
            return true;
        }

        /// <summary>Single-stationary-person overload for the player, without allocating a list per tick.</summary>
        public static bool TryFindNearest(TrafficLaneGraph graph, in TrafficCarKinematics car,
            Vector3 position, float aheadMeters, float halfWidthMeters, out float gapMeters)
        {
            gapMeters = float.PositiveInfinity;
            if (graph == null || !graph.IsValidLane(car.LaneId)) return false;

            var scan = Mathf.Max(0f, aheadMeters);
            var halfWidth = Mathf.Max(0f, halfWidthMeters);
            if (scan <= 0f || halfWidth <= 0f) return false;

            var carPosition = graph.Lanes[car.LaneId].SamplePosition(car.DistanceAlong);
            if (HorizontalSquared(position, carPosition) > scan * scan) return false;

            return TryRouteGap(graph, car, position, scan, halfWidth * halfWidth, out gapMeters);
        }

        /// <summary>Squared-distance prefilter, then the current and predicted positions against the route.</summary>
        private static void ConsiderPerson(TrafficLaneGraph graph, in TrafficCarKinematics car,
            in TrafficPerson person, Vector3 carPosition, float scan, float prediction,
            float halfWidthSquared, ref float best, ref Vector3 bestPosition)
        {
            var velocity = person.Velocity;
            var reach = scan + velocity.magnitude * prediction;
            if (HorizontalSquared(person.Position, carPosition) > reach * reach) return;
            if (TryRouteGap(graph, car, person.Position, scan, halfWidthSquared, out var gap) && gap < best)
            {
                best = gap;
                bestPosition = person.Position;
            }

            if (prediction <= 0f) return;

            var predicted = person.Position + velocity * prediction;
            if (TryRouteGap(graph, car, predicted, scan, halfWidthSquared, out gap) && gap < best)
            {
                best = gap;
                bestPosition = person.Position;
            }
        }

        /// <summary>Distance from the car along its route to <paramref name="point" /> when inside the corridor.</summary>
        private static bool TryRouteGap(TrafficLaneGraph graph, in TrafficCarKinematics car, Vector3 point,
            float maxAhead, float halfWidthSquared, out float gapMeters)
        {
            gapMeters = float.PositiveInfinity;
            var lane = graph.Lanes[car.LaneId];
            var fromDistance = Mathf.Clamp(car.DistanceAlong, 0f, lane.Length);
            var segments = 0;

            var best = ProjectLane(lane, fromDistance, point, maxAhead, halfWidthSquared, 0f, ref segments);
            if (best < gapMeters) gapMeters = best;

            var remaining = lane.Length - fromDistance;
            if (remaining > maxAhead) return !float.IsPositiveInfinity(gapMeters);
            if (!graph.IsValidLane(car.NextLaneId)) return !float.IsPositiveInfinity(gapMeters);

            var next = graph.Lanes[car.NextLaneId];
            var connector = TrafficSuccessorPolicy.ConnectorGapMeters(graph, car.LaneId, car.NextLaneId);
            var baseArc = remaining;

            if (connector > 0.0001f)
            {
                if (segments < MaxRouteSegments && baseArc + connector <= maxAhead + 0.0001f)
                {
                    segments++;
                    var end = lane.SamplePosition(lane.Length);
                    var start = next.SamplePosition(0f);
                    var lateralSquared = DistancePointSegmentSquared(point, end, start, out var t);
                    var along = baseArc + connector * t;
                    if (lateralSquared <= halfWidthSquared && along <= maxAhead && along < gapMeters)
                        gapMeters = along;
                }

                baseArc += connector;
            }

            if (baseArc >= maxAhead) return !float.IsPositiveInfinity(gapMeters);
            best = ProjectLane(next, 0f, point, maxAhead, halfWidthSquared, baseArc, ref segments);
            if (best < gapMeters) gapMeters = best;
            return !float.IsPositiveInfinity(gapMeters);
        }

        /// <summary>
        ///     Earliest arc distance at which <paramref name="point" /> lies in the corridor of one lane,
        ///     starting at <paramref name="fromDistance" />. <paramref name="baseArc" /> is the route arc
        ///     already consumed before this lane.
        /// </summary>
        private static float ProjectLane(TrafficLane lane, float fromDistance, Vector3 point, float maxAhead,
            float halfWidthSquared, float baseArc, ref int segments)
        {
            var best = float.PositiveInfinity;
            var points = lane.Points;
            var cumulative = lane.CumulativeDistances;
            var travelled = 0f;

            for (var i = 0; i + 1 < points.Length && segments < MaxRouteSegments; i++)
            {
                var segmentEnd = cumulative[i + 1];
                if (segmentEnd <= fromDistance) continue;

                var a = SegmentStart(points[i], points[i + 1], cumulative[i], segmentEnd, fromDistance);
                var segmentLength = EvaluateSegment(point, a, points[i + 1], halfWidthSquared, maxAhead,
                    baseArc + travelled, ref best);
                if (segmentLength <= 0f) continue;

                segments++;
                travelled += segmentLength;
                if (baseArc + travelled > maxAhead) break;
            }

            return best;
        }

        /// <summary>Start point of the part of a segment still ahead of the car.</summary>
        private static Vector3 SegmentStart(Vector3 a, Vector3 b, float segmentStart, float segmentEnd,
            float fromDistance)
        {
            if (segmentStart >= fromDistance) return a;

            var length = segmentEnd - segmentStart;
            var t = length > 0.0001f ? (fromDistance - segmentStart) / length : 0f;
            return Vector3.Lerp(a, b, Mathf.Clamp01(t));
        }

        /// <summary>Projects one route segment and returns its horizontal length (0 for a degenerate one).</summary>
        private static float EvaluateSegment(Vector3 point, Vector3 a, Vector3 b, float halfWidthSquared,
            float maxAhead, float alongBase, ref float best)
        {
            var distanceX = b.x - a.x;
            var distanceZ = b.z - a.z;
            var lengthSquared = distanceX * distanceX + distanceZ * distanceZ;
            if (lengthSquared < MinimumSegmentLengthSquared) return 0f;

            var length = Mathf.Sqrt(lengthSquared);
            var lateralSquared = DistancePointSegmentSquared(point, a, b, out var fraction);
            var along = alongBase + length * fraction;
            if (lateralSquared <= halfWidthSquared && along <= maxAhead && along < best) best = along;
            return length;
        }

        private static float DistancePointSegmentSquared(Vector3 point, Vector3 a, Vector3 b, out float fraction)
        {
            var abX = b.x - a.x;
            var abZ = b.z - a.z;
            var apX = point.x - a.x;
            var apZ = point.z - a.z;
            var lengthSquared = abX * abX + abZ * abZ;
            if (lengthSquared < MinimumSegmentLengthSquared)
            {
                fraction = 0f;
                return apX * apX + apZ * apZ;
            }

            fraction = Mathf.Clamp01((apX * abX + apZ * abZ) / lengthSquared);
            var dx = apX - abX * fraction;
            var dz = apZ - abZ * fraction;
            return dx * dx + dz * dz;
        }

        private static float HorizontalSquared(Vector3 a, Vector3 b)
        {
            var dx = a.x - b.x;
            var dz = a.z - b.z;
            return dx * dx + dz * dz;
        }
    }
}
