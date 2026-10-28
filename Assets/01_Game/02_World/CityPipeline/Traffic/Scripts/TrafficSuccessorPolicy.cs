using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>One continuation chosen for a lane end, with the connector the car must bridge to reach it.</summary>
    public readonly struct TrafficSuccessorChoice
    {
        public TrafficSuccessorChoice(int laneId, TrafficTurnKind turn, float connectorGapMeters,
            bool usesJunctionJoin)
        {
            LaneId = laneId;
            Turn = turn;
            ConnectorGapMeters = connectorGapMeters;
            UsesJunctionJoin = usesJunctionJoin;
        }

        /// <summary>Chosen lane id, or -1 when there is no continuation at all.</summary>
        public int LaneId { get; }

        public TrafficTurnKind Turn { get; }

        /// <summary>Straight-line gap between the lane end and the chosen lane's first point.</summary>
        public float ConnectorGapMeters { get; }

        /// <summary>
        ///     Always false now: only graph successors are chosen, so a car never shortcuts across a gap
        ///     the builder failed to join. Kept so the serialized motion/telemetry shape is unchanged.
        /// </summary>
        public bool UsesJunctionJoin { get; }

        public bool IsUTurn => Turn == TrafficTurnKind.UTurn;

        public static TrafficSuccessorChoice None => new(-1, TrafficTurnKind.Straight, 0f, false);
    }

    /// <summary>
    ///     Picks one legal continuation from the end of a lane. The graph builder already drops U-turns at
    ///     degree 3+ junctions and now ends every lane exactly on its welded node, so at a junction every
    ///     legal outgoing lane shares that node and has a zero connector gap. This policy therefore only
    ///     chooses among graph successors: no "nearby lane start" shortcut can route a car across a gap
    ///     the builder failed to join. A lane with no joinable successor is a genuine graph defect and is
    ///     reported by the simulation's dead-end recycle counter rather than hidden here.
    /// </summary>
    public static class TrafficSuccessorPolicy
    {
        /// <summary>
        ///     Picks the best joinable continuation for <paramref name="laneId" />. A graph successor is
        ///     preferred while its connector is within <paramref name="maximumConnectorGapMeters" /> and it
        ///     is not a dead end. There is no wider fallback: the junctionJoinRadiusMeters parameter is
        ///     kept for API compatibility with the serialized traffic settings.
        /// </summary>
        public static TrafficSuccessorChoice ChooseNext(
            TrafficLaneGraph graph,
            int laneId,
            int randomValue,
            float maximumConnectorGapMeters,
            float junctionJoinRadiusMeters)
        {
            return ChooseNext(graph, laneId, randomValue, maximumConnectorGapMeters,
                junctionJoinRadiusMeters, null);
        }

        /// <summary>
        ///     As <see cref="ChooseNext(TrafficLaneGraph,int,int,float,float)" />, but lanes in
        ///     <paramref name="avoidLaneIds" /> are skipped while another joinable successor exists. The
        ///     simulation passes the lanes currently holding the player, so a car approaching a junction does
        ///     not join a queue that is trying to drain; when every option is blocked one is still chosen.
        /// </summary>
        public static TrafficSuccessorChoice ChooseNext(
            TrafficLaneGraph graph,
            int laneId,
            int randomValue,
            float maximumConnectorGapMeters,
            float junctionJoinRadiusMeters,
            IReadOnlyList<int> avoidLaneIds)
        {
            if (graph == null || !graph.IsValidLane(laneId)) return TrafficSuccessorChoice.None;

            var successors = graph.GetSuccessors(laneId);
            return ChooseJoinableSuccessor(graph, successors, laneId, randomValue,
                maximumConnectorGapMeters, avoidLaneIds);
        }

        /// <summary>Chosen successor lane id, or -1 when the lane has no continuation.</summary>
        public static int Choose(TrafficLaneGraph graph, int laneId, int randomValue, out TrafficTurnKind turn)
        {
            turn = TrafficTurnKind.Straight;
            if (graph == null || !graph.IsValidLane(laneId)) return -1;

            var successors = graph.GetSuccessors(laneId);
            var index = PickIndex(successors, randomValue);
            if (index < 0) return -1;

            turn = successors[index].Turn;
            return successors[index].LaneId;
        }

        /// <summary>Chosen successor lane id, or -1; the turn kind is discarded.</summary>
        public static int Choose(TrafficLaneGraph graph, int laneId, int randomValue)
        {
            return Choose(graph, laneId, randomValue, out _);
        }

        /// <summary>Chosen successor lane id from a successor list, or -1 when the list is empty.</summary>
        public static int Choose(IReadOnlyList<TrafficLaneSuccessor> successors, int randomValue)
        {
            var index = PickIndex(successors, randomValue);
            return index < 0 ? -1 : successors[index].LaneId;
        }

        /// <summary>
        ///     Straight-line gap between a lane's last point and its successor's first point. Zero means the
        ///     lanes already touch; a positive value is the connector the car has to bridge.
        /// </summary>
        public static float ConnectorGapMeters(TrafficLaneGraph graph, int laneId, int nextLaneId)
        {
            if (graph == null || !graph.IsValidLane(laneId) || !graph.IsValidLane(nextLaneId)) return 0f;

            var fromLane = graph.Lanes[laneId];
            var toLane = graph.Lanes[nextLaneId];
            if (fromLane.Points.Length == 0 || toLane.Points.Length == 0) return 0f;

            var end = fromLane.Points[fromLane.Points.Length - 1];
            var start = toLane.Points[0];
            return Vector3.Distance(end, start);
        }

        /// <summary>
        ///     True when the lane ends at a node a reservation must cover: a welded junction (degree 2 or
        ///     more). A degree-1 dead end has nothing to reserve.
        /// </summary>
        public static bool RequiresJunctionReservation(TrafficLaneGraph graph, int laneId, out int nodeId)
        {
            nodeId = -1;
            if (graph == null || !graph.IsValidLane(laneId)) return false;

            var lane = graph.Lanes[laneId];
            if (lane.EndNodeId < 0 || lane.EndNodeId >= graph.NodeCount) return false;
            if (graph.Nodes[lane.EndNodeId].Degree < 2) return false;

            nodeId = lane.EndNodeId;
            return true;
        }

        /// <summary>
        ///     Picks a graph successor whose connector is within the straight-continuation limit. Ranked so a
        ///     live through lane always beats a dead end and a U-turn is the last resort:
        ///     0 = non-U-turn with continuation, 1 = non-U-turn dead end, 2 = U-turn with continuation,
        ///     3 = U-turn dead end.
        /// </summary>
        private static TrafficSuccessorChoice ChooseJoinableSuccessor(
            TrafficLaneGraph graph,
            IReadOnlyList<TrafficLaneSuccessor> successors,
            int laneId,
            int randomValue,
            float maximumConnectorGapMeters,
            IReadOnlyList<int> avoidLaneIds)
        {
            if (successors == null || successors.Count == 0) return TrafficSuccessorChoice.None;

            var avoidBlocked = HasUnblockedJoinable(graph, successors, laneId, maximumConnectorGapMeters,
                avoidLaneIds);
            for (var rank = 0; rank < 4; rank++)
            {
                var count = 0;
                for (var i = 0; i < successors.Count; i++)
                {
                    var successor = successors[i];
                    if (!IsCandidate(graph, laneId, successor, maximumConnectorGapMeters, avoidBlocked,
                            avoidLaneIds))
                        continue;
                    if (RankSuccessor(graph, successor) != rank) continue;
                    count++;
                }

                if (count == 0) continue;

                var pick = Mod(randomValue, count);
                for (var i = 0; i < successors.Count; i++)
                {
                    var successor = successors[i];
                    if (!IsCandidate(graph, laneId, successor, maximumConnectorGapMeters, avoidBlocked,
                            avoidLaneIds))
                        continue;
                    if (RankSuccessor(graph, successor) != rank) continue;
                    if (pick-- > 0) continue;
                    return new TrafficSuccessorChoice(successor.LaneId, successor.Turn,
                        ConnectorGapMeters(graph, laneId, successor.LaneId), false);
                }
            }

            return TrafficSuccessorChoice.None;
        }

        private static bool HasUnblockedJoinable(TrafficLaneGraph graph,
            IReadOnlyList<TrafficLaneSuccessor> successors, int laneId, float maximumConnectorGapMeters,
            IReadOnlyList<int> avoidLaneIds)
        {
            if (avoidLaneIds == null || avoidLaneIds.Count == 0) return false;
            for (var i = 0; i < successors.Count; i++)
            {
                if (IsBlockedLane(successors[i].LaneId, avoidLaneIds)) continue;
                if (IsJoinable(graph, laneId, successors[i].LaneId, maximumConnectorGapMeters)) return true;
            }

            return false;
        }

        private static bool IsCandidate(TrafficLaneGraph graph, int laneId, in TrafficLaneSuccessor successor,
            float maximumConnectorGapMeters, bool avoidBlocked, IReadOnlyList<int> avoidLaneIds)
        {
            if (avoidBlocked && IsBlockedLane(successor.LaneId, avoidLaneIds)) return false;
            return IsJoinable(graph, laneId, successor.LaneId, maximumConnectorGapMeters);
        }

        private static bool IsBlockedLane(int laneId, IReadOnlyList<int> avoidLaneIds)
        {
            if (avoidLaneIds == null) return false;
            for (var i = 0; i < avoidLaneIds.Count; i++)
            {
                if (avoidLaneIds[i] == laneId) return true;
            }

            return false;
        }

        private static bool IsJoinable(TrafficLaneGraph graph, int laneId, int nextLaneId,
            float maximumConnectorGapMeters)
        {
            if (!graph.IsValidLane(nextLaneId)) return false;
            return ConnectorGapMeters(graph, laneId, nextLaneId) <= Mathf.Max(0f, maximumConnectorGapMeters);
        }

        private static int RankSuccessor(TrafficLaneGraph graph, in TrafficLaneSuccessor successor)
        {
            var deadEnd = IsDeadEnd(graph, successor.LaneId);
            if (successor.Turn == TrafficTurnKind.UTurn) return deadEnd ? 3 : 2;
            return deadEnd ? 1 : 0;
        }

        /// <summary>
        ///     True when the lane has nowhere useful to go: no successor at all, or it ends at a welded
        ///     degree-1 dead end. Such a lane is only selected when every alternative is one too.
        /// </summary>
        public static bool IsDeadEnd(TrafficLaneGraph graph, int laneId)
        {
            if (graph == null || !graph.IsValidLane(laneId)) return true;
            if (graph.GetSuccessors(laneId).Count == 0) return true;

            var lane = graph.Lanes[laneId];
            if (lane.EndNodeId < 0 || lane.EndNodeId >= graph.NodeCount) return false;
            return graph.Nodes[lane.EndNodeId].IsDeadEnd;
        }

        /// <summary>
        ///     Index into <paramref name="successors" />, skipping U-turns while a non-U-turn exists.
        ///     Negative when there is nothing legal to pick.
        /// </summary>
        private static int PickIndex(IReadOnlyList<TrafficLaneSuccessor> successors, int randomValue)
        {
            if (successors == null || successors.Count == 0) return -1;

            var anyNonUTurn = false;
            var candidateCount = 0;
            for (var i = 0; i < successors.Count; i++)
            {
                if (successors[i].Turn == TrafficTurnKind.UTurn) continue;
                anyNonUTurn = true;
                candidateCount++;
            }

            if (!anyNonUTurn) candidateCount = successors.Count;
            if (candidateCount == 0) return -1;

            // Deterministic pick: the caller owns the randomness (one integer per car), so a test can
            // reproduce any choice and the per-frame path allocates nothing.
            var pick = Mod(randomValue, candidateCount);
            for (var i = 0; i < successors.Count; i++)
            {
                if (anyNonUTurn && successors[i].Turn == TrafficTurnKind.UTurn) continue;
                if (pick-- > 0) continue;
                return i;
            }

            return -1;
        }

        /// <summary>Non-negative remainder, so a negative seed still yields a valid index.</summary>
        private static int Mod(int value, int modulus)
        {
            if (modulus <= 1) return 0;
            var remainder = value % modulus;
            return remainder < 0 ? remainder + modulus : remainder;
        }
    }
}
