using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Rebuilds road polylines from a <see cref="GameplayRoadGraph" /> when the city builder's
    ///     serialized cache is empty. The graph carries exactly what both consumers need: XZ points,
    ///     a width and a road class. Segments missing any of those are skipped, never guessed.
    /// </summary>
    /// <remarks>
    ///     WHY THIS CAN WORK AT ALL. <c>PolylineRoadGraphBuilder.PopulateGraph</c> writes each road's
    ///     full <c>pointsXZ</c> into <c>RoadGraphSegment.controlPoints</c>, plus <c>widthMeters</c>,
    ///     <c>laneCount</c>/<c>laneWidthMeters</c> and a <c>roadType</c>. A graph populated that way is a
    ///     complete polyline source. A graph with only start/end node ids still converts from the node
    ///     positions; one with neither points nor nodes, or with no width at all, cannot.
    ///     <para>
    ///     The list overload takes no <see cref="ScriptableObject" /> so the conversion is covered by
    ///     EditMode tests — and by the offline dotnet harness — without creating a Unity asset.
    ///     </para>
    /// </remarks>
    public static class GameplayRoadPolylineConverter
    {
        /// <summary>Converts every convertible segment of <paramref name="graph" /> into <paramref name="destination" />.</summary>
        public static bool TryConvert(GameplayRoadGraph graph, List<RoadPolyline> destination, out int skipped)
        {
            if (graph == null)
            {
                skipped = 0;
                destination?.Clear();
                return false;
            }

            return TryConvert(graph.Segments, graph.Nodes, destination, out skipped);
        }

        /// <summary>
        ///     Fills <paramref name="destination" /> with one polyline per convertible segment and returns
        ///     true when at least one was produced. <paramref name="skipped" /> counts segments that could not
        ///     be converted (null, no points, degenerate, or no width).
        /// </summary>
        public static bool TryConvert(
            IReadOnlyList<RoadGraphSegment> segments,
            IReadOnlyList<RoadGraphNode> nodes,
            List<RoadPolyline> destination,
            out int skipped)
        {
            skipped = 0;
            if (destination == null) return false;

            destination.Clear();
            if (segments == null) return false;

            for (var i = 0; i < segments.Count; i++)
            {
                var segment = segments[i];
                if (segment == null)
                {
                    skipped++;
                    continue;
                }

                var points = ResolvePoints(nodes, segment);
                var width = ResolveWidth(segment);
                if (points == null || width <= 0f)
                {
                    skipped++;
                    continue;
                }

                destination.Add(new RoadPolyline
                {
                    id = i,
                    roadClass = MapRoadClass(segment.roadType),
                    widthMeters = width,
                    pointsXZ = points
                });
            }

            return destination.Count > 0;
        }

        private static List<Vector2> ResolvePoints(IReadOnlyList<RoadGraphNode> nodes, RoadGraphSegment segment)
        {
            var control = segment.controlPoints;
            if (control != null && control.Count >= 2)
            {
                var copied = new List<Vector2>(control.Count);
                for (var i = 0; i < control.Count; i++)
                    copied.Add(new Vector2(control[i].x, control[i].z));

                return HasUsableLength(copied) ? copied : null;
            }

            var start = FindNode(nodes, segment.startNodeId);
            var end = FindNode(nodes, segment.endNodeId);
            if (start == null || end == null) return null;

            var startXZ = new Vector2(start.position.x, start.position.z);
            var endXZ = new Vector2(end.position.x, end.position.z);
            if ((endXZ - startXZ).sqrMagnitude < 0.0001f) return null;

            return new List<Vector2>(2) { startXZ, endXZ };
        }

        private static bool HasUsableLength(List<Vector2> points)
        {
            for (var i = 1; i < points.Count; i++)
            {
                if ((points[i] - points[i - 1]).sqrMagnitude >= 0.0001f) return true;
            }

            return false;
        }

        private static RoadGraphNode FindNode(IReadOnlyList<RoadGraphNode> nodes, string nodeId)
        {
            if (nodes == null || string.IsNullOrWhiteSpace(nodeId)) return null;

            for (var i = 0; i < nodes.Count; i++)
            {
                var candidate = nodes[i];
                if (candidate == null || string.IsNullOrWhiteSpace(candidate.id)) continue;
                if (string.Equals(candidate.id, nodeId, StringComparison.OrdinalIgnoreCase)) return candidate;
            }

            return null;
        }

        private static float ResolveWidth(RoadGraphSegment segment)
        {
            if (segment.widthMeters > 0f) return segment.widthMeters;

            // Older/authoring-only graphs may carry the lane topology but not the total width.
            if (segment.laneCount > 0 && segment.laneWidthMeters > 0f)
                return segment.laneCount * segment.laneWidthMeters;

            return 0f;
        }

        private static RoadClass MapRoadClass(GameplayRoadType roadType) => roadType switch
        {
            GameplayRoadType.Highway => RoadClass.Highway,
            GameplayRoadType.Arterial => RoadClass.Arterial,
            _ => RoadClass.Local
        };
    }
}
