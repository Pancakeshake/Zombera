using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.Traffic
{
    // Turn-successor derivation at welded junction nodes (welding lives in .Welding.cs).
    public static partial class TrafficLaneGraphBuilder
    {
        private readonly struct JunctionArmDirection
        {
            public int RoadIndex { get; }
            public bool AtEnd { get; }
            public Vector3 Outward { get; }

            public JunctionArmDirection(int roadIndex, bool atEnd, Vector3 outward)
            {
                RoadIndex = roadIndex;
                AtEnd = atEnd;
                Outward = outward;
            }
        }

        private static void BuildSuccessors(
            TrafficNode[] nodes,
            List<TrafficLane> lanes,
            IReadOnlyList<RoadPolyline> polylines,
            TrafficLaneGraphSettings settings)
        {
            for (var i = 0; i < nodes.Length; i++)
            {
                var node = nodes[i];
                if (node.LaneEnds.Count == 0 || node.LaneStarts.Count == 0) continue;

                var arms = ResolveJunctionArms(node, polylines, settings);
                for (var e = 0; e < node.LaneEnds.Count; e++)
                {
                    BuildLaneSuccessors(node, node.LaneEnds[e], lanes, arms, settings);
                }
            }
        }

        private static void BuildLaneSuccessors(
            TrafficNode node,
            int endLaneId,
            List<TrafficLane> lanes,
            JunctionArmDirection[] arms,
            TrafficLaneGraphSettings settings)
        {
            var candidates = new List<TrafficLaneSuccessor>(node.LaneStarts.Count);
            CollectCandidates(node, lanes[endLaneId], lanes, arms, settings, candidates);
            if (candidates.Count == 0)
                AddFallbackCandidate(node, lanes[endLaneId], lanes, arms, settings, candidates);

            lanes[endLaneId].SetSuccessors(candidates.ToArray());
        }

        private static void CollectCandidates(
            TrafficNode node,
            TrafficLane incoming,
            List<TrafficLane> lanes,
            JunctionArmDirection[] arms,
            TrafficLaneGraphSettings settings,
            List<TrafficLaneSuccessor> candidates)
        {
            var incomingDirection = incoming.SampleTangent(incoming.Length);
            for (var i = 0; i < node.LaneStarts.Count; i++)
            {
                var outgoing = lanes[node.LaneStarts[i]];
                if (outgoing.Id == incoming.Id) continue;
                if (IsSameRoadUTurn(incoming, outgoing, node.Degree)) continue;

                var outgoingDirection = ResolveOutgoingDirection(outgoing, arms);
                var angle = SignedTurnAngle(incomingDirection, outgoingDirection);

                // No U-turn except at a dead end: at a junction of degree 3+ a near-reversal is dropped.
                if (node.Degree >= 3 && Mathf.Abs(angle) >= settings.UTurnAngleDegrees) continue;
                candidates.Add(new TrafficLaneSuccessor(outgoing.Id, ClassifyTurn(angle, settings), angle));
            }
        }

        private static void AddFallbackCandidate(
            TrafficNode node,
            TrafficLane incoming,
            List<TrafficLane> lanes,
            JunctionArmDirection[] arms,
            TrafficLaneGraphSettings settings,
            List<TrafficLaneSuccessor> candidates)
        {
            var incomingDirection = incoming.SampleTangent(incoming.Length);
            var bestLaneId = -1;
            var bestAngle = 0f;
            var bestAbsAngle = float.MaxValue;

            for (var i = 0; i < node.LaneStarts.Count; i++)
            {
                var outgoing = lanes[node.LaneStarts[i]];
                if (outgoing.Id == incoming.Id) continue;

                var outgoingDirection = ResolveOutgoingDirection(outgoing, arms);
                var angle = SignedTurnAngle(incomingDirection, outgoingDirection);
                // The empty-candidate fallback must obey the same junction rule: at degree 3+ a
                // near-reversal is never a legal successor. If none is left the lane gets none.
                if (IsForbiddenFallback(incoming, outgoing, node.Degree, angle, settings)) continue;
                var absAngle = Mathf.Abs(angle);
                if (absAngle >= bestAbsAngle) continue;
                bestAbsAngle = absAngle;
                bestAngle = angle;
                bestLaneId = outgoing.Id;
            }

            if (bestLaneId < 0) return;
            candidates.Add(new TrafficLaneSuccessor(bestLaneId, ClassifyTurn(bestAngle, settings), bestAngle));
        }

        private static bool IsForbiddenFallback(
            TrafficLane incoming,
            TrafficLane outgoing,
            int nodeDegree,
            float angle,
            TrafficLaneGraphSettings settings)
        {
            // Degree 1 (dead end) and degree 2 keep their U-turn; only a junction of degree 3+ forbids it.
            if (nodeDegree < 3) return false;
            return IsSameRoadUTurn(incoming, outgoing, nodeDegree)
                   || Mathf.Abs(angle) >= settings.UTurnAngleDegrees;
        }

        private static bool IsSameRoadUTurn(TrafficLane incoming, TrafficLane outgoing, int nodeDegree)
        {
            return nodeDegree > 1
                   && outgoing.RoadIndex == incoming.RoadIndex
                   && outgoing.Direction != incoming.Direction;
        }

        private static Vector3 ResolveOutgoingDirection(TrafficLane lane, JunctionArmDirection[] arms)
        {
            var tangent = lane.SampleTangent(0f);
            if (arms == null) return tangent;

            var atEnd = lane.Direction == TrafficLane.ReverseDirection;
            for (var i = 0; i < arms.Length; i++)
            {
                if (arms[i].RoadIndex != lane.RoadIndex || arms[i].AtEnd != atEnd) continue;
                // Guard against a mis-attributed arm: only accept it if it broadly agrees with the lane.
                return Vector3.Dot(arms[i].Outward, tangent) > 0.5f ? arms[i].Outward : tangent;
            }

            return tangent;
        }

        private static float SignedTurnAngle(Vector3 incomingDirection, Vector3 outgoingDirection)
        {
            var cross = Vector3.Cross(incomingDirection, outgoingDirection);
            return Mathf.Atan2(cross.y, Vector3.Dot(incomingDirection, outgoingDirection)) * Mathf.Rad2Deg;
        }

        private static TrafficTurnKind ClassifyTurn(float angleDegrees, TrafficLaneGraphSettings settings)
        {
            var absAngle = Mathf.Abs(angleDegrees);
            if (absAngle <= settings.StraightAngleDegrees) return TrafficTurnKind.Straight;
            if (absAngle >= settings.UTurnAngleDegrees) return TrafficTurnKind.UTurn;
            return angleDegrees > 0f ? TrafficTurnKind.Right : TrafficTurnKind.Left;
        }

        /// <summary>
        ///     Uses <see cref="JunctionApproachUtility.TryGetArms" /> when the caller supplied junction
        ///     records; returns null so the caller falls back to welded-node incident tangents.
        /// </summary>
        private static JunctionArmDirection[] ResolveJunctionArms(
            TrafficNode node,
            IReadOnlyList<RoadPolyline> polylines,
            TrafficLaneGraphSettings settings)
        {
            var records = settings.JunctionRecords;
            if (records == null || records.Count == 0 || polylines == null) return null;

            var recordIndex = FindNearestJunction(records, node.Position, settings.JunctionMatchRadiusMeters);
            if (recordIndex < 0) return null;
            if (!JunctionApproachUtility.TryGetArms(
                    records[recordIndex],
                    polylines,
                    null,
                    out var approaches,
                    out var junctions))
                return null;

            if (approaches == null || junctions == null || approaches.Length != junctions.Length) return null;

            var arms = new List<JunctionArmDirection>(junctions.Length);
            var keys = new HashSet<long>();
            for (var i = 0; i < junctions.Length; i++)
            {
                if (!junctions[i].IsValid) continue;
                // TryGetArms attributes an arm by nearest endpoint. When several arms collapse onto one
                // (road, endpoint) pair the attribution is ambiguous, so fall back to lane tangents.
                var key = ((long)junctions[i].RoadIndex << 1) | (junctions[i].AtEnd ? 1L : 0L);
                if (!keys.Add(key)) return null;

                // ApproachDir points INTO the junction; the lane leaving along that arm travels outward.
                var approach = approaches[i].ApproachDir;
                arms.Add(new JunctionArmDirection(
                    junctions[i].RoadIndex,
                    junctions[i].AtEnd,
                    new Vector3(-approach.x, 0f, -approach.y)));
            }

            return arms.Count > 0 ? arms.ToArray() : null;
        }

        private static int FindNearestJunction(
            IReadOnlyList<JunctionRecord> records,
            Vector3 position,
            float radiusMeters)
        {
            var radius = Mathf.Max(0.01f, radiusMeters);
            var bestSq = radius * radius;
            var bestIndex = -1;
            for (var i = 0; i < records.Count; i++)
            {
                var recordPosition = records[i].PositionXZ;
                var dx = recordPosition.x - position.x;
                var dz = recordPosition.y - position.z;
                var distanceSq = dx * dx + dz * dz;
                if (distanceSq > bestSq) continue;
                bestSq = distanceSq;
                bestIndex = i;
            }

            return bestIndex;
        }
    }
}
