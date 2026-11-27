using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    // Camp tracks terminate at a paved road without splitting the carrier polyline or changing its ID.
    public static partial class JunctionRegistry
    {
        private static void AppendCampTrackJunctions(List<JunctionRecord> junctions, IReadOnlyList<RoadPolyline> roads)
        {
            for (var index = 0; index < roads.Count; index++)
            {
                var track = roads[index];
                if (track?.isDirtTrack != true || track.pointsXZ.Count < 2)
                    continue;

                var start = track.pointsXZ[0];
                if (!TryFindCampTrackCarrier(roads, start, out var direction, out var width))
                    continue;
                var outward = (track.pointsXZ[1] - start).normalized;
                var approaches = new[] { -direction, direction, outward };
                var arms = new[] { new JunctionArm(-1, false), new JunctionArm(-1, false), new JunctionArm(index, false, terminalJoin: true) };
                var halfWidths = new[] { width * 0.5f, width * 0.5f, track.widthMeters * 0.5f };
                var junction = new JunctionRecord(start, JunctionKind.T, approaches, width, arms, halfWidths,
                    isHighwayMouth: true, reachAlongOutward: true);
                var existing = junctions.FindIndex(candidate => (candidate.PositionXZ - start).sqrMagnitude < 0.25f);
                if (existing < 0)
                    junctions.Add(junction);
                else if (!junctions[existing].HasTerminalJoin && junctions[existing].Kind != JunctionKind.X)
                    junctions[existing] = junction;
            }
        }

        private static bool TryFindCampTrackCarrier(IReadOnlyList<RoadPolyline> roads, Vector2 start,
            out Vector2 direction, out float width)
        {
            direction = Vector2.zero;
            width = 0f;
            foreach (var road in roads)
            {
                if (road?.roadClass == RoadClass.Highway && road.widthMeters > 0f &&
                    TryFindCampTrackTangent(road.pointsXZ, start, out direction))
                {
                    width = road.widthMeters;
                    return true;
                }
            }
            return false;
        }

        private static bool TryFindCampTrackTangent(IReadOnlyList<Vector2> points, Vector2 start, out Vector2 direction)
        {
            direction = Vector2.zero;
            if (points == null || points.Count < 2)
                return false;

            for (var i = 1; i < points.Count; i++)
            {
                var a = points[i - 1];
                var axis = points[i] - a;
                if (axis.sqrMagnitude < 1f)
                    continue;

                var t = Mathf.Clamp01(Vector2.Dot(start - a, axis) / axis.sqrMagnitude);
                if ((start - (a + axis * t)).sqrMagnitude > 0.0625f)
                    continue;

                direction = axis.normalized;
                return true;
            }
            return false;
        }
    }
}
