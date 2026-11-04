using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Weld-group join pass for <see cref="HighwayCityJoinBuilder" />. A weld group is every highway
    ///     terminal within <see cref="WeldRadiusMeters" /> of another: both ends of one chain stop, or one
    ///     end and the next route segment's start. The group is the unit of the join, because joining only
    ///     one member would tear the weld apart.
    /// </summary>
    /// <remarks>
    ///     SHORT FINAL PIECE. The joined terminal keeps its old vertex as a bend and receives the city
    ///     entry point as a NEW terminal. Only that short piece (the old offset, 1.6-30 m in the realnet
    ///     dumps) is new geometry; the long last segment stays exactly on the line the terrain was carved
    ///     to.
    ///     <para>
    ///         ONE CARRIER PER WELD GROUP. Appending the city point to every member laid two identical
    ///         30 m strips on the same line. Exactly one member - the one whose turn at its bend is
    ///         smallest, ties broken by lowest road id - now carries the final piece. Every other member
    ///         stops at its own old terminal, which stays within <see cref="WeldRadiusMeters" /> of the
    ///         carrier's bend, so the weld survives without a second strip. The choice reads only the
    ///         geometry and the road ids, never the input order.
    ///     </para>
    ///     <para>
    ///         SECOND PASS. After a join the carrier's terminal is on the city line and the non-carriers'
    ///         terminals sit on the carrier's bend, which is now an interior vertex. A non-carrier is
    ///         therefore left alone when its terminal already touches another highway, so re-running the
    ///         pass cannot promote it to a carrier and recreate the stack.
    ///     </para>
    /// </remarks>
    public static partial class HighwayCityJoinBuilder
    {
        private sealed class WeldGroup
        {
            public readonly List<int> EndIndices = new();
        }

        private sealed class JoinTally
        {
            public int Moved;
            public int Welded;
            public int Unjoined;
            public float MaxMeters;
            public float TotalMeters;

            public void RecordMove(int terminals, float distance)
            {
                Moved += terminals;
                TotalMeters += distance;
                if (distance > MaxMeters)
                    MaxMeters = distance;
            }
        }

        private static void ApplyGroups(
            IReadOnlyList<RoadPolyline> roads,
            List<HighwayEnd> ends,
            ref JoinTally tally)
        {
            var groups = BuildWeldGroups(ends);
            for (var g = 0; g < groups.Count; g++)
                ApplyGroup(roads, ends, groups[g], ref tally);
        }

        private static void ApplyGroup(
            IReadOnlyList<RoadPolyline> roads,
            List<HighwayEnd> ends,
            WeldGroup group,
            ref JoinTally tally)
        {
            if (group.EndIndices.Count > 1)
            {
                ApplyWeldGroup(roads, ends, group, ref tally);
                return;
            }

            var first = ends[group.EndIndices[0]];
            if (!TryFindNearestCity(roads, first.Point, out var hit))
                return;

            ApplySingleEnd(roads, first, hit, SnapToNearbyJunction(roads, first, hit.Point), ref tally);
        }

        private static void ApplyWeldGroup(
            IReadOnlyList<RoadPolyline> roads,
            List<HighwayEnd> ends,
            WeldGroup group,
            ref JoinTally tally)
        {
            // The carrier is chosen before the city point, so the piece and the choice both read only
            // geometry and ids - never the order the group was discovered in.
            var carrier = ChooseCarrier(roads, ends, group);
            if (!TryFindNearestCity(roads, carrier.Point, out var hit))
                return;

            if (hit.Distance > WeldGroupJoinMeters)
            {
                tally.Welded += group.EndIndices.Count;
                if (hit.Distance > MaxJoinMeters)
                    tally.Unjoined += group.EndIndices.Count;
                return;
            }

            // Exactly one member carries the final piece. The rest stop on their own old terminal,
            // which is the carrier's bend within WeldRadiusMeters, so the weld survives with one strip.
            // The entry snaps to a T's own vertex when one is close, so the join is that one junction
            // instead of a second T 1.6-4.8 m away whose fill leaves an unpaved band.
            var target = SnapToNearbyJunction(roads, carrier, hit.Point);
            if ((target - hit.Point).sqrMagnitude <= 1e-8f)
                InsertVertex(roads[hit.RoadIndex], hit.SegmentIndex, hit.Point);
            if (AppendTerminal(carrier, target))
                tally.RecordMove(1, Vector2.Distance(carrier.Point, target));
        }

        /// <summary>
        ///     The member with the smallest turn between its incoming direction and the city approach.
        ///     Ties go to the lowest road id (then to the start end), so the carrier never depends on the
        ///     order the roads or the weld neighbours were discovered in.
        /// </summary>
        private static HighwayEnd ChooseCarrier(
            IReadOnlyList<RoadPolyline> roads,
            List<HighwayEnd> ends,
            WeldGroup group)
        {
            var bestIndex = group.EndIndices[0];
            var bestTurn = CarrierTurn(roads, ends[bestIndex]);
            for (var k = 1; k < group.EndIndices.Count; k++)
            {
                var index = group.EndIndices[k];
                var turn = CarrierTurn(roads, ends[index]);
                if (turn < bestTurn - 0.001f || IsTieWinner(ends[index], ends[bestIndex], turn, bestTurn))
                {
                    bestIndex = index;
                    bestTurn = turn;
                }
            }

            return ends[bestIndex];
        }

        /// <summary>
        ///     The turn this member's final piece would make at its own bend. Each member measures to its
        ///     own nearest city point, so the comparison never depends on which member was found first.
        /// </summary>
        private static float CarrierTurn(IReadOnlyList<RoadPolyline> roads, HighwayEnd end)
        {
            if (!TryFindNearestCity(roads, end.Point, out var hit))
                return 0f;
            return TurnAtBend(end, hit.Point);
        }

        private static bool IsTieWinner(HighwayEnd candidate, HighwayEnd current, float turn, float bestTurn)
        {
            if (Mathf.Abs(turn - bestTurn) > 0.001f)
                return false;
            if (candidate.Road.id != current.Road.id)
                return candidate.Road.id < current.Road.id;
            return candidate.IsStart && !current.IsStart;
        }

        /// <summary>The direction change the final piece would make at this member's old terminal.</summary>
        private static float TurnAtBend(HighwayEnd end, Vector2 target)
        {
            var points = end.Road.pointsXZ;
            if (points.Count < 2)
                return 0f;
            var incoming = end.IsStart ? points[0] - points[1] : points[^1] - points[^2];
            var approach = target - end.Point;
            if (incoming.sqrMagnitude < 1e-8f || approach.sqrMagnitude < 1e-8f)
                return 0f;
            return Vector2.Angle(incoming, approach);
        }

        private static void ApplySingleEnd(
            IReadOnlyList<RoadPolyline> roads,
            HighwayEnd end,
            NearestHit hit,
            Vector2 target,
            ref JoinTally tally)
        {
            if (hit.Distance > MaxJoinMeters)
            {
                tally.Unjoined++;
                return;
            }

            if ((end.Point - target).sqrMagnitude <= 1e-8f)
                return;

            // A non-carrier from a previous pass already ends on the carrier's bend. It is welded to
            // another highway, so it must not be promoted to a carrier on a second pass.
            if (TouchesOtherHighway(roads, end))
                return;

            // A snapped target is already a vertex of the junction it belongs to, so there is nothing
            // to insert; the nearest-point case still needs its explicit city vertex.
            if ((target - hit.Point).sqrMagnitude <= 1e-8f)
                InsertVertex(roads[hit.RoadIndex], hit.SegmentIndex, hit.Point);
            if (AppendTerminal(end, target))
                tally.RecordMove(1, Vector2.Distance(end.Point, target));
        }

        /// <summary>
        ///     Snaps a city entry point onto the vertex of an existing T when one is within
        ///     <see cref="JunctionSnapMeters" />. The 1.6-4.8 m offset is what left a second junction whose
        ///     edge the fill did not reach; on the T's own vertex the highway is simply another arm of the
        ///     junction that is already paved. Returns the entry unchanged when no T is close.
        /// </summary>
        private static Vector2 SnapToNearbyJunction(
            IReadOnlyList<RoadPolyline> roads,
            HighwayEnd end,
            Vector2 entry)
        {
            var best = entry;
            var bestDistance = JunctionSnapMeters;
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (road?.pointsXZ == null)
                    continue;
                var points = road.pointsXZ;
                for (var i = 0; i < points.Count; i++)
                {
                    var distance = Vector2.Distance(points[i], entry);
                    if (distance > bestDistance || distance < 1e-3f)
                        continue;
                    if (!IsJunctionVertex(roads, r, points[i]))
                        continue;
                    if (!KeepsJoinAngle(roads, end, points[i]))
                        continue;
                    best = points[i];
                    bestDistance = distance;
                }
            }

            return best;
        }

        /// <summary>
        ///     The join angle must stay at or above 30 degrees after the entry moves, but only against
        ///     the city arms that are on the highway's own side of the junction.
        /// </summary>
        /// <remarks>
        ///     WHY "NEAREST SEGMENT" WAS WRONG. At a T the nearest city segment can be the arm on the
        ///     FAR side, leading on away from the highway. Measuring against it read 3-8.5 degrees and
        ///     rejected every snap, yet the same piece sat at 81.5-87 degrees against the through road -
        ///     the T's stem was being mistaken for the road the entry would turn along. So every city
        ///     arm leaving the target vertex is examined: an arm whose direction continues the highway's
        ///     travel (a positive component along the final piece) leads on past the junction and is
        ///     ignored; only an arm pointing back to the highway's own side is scored. Reject when such
        ///     an arm is within 30 degrees of the final piece, which still refuses a road laid back
        ///     along the highway. The rule is mirrored in the flush measure's (d) check.
        /// </remarks>
        private static bool KeepsJoinAngle(
            IReadOnlyList<RoadPolyline> roads,
            HighwayEnd end,
            Vector2 target)
        {
            var final = target - end.Point;
            if (final.sqrMagnitude < 1e-8f)
                return false;
            final.Normalize();

            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2 || road.roadClass == RoadClass.Highway)
                    continue;

                var points = road.pointsXZ;
                for (var i = 0; i < points.Count; i++)
                {
                    if ((points[i] - target).sqrMagnitude > JoinToleranceMeters * JoinToleranceMeters)
                        continue;
                    if (i > 0 && !CityArmAllows(final, points[i - 1] - points[i]))
                        return false;
                    if (i < points.Count - 1 && !CityArmAllows(final, points[i + 1] - points[i]))
                        return false;
                }
            }

            return true;
        }

        /// <summary>
        ///     True when one city arm leaving the target vertex does not lie along the highway's own
        ///     approach. <paramref name="arm" /> points away from the vertex; an arm with a positive
        ///     component along the final piece leads on past the junction and is not scored.
        /// </summary>
        private static bool CityArmAllows(Vector2 final, Vector2 arm)
        {
            if (arm.sqrMagnitude < 1e-8f)
                return true;
            var direction = arm.normalized;
            if (Vector2.Dot(direction, final) >= -1e-3f)
                return true;

            var dot = Mathf.Abs(Vector2.Dot(direction, final));
            return Mathf.Acos(Mathf.Clamp(dot, 0f, 1f)) * Mathf.Rad2Deg >= 30f - 0.001f;
        }

        private static bool IsJunctionVertex(
            IReadOnlyList<RoadPolyline> roads,
            int roadIndex,
            Vector2 vertex)
        {
            for (var r = 0; r < roads.Count; r++)
            {
                if (r == roadIndex)
                    continue;
                var road = roads[r];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;
                if (Vector2.Distance(road.pointsXZ[0], vertex) <= JoinToleranceMeters ||
                    Vector2.Distance(road.pointsXZ[^1], vertex) <= JoinToleranceMeters)
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     True when this terminal already lies on another highway's polyline (any vertex within the
        ///     weld radius). That is the state left by the first pass for every non-carrier: its terminal
        ///     is on the carrier's bend, an interior vertex, so a second pass leaves it there.
        /// </summary>
        private static bool TouchesOtherHighway(IReadOnlyList<RoadPolyline> roads, HighwayEnd end)
        {
            for (var r = 0; r < roads.Count; r++)
            {
                var other = roads[r];
                if (other == null || other == end.Road || other.roadClass != RoadClass.Highway)
                    continue;
                var points = other.pointsXZ;
                for (var i = 0; i < points.Count; i++)
                    if ((points[i] - end.Point).sqrMagnitude <= WeldRadiusMeters * WeldRadiusMeters)
                        return true;
            }

            return false;
        }

        private static List<WeldGroup> BuildWeldGroups(List<HighwayEnd> ends)
        {
            var groups = new List<WeldGroup>();
            var assigned = new bool[ends.Count];
            for (var i = 0; i < ends.Count; i++)
            {
                if (assigned[i])
                    continue;

                var group = new WeldGroup();
                group.EndIndices.Add(i);
                assigned[i] = true;
                for (var cursor = 0; cursor < group.EndIndices.Count; cursor++)
                    CollectWeldNeighbours(ends, group, assigned, group.EndIndices[cursor]);

                groups.Add(group);
            }

            return groups;
        }

        private static void CollectWeldNeighbours(
            List<HighwayEnd> ends,
            WeldGroup group,
            bool[] assigned,
            int source)
        {
            var point = ends[source].Point;
            for (var i = 0; i < ends.Count; i++)
            {
                if (assigned[i])
                    continue;
                if ((ends[i].Point - point).sqrMagnitude > WeldRadiusMeters * WeldRadiusMeters)
                    continue;

                assigned[i] = true;
                group.EndIndices.Add(i);
            }
        }
    }
}
