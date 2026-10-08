using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    public readonly struct JunctionApproach
    {
        public Vector2 JunctionCenterXZ { get; }
        public Vector2 ApproachDir { get; }
        public float RoadHalfWidth { get; }
        public float StopLineDistance { get; }

        public JunctionApproach(
            Vector2 junctionCenterXZ,
            Vector2 approachDir,
            float roadHalfWidth,
            float stopLineDistance)
        {
            JunctionCenterXZ = junctionCenterXZ;
            ApproachDir = approachDir;
            RoadHalfWidth = roadHalfWidth;
            StopLineDistance = stopLineDistance;
        }
    }

    /// <summary>
    ///     Which road endpoint one junction arm came from. Needed to trim the right end of the right
    ///     polyline, because <see cref="JunctionRecord"/> stores only outward directions.
    /// </summary>
    public readonly struct JunctionArm
    {
        /// <summary>Index into the roads list, or -1 when the arm could not be attributed.</summary>
        public int RoadIndex { get; }

        /// <summary>True when the arm leaves from the polyline's last point, false from its first.</summary>
        public bool AtEnd { get; }

        public JunctionArm(int roadIndex, bool atEnd)
        {
            RoadIndex = roadIndex;
            AtEnd = atEnd;
        }

        public bool IsValid => RoadIndex >= 0;
    }

    /// <summary>
    ///     Polyline-derived junction approaches for procedural streetscape placement.
    /// </summary>
    public static class JunctionApproachUtility
    {
        /// <summary>How far a road endpoint may sit from a junction centre and still belong to it.</summary>
        private const float ArmAttributionMeters = 6f;

        public static bool TryGetApproaches(
            JunctionRecord junction,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings,
            out JunctionApproach[] approaches)
            => TryGetArms(junction, roads, settings, out approaches, out _);

        /// <summary>
        ///     As <see cref="TryGetApproaches"/>, but also reports the road endpoint behind each arm so a
        ///     caller can trim that polyline. The two arrays are index-aligned.
        /// </summary>
        public static bool TryGetArms(
            JunctionRecord junction,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings,
            out JunctionApproach[] approaches,
            out JunctionArm[] arms)
        {
            approaches = null;
            arms = null;
            if (junction.OutwardDirs == null || junction.OutwardDirs.Length < 2)
                return false;

            var stopOffset = settings != null
                ? Mathf.Max(0.5f, settings.junctionStopLineOffsetMeters)
                : 1.8f;
            var halfWidth = junction.RoadWidthMeters > 0f
                ? junction.RoadWidthMeters * 0.5f
                : ResolveDefaultHalfWidth(roads, junction.PositionXZ, settings);

            var approachBuffer = new List<JunctionApproach>(junction.OutwardDirs.Length);
            var armBuffer = new List<JunctionArm>(junction.OutwardDirs.Length);
            for (var i = 0; i < junction.OutwardDirs.Length; i++)
            {
                var outward = junction.OutwardDirs[i];
                if (outward.sqrMagnitude < 0.0001f)
                    continue;

                outward.Normalize();
                var approachDir = -outward;
                approachBuffer.Add(new JunctionApproach(
                    junction.PositionXZ,
                    approachDir,
                    halfWidth,
                    stopOffset));
                armBuffer.Add(AttributeArm(junction.PositionXZ, outward, roads));
            }

            if (approachBuffer.Count == 0)
                return false;

            approaches = approachBuffer.ToArray();
            arms = armBuffer.ToArray();
            return true;
        }

        /// <summary>
        ///     The road endpoint lying furthest along <paramref name="outward"/> from the junction.
        /// </summary>
        private static JunctionArm AttributeArm(
            Vector2 junctionPos,
            Vector2 outward,
            IReadOnlyList<RoadPolyline> roads)
        {
            if (roads == null)
                return new JunctionArm(-1, false);

            var bestRoad = -1;
            var bestAtEnd = false;
            var bestScore = 0f;

            for (var r = 0; r < roads.Count; r++)
            {
                var points = roads[r]?.pointsXZ;
                if (points == null || points.Count < 2)
                    continue;

                Accumulate(points[0], r, false);
                Accumulate(points[^1], r, true);
            }

            return new JunctionArm(bestRoad, bestAtEnd);

            void Accumulate(Vector2 endpoint, int roadIndex, bool atEnd)
            {
                var offset = endpoint - junctionPos;
                var distance = offset.magnitude;
                // Outside the attribution radius the arm belongs to some other junction, not this one.
                if (distance > ArmAttributionMeters)
                    return;

                // Prefer the endpoint that lies ALONG the arm rather than merely nearby, so a road
                // passing through the junction is not mistaken for the arm itself.
                var score = distance <= 0.01f
                    ? 1f
                    : Vector2.Dot(offset / distance, outward);
                if (score <= bestScore)
                    return;

                bestScore = score;
                bestRoad = roadIndex;
                bestAtEnd = atEnd;
            }
        }

        public static void CollectApproaches(
            IReadOnlyList<JunctionRecord> junctions,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings,
            List<JunctionApproach> buffer)
        {
            buffer?.Clear();
            if (buffer == null || junctions == null || junctions.Count == 0)
                return;

            for (var i = 0; i < junctions.Count; i++)
            {
                if (!TryGetApproaches(junctions[i], roads, settings, out var approaches))
                    continue;

                for (var a = 0; a < approaches.Length; a++)
                    buffer.Add(approaches[a]);
            }
        }

        private static float ResolveDefaultHalfWidth(
            IReadOnlyList<RoadPolyline> roads,
            Vector2 junctionPos,
            RoadNetworkSettings settings)
        {
            var bestDistSq = float.MaxValue;
            var width = settings != null ? settings.ResolveWidthMeters(RoadClass.Local) : 6f;

            if (roads == null)
                return width * 0.5f;

            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                for (var p = 0; p < road.pointsXZ.Count; p++)
                {
                    var distSq = (road.pointsXZ[p] - junctionPos).sqrMagnitude;
                    if (distSq >= bestDistSq)
                        continue;

                    bestDistSq = distSq;
                    width = road.widthMeters > 0f
                        ? road.widthMeters
                        : settings != null
                            ? settings.ResolveWidthMeters(road.roadClass)
                            : 6f;
                }
            }

            return Mathf.Max(0.5f, width) * 0.5f;
        }
    }
}
