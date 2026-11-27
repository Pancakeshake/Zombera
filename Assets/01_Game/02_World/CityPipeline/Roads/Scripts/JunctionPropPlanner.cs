using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>One accepted signal / street-sign pose. <see cref="AttemptIndex" /> counts every
    /// approach that reached the cell test, so a rejected attempt still consumes its signal name.</summary>
    public readonly struct JunctionPropPlan
    {
        public Vector2 Position { get; }
        public float YawDeg { get; }
        public int AttemptIndex { get; }
        public int JunctionIndex { get; }
        public int ApproachIndex { get; }

        internal JunctionPropPlan(Vector2 position, float yawDeg, int attemptIndex, int junctionIndex,
            int approachIndex)
        {
            Position = position;
            YawDeg = yawDeg;
            AttemptIndex = attemptIndex;
            JunctionIndex = junctionIndex;
            ApproachIndex = approachIndex;
        }
    }

    /// <summary>
    ///     The one junction-prop decision loop: both live placers and the offline map writer call it.
    ///     It owns the approach gate, the corner pose, the remaining-space test and the reservation.
    /// </summary>
    public static class JunctionPropPlanner
    {
        public const float SignalThroughStreetMinMeters = 60f;

        public static List<JunctionPropPlan> Plan(
            IReadOnlyList<JunctionRecord> junctions,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings roadSettings,
            StreetPlacementGrid grid,
            bool isSignal,
            System.Func<Vector2, bool> signalSite = null)
        {
            var plans = new List<JunctionPropPlan>(junctions?.Count ?? 0);
            if (junctions == null)
                return plans;

            var sidewalk = roadSettings != null ? roadSettings.proceduralSidewalkWidthMeters : 1.5f;
            var kerb = roadSettings != null ? Mathf.Max(0f, roadSettings.kerbWidthMeters) : 0f;
            var attempt = 0;
            for (var j = 0; j < junctions.Count; j++)
            {
                if (!JunctionApproachUtility.TryGetArms(
                        junctions[j], roads, roadSettings, out var approaches, out var arms))
                    continue;
                if (isSignal && signalSite != null && !signalSite(junctions[j].PositionXZ))
                    continue;
                if (isSignal && !IsSignalJunction(junctions[j], arms, roads))
                    continue;

                PlanApproaches(junctions[j], approaches, arms, roads, kerb, sidewalk, grid, isSignal, j, ref attempt,
                    plans);
            }

            return plans;
        }

        public static bool IsSignalJunction(JunctionRecord junction, JunctionArm[] arms,
            IReadOnlyList<RoadPolyline> roads)
        {
            if (junction.Kind == JunctionKind.Corner || arms == null || arms.Length < 3)
                return false;

            var through = 0;
            for (var i = 0; i < arms.Length; i++)
            {
                if (!IsThroughStreet(junction, i, arms[i], roads))
                    continue;
                through++;
                if (through >= 3)
                    return true;
            }

            return false;
        }

        private static bool IsThroughStreet(JunctionRecord junction, int armIndex, JunctionArm arm,
            IReadOnlyList<RoadPolyline> roads)
        {
            var road = ResolveArmRoad(junction, armIndex, arm, roads);
            if (road == null)
                return false;
            if (road.roadClass != RoadClass.Local)
                return true;
            if (road.turnaroundRadiusMeters > 0f || road.isShoreAccess || road.isDirtTrack)
                return false;
            return PolylineLength(road.pointsXZ) >= SignalThroughStreetMinMeters;
        }

        // A detected axis crossing leaves its arms unattributed; match the arm's direction to the road at the
        // junction so the through-street test still sees the road it came from.
        private static RoadPolyline ResolveArmRoad(JunctionRecord junction, int armIndex, JunctionArm arm,
            IReadOnlyList<RoadPolyline> roads)
        {
            if (roads == null || junction.OutwardDirs == null || armIndex < 0 ||
                armIndex >= junction.OutwardDirs.Length)
                return null;
            if (arm.RoadIndex >= 0 && arm.RoadIndex < roads.Count)
                return roads[arm.RoadIndex];
            if (junction.Arms != null)
                return null;

            var outward = junction.OutwardDirs[armIndex];
            if (outward.sqrMagnitude < 0.0001f)
                return null;
            outward.Normalize();
            for (var r = 0; r < roads.Count; r++)
                if (RoadPassesAlong(roads[r], junction.PositionXZ, outward))
                    return roads[r];
            return null;
        }

        private static bool RoadPassesAlong(RoadPolyline road, Vector2 junction, Vector2 outward)
        {
            var points = road?.pointsXZ;
            if (points == null || points.Count < 2)
                return false;

            for (var i = 1; i < points.Count; i++)
            {
                var a = points[i - 1];
                var segment = points[i] - a;
                var lengthSq = segment.sqrMagnitude;
                if (lengthSq < 1e-6f)
                    continue;
                if (Mathf.Abs(Vector2.Dot(segment, outward)) / Mathf.Sqrt(lengthSq) < 0.9f)
                    continue;
                var t = Mathf.Clamp01(Vector2.Dot(junction - a, segment) / lengthSq);
                if ((a + segment * t - junction).sqrMagnitude <= 4f)
                    return true;
            }

            return false;
        }

        private static float PolylineLength(IReadOnlyList<Vector2> points)
        {
            if (points == null || points.Count < 2)
                return 0f;

            var length = 0f;
            for (var i = 1; i < points.Count; i++)
                length += Vector2.Distance(points[i - 1], points[i]);
            return length;
        }

        // Per junction: every approach that passes the gates consumes an attempt index, then claims its cell.
        private static void PlanApproaches(JunctionRecord junction, JunctionApproach[] approaches, JunctionArm[] arms,
            IReadOnlyList<RoadPolyline> roads, float kerb, float sidewalk, StreetPlacementGrid grid, bool isSignal,
            int junctionIndex, ref int attempt, List<JunctionPropPlan> plans)
        {
            for (var i = 0; i < approaches.Length; i++)
            {
                if (!JunctionApproachUtility.ShouldPlaceProps(approaches[i]))
                    continue;

                var crossHalf = JunctionPropPose.ResolveCrossHalfWidth(
                    arms, i, roads, approaches[i].RoadHalfWidth);
                var pose = JunctionPropPose.Compute(approaches[i], crossHalf, kerb, sidewalk, isSignal);
                if (junction.ReachAlongOutward &&
                    JunctionPropPose.IsOnObliqueCarriageway(pose.Position, approaches))
                    continue;

                var index = attempt++;
                // Test the FOOT cell exactly: a disc reads the lot behind the footpath, and JUNCTION
                // must not reject a corner prop.
                if (!StreetPlacementRules.AllowsCellExact(grid, pose.Position,
                        StreetLayer.Sidewalk, StreetPlacementRules.SignalBlockedFlags))
                    continue;
                if (!StreetPlacementRules.Reserve(grid, pose.Position,
                        StreetPlacementRules.SignalRadiusMeters))
                    continue;

                plans.Add(new JunctionPropPlan(pose.Position, pose.YawDeg, index, junctionIndex, i));
            }
        }
    }
}
