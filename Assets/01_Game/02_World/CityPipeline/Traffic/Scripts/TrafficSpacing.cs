using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Distance from one car to another measured along the lane graph, including the look-ahead into the
    ///     follower's next lane. Pure so the 8 m spacing rule can be tested without a scene.
    /// </summary>
    public static class TrafficSpacing
    {
        /// <summary>
        ///     Gap in metres from <paramref name="follower" /> to <paramref name="leader" />, or
        ///     <see cref="float.PositiveInfinity" /> when the leader is behind, on a different lane, or on a
        ///     branch the follower is not taking.
        /// </summary>
        public static float GapAhead(TrafficLaneGraph graph, in TrafficCarKinematics follower,
            in TrafficCarKinematics leader, float maximumConnectorGapMeters)
        {
            if (graph == null
                || !graph.IsValidLane(follower.LaneId)
                || !graph.IsValidLane(leader.LaneId))
                return float.PositiveInfinity;

            if (leader.LaneId == follower.LaneId)
            {
                var gap = leader.DistanceAlong - follower.DistanceAlong;
                return gap >= 0f ? gap : float.PositiveInfinity;
            }

            var nextLaneId = ResolveFollowerNextLane(graph, follower, leader.LaneId);
            if (nextLaneId != leader.LaneId) return float.PositiveInfinity;

            var lane = graph.Lanes[follower.LaneId];
            var room = Mathf.Max(0f, lane.Length - Mathf.Max(0f, follower.DistanceAlong));
            var connector = TrafficSuccessorPolicy.ConnectorGapMeters(graph, follower.LaneId, leader.LaneId);
            if (connector > maximumConnectorGapMeters) return float.PositiveInfinity;

            return room + connector + Mathf.Max(0f, leader.DistanceAlong);
        }

        /// <summary>Nearest car ahead of <paramref name="follower" /> within the car set, or +infinity.</summary>
        public static float NearestGapAhead(TrafficLaneGraph graph, in TrafficCarKinematics follower,
            in TrafficCarKinematics[] others, int otherCount, float maximumConnectorGapMeters)
        {
            var nearest = float.PositiveInfinity;
            if (others == null) return nearest;

            var count = Mathf.Min(otherCount, others.Length);
            for (var i = 0; i < count; i++)
            {
                var gap = GapAhead(graph, follower, others[i], maximumConnectorGapMeters);
                if (gap < nearest) nearest = gap;
            }

            return nearest;
        }

        private static int ResolveFollowerNextLane(TrafficLaneGraph graph, in TrafficCarKinematics follower,
            int leaderLaneId)
        {
            if (follower.NextLaneId == leaderLaneId) return follower.NextLaneId;
            if (follower.NextLaneId >= 0) return -1;

            var successors = graph.GetSuccessors(follower.LaneId);
            for (var i = 0; i < successors.Count; i++)
            {
                if (successors[i].LaneId == leaderLaneId) return leaderLaneId;
            }

            return -1;
        }
    }
}
