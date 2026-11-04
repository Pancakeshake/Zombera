using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    public readonly struct JunctionApproach
    {
        public Vector2 JunctionCenterXZ { get; }
        public Vector2 ApproachDir { get; }
        public float RoadHalfWidth { get; }

        /// <summary>
        ///     How far this arm's corridor is taken out when the junction polygon is hulled. Zero means
        ///     the polygon's own reach (the widest arm's half-width). A join T's city arms use a longer
        ///     reach so the fill covers the city cut the crossing cutter makes, including cuts that merge
        ///     with a nearby true crossing.
        /// </summary>
        public float ReachMeters { get; }

        public float StopLineDistance { get; }

        /// <summary>
        ///     True when this approach is itself the highway arm of a joined terminal. The placers always
        ///     skip it: a highway mouth is not a city approach, so it gets no signal or street sign.
        /// </summary>
        public bool HighwayArm { get; }

        /// <summary>
        ///     True when the junction has at least one highway terminal joined onto it. Such a junction is
        ///     a highway mouth even if most of its arms are city streets.
        /// </summary>
        public bool HighwayMouthJunction { get; }

        /// <summary>
        ///     True when the fill polygon must take this arm's corridor along its outward direction
        ///     rather than its approach direction. See <see cref="JunctionRecord.ReachAlongOutward" />.
        /// </summary>
        public bool ReachAlongOutward { get; }

        public JunctionApproach(
            Vector2 junctionCenterXZ,
            Vector2 approachDir,
            float roadHalfWidth,
            float stopLineDistance,
            float reachMeters = 0f,
            bool highwayArm = false,
            bool highwayMouthJunction = false,
            bool reachAlongOutward = false)
        {
            JunctionCenterXZ = junctionCenterXZ;
            ApproachDir = approachDir;
            RoadHalfWidth = roadHalfWidth;
            StopLineDistance = stopLineDistance;
            ReachMeters = reachMeters;
            HighwayArm = highwayArm;
            HighwayMouthJunction = highwayMouthJunction;
            ReachAlongOutward = reachAlongOutward;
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

        /// <summary>
        ///     True when this arm is a highway terminal joined onto the city polyline. Its trim is taken
        ///     from the terminal's own position to the junction mouth, not from the junction centre: a
        ///     joined terminal can sit inside the paved mouth (the A2 case is 2 m from an X), where the
        ///     normal arm formula would over-cut it by the offset.
        /// </summary>
        public bool TerminalJoin { get; }

        public JunctionArm(int roadIndex, bool atEnd, bool terminalJoin = false)
        {
            RoadIndex = roadIndex;
            AtEnd = atEnd;
            TerminalJoin = terminalJoin;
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

        /// <summary>
        ///     Whether the city arms of a highway-mouth junction (one with a joined highway terminal)
        ///     still receive the normal procedural signal/sign props. Off by default: a local street that
        ///     meets a highway is not a city T and should not gain a full signalled junction. The highway
        ///     arm itself is always skipped; this only gates the remaining city arms. Set true to keep the
        ///     placers' historical behaviour on those arms.
        /// </summary>
        public const bool HighwayMouthCityArmProps = false;

        /// <summary>
        ///     The single gate both procedural placers use. The highway arm never gets a prop; the city
        ///     arms of a highway-mouth junction only get one when <see cref="HighwayMouthCityArmProps" />
        ///     is on. Every other approach keeps exactly the behaviour it had.
        /// </summary>
        public static bool ShouldPlaceProps(JunctionApproach approach)
        {
            if (approach.HighwayArm)
                return false;
            return !approach.HighwayMouthJunction || HighwayMouthCityArmProps;
        }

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

            // A record built from explicit join arms already states which road end each arm belongs to
            // (and, for the city's through arms, that there is deliberately none). Auto-attribution is
            // only for records detected from endpoint clusters.
            var explicitArms = junction.Arms != null && junction.Arms.Length == junction.OutwardDirs.Length;

            var approachBuffer = new List<JunctionApproach>(junction.OutwardDirs.Length);
            var armBuffer = new List<JunctionArm>(junction.OutwardDirs.Length);
            var highwayMouth = junction.IsHighwayMouth;
            for (var i = 0; i < junction.OutwardDirs.Length; i++)
            {
                var outward = junction.OutwardDirs[i];
                if (outward.sqrMagnitude < 0.0001f)
                    continue;

                outward.Normalize();
                var approachDir = -outward;
                var armHalfWidth = ResolveArmHalfWidth(junction, i, halfWidth);
                var armReach = ResolveArmReach(junction, i);
                var arm = explicitArms
                    ? junction.Arms[i]
                    : AttributeArm(junction.PositionXZ, outward, roads);
                approachBuffer.Add(new JunctionApproach(
                    junction.PositionXZ,
                    approachDir,
                    armHalfWidth,
                    stopOffset,
                    armReach,
                    arm.TerminalJoin,
                    highwayMouth,
                    junction.ReachAlongOutward));
                armBuffer.Add(arm);
            }

            if (approachBuffer.Count == 0)
                return false;

            approaches = approachBuffer.ToArray();
            arms = armBuffer.ToArray();
            return true;
        }

        /// <summary>
        ///     Per-arm half-width when the record states one (a join T is as wide as the highway mouth and
        ///     as wide as the city carriageway, and those are not the same number); otherwise the
        ///     junction's own width, which is the historical behaviour.
        /// </summary>
        private static float ResolveArmHalfWidth(JunctionRecord junction, int index, float fallback)
        {
            var widths = junction.ArmHalfWidths;
            if (widths == null || index >= widths.Length || widths[index] <= 0.01f)
                return fallback;
            return widths[index];
        }

        private static float ResolveArmReach(JunctionRecord junction, int index)
        {
            var reaches = junction.ArmReaches;
            if (reaches == null || index >= reaches.Length || reaches[index] <= 0.01f)
                return 0f;
            return reaches[index];
        }

        /// <summary>
        ///     The road endpoint lying furthest along <paramref name="outward"/> from the junction.
        /// </summary>
        public static JunctionArm AttributeArm(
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
