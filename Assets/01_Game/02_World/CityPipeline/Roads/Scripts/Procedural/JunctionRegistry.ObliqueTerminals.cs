using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>Endpoint arms meeting existing city junctions at an oblique angle.</summary>
    public static partial class JunctionRegistry
    {
        private static void AppendObliqueCityTerminals(
            List<JunctionRecord> junctions, IReadOnlyList<RoadPolyline> roads, int firstAxisCrossing)
        {
            var terminals = new Dictionary<Vector2Int, List<(Vector2 Position, Vector2 Outward, JunctionArm Arm, float Width)>>();
            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2 || road.roadClass == RoadClass.Highway)
                    continue;

                var points = road.pointsXZ;
                AddTerminal(points[0], points[1], new JunctionArm(i, atEnd: false), road.widthMeters);
                AddTerminal(points[^1], points[^2], new JunctionArm(i, atEnd: true), road.widthMeters);
            }

            for (var i = firstAxisCrossing; i < junctions.Count; i++)
            {
                var junction = junctions[i];
                if (!terminals.TryGetValue(Quantize(junction.PositionXZ), out var nearby))
                    continue;
                junctions[i] = MergeObliqueCityTerminals(junction, nearby);
            }

            void AddTerminal(Vector2 point, Vector2 next, JunctionArm arm, float width)
            {
                var delta = next - point;
                if (Mathf.Abs(delta.x) < 0.1f || Mathf.Abs(delta.y) < 0.1f)
                    return;

                var key = Quantize(point);
                if (!terminals.TryGetValue(key, out var nearby))
                    terminals[key] = nearby = new();
                nearby.Add((point, delta.normalized, arm, width));
            }
        }

        private static JunctionRecord MergeObliqueCityTerminals(
            JunctionRecord junction,
            List<(Vector2 Position, Vector2 Outward, JunctionArm Arm, float Width)> nearby)
        {
            var originalDirs = junction.OutwardDirs;
            var dirs = new List<Vector2>(originalDirs);
            var added = new List<(JunctionArm Arm, float Width)>();
            foreach (var terminal in nearby)
            {
                if ((terminal.Position - junction.PositionXZ).sqrMagnitude > 0.01f ||
                    dirs.Exists(direction => Vector2.Dot(direction, terminal.Outward) > 0.995f))
                    continue;
                dirs.Add(terminal.Outward);
                added.Add((terminal.Arm, terminal.Width));
            }

            if (added.Count == 0)
                return junction;

            var arms = new JunctionArm[dirs.Count];
            var widths = new float[dirs.Count];
            for (var i = 0; i < originalDirs.Length; i++)
                arms[i] = new JunctionArm(-1, false);
            for (var i = 0; i < added.Count; i++)
            {
                arms[originalDirs.Length + i] = added[i].Arm;
                widths[originalDirs.Length + i] = added[i].Width * 0.5f;
            }

            return new JunctionRecord(junction.PositionXZ, junction.Kind, dirs.ToArray(),
                junction.RoadWidthMeters, arms, widths, reachAlongOutward: true);
        }
    }
}
