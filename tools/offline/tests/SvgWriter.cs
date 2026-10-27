// Self-contained SVG renderer for lane graphs: grey centrelines, lanes coloured by travel direction,
// green turn arrows between a lane end and its successors, node circles sized by degree, red failure
// markers. No external packages; coordinates are world XZ mapped to SVG (y flipped).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.OfflineTests
{
    internal sealed class FailureMark
    {
        public Vector2 Position;
        public string Label;

        public FailureMark(Vector2 position, string label)
        {
            Position = position;
            Label = label;
        }
    }

    internal static class SvgWriter
    {
        private static string N(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        public static void Write(
            string path,
            TrafficLaneGraph graph,
            IReadOnlyList<RoadPolyline> roads,
            string title,
            IReadOnlyList<FailureMark> failures)
        {
            var points = new List<Vector2>();
            if (roads != null)
            {
                foreach (var road in roads)
                {
                    if (road?.pointsXZ == null) continue;
                    points.AddRange(road.pointsXZ);
                }
            }

            for (var i = 0; i < graph.LaneCount; i++) points.AddRange(ToXZ(graph.Lanes[i].Points));
            for (var i = 0; i < graph.NodeCount; i++)
                points.Add(new Vector2(graph.Nodes[i].Position.x, graph.Nodes[i].Position.z));
            if (failures != null)
                foreach (var failure in failures) points.Add(failure.Position);

            if (points.Count == 0) points.Add(Vector2.zero);

            var minX = points[0].x;
            var maxX = points[0].x;
            var minZ = points[0].y;
            var maxZ = points[0].y;
            foreach (var p in points)
            {
                minX = Mathf.Min(minX, p.x);
                maxX = Mathf.Max(maxX, p.x);
                minZ = Mathf.Min(minZ, p.y);
                maxZ = Mathf.Max(maxZ, p.y);
            }

            var span = Mathf.Max(20f, Mathf.Max(maxX - minX, maxZ - minZ));
            var pad = Mathf.Max(8f, span * 0.08f);
            var width = maxX - minX + pad * 2f;
            var height = maxZ - minZ + pad * 2f;
            var scale = Mathf.Max(1f, span / 1100f);

            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
            sb.AppendLine("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"" +
                          N(width / scale) + "\" height=\"" + N(height / scale) +
                          "\" viewBox=\"0 0 " + N(width) + " " + N(height) + "\">");
            sb.AppendLine("<rect width=\"100%\" height=\"100%\" fill=\"#ffffff\"/>");
            sb.AppendLine("<defs><marker id=\"a\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" " +
                          "markerWidth=\"5\" markerHeight=\"5\" orient=\"auto-start-reverse\">" +
                          "<path d=\"M0,0 L10,5 L0,10 z\" fill=\"#2ca02c\"/></marker></defs>");
            sb.AppendLine("<text x=\"" + N(pad) + "\" y=\"" + N(pad * 0.8f) +
                          "\" font-family=\"sans-serif\" font-size=\"" + N(9f * scale) +
                          "\" fill=\"#222\">" + Escape(title) + "</text>");
            sb.AppendLine("<text x=\"" + N(pad) + "\" y=\"" + N(pad * 0.8f + 11f * scale) +
                          "\" font-family=\"sans-serif\" font-size=\"" + N(6f * scale) +
                          "\" fill=\"#555\">lanes=" + graph.LaneCount + " nodes=" + graph.NodeCount +
                          " orphans=" + graph.CountOrphanLanes() +
                          "  blue=forward orange=reverse grey=centreline red=failure</text>");

            if (roads != null)
            {
                foreach (var road in roads)
                {
                    if (road?.pointsXZ == null || road.pointsXZ.Count < 2) continue;
                    sb.Append("<polyline fill=\"none\" stroke=\"#9e9e9e\" stroke-width=\"" +
                              N(2.5f * scale) + "\" points=\"");
                    foreach (var p in road.pointsXZ)
                        sb.Append(N(p.x - minX + pad)).Append(',').Append(N(maxZ - p.y + pad)).Append(' ');
                    sb.AppendLine("\"/>");
                }
            }

            for (var i = 0; i < graph.LaneCount; i++)
            {
                var lane = graph.Lanes[i];
                var colour = lane.Direction == TrafficLane.ForwardDirection ? "#1f77b4" : "#e07b00";
                sb.Append("<polyline fill=\"none\" stroke=\"").Append(colour)
                    .Append("\" stroke-width=\"").Append(N(1.6f * scale)).Append("\" points=\"");
                foreach (var p in lane.Points)
                    sb.Append(N(p.x - minX + pad)).Append(',').Append(N(maxZ - p.z + pad)).Append(' ');
                sb.AppendLine("\"/>");
            }

            for (var i = 0; i < graph.LaneCount; i++)
            {
                var lane = graph.Lanes[i];
                var end = lane.Points[lane.Points.Length - 1];
                var endTangent = lane.SampleTangent(lane.Length);
                foreach (var successor in lane.Successors)
                {
                    if (!graph.IsValidLane(successor.LaneId)) continue;
                    var next = graph.Lanes[successor.LaneId];
                    var start = next.Points[0];
                    var startTangent = next.SampleTangent(0f);
                    var from = end - endTangent * Mathf.Min(3f, lane.Length * 0.25f);
                    var to = start + startTangent * Mathf.Min(3f, next.Length * 0.25f);
                    var colour = successor.Turn == TrafficTurnKind.UTurn ? "#d62728" : "#2ca02c";
                    sb.Append("<line x1=\"").Append(N(from.x - minX + pad))
                        .Append("\" y1=\"").Append(N(maxZ - from.z + pad))
                        .Append("\" x2=\"").Append(N(to.x - minX + pad))
                        .Append("\" y2=\"").Append(N(maxZ - to.z + pad))
                        .Append("\" stroke=\"").Append(colour)
                        .Append("\" stroke-width=\"").Append(N(0.6f * scale))
                        .Append("\" marker-end=\"url(#a)\"/>");
                    sb.AppendLine();
                }
            }

            for (var i = 0; i < graph.NodeCount; i++)
            {
                var node = graph.Nodes[i];
                var cx = node.Position.x - minX + pad;
                var cy = maxZ - node.Position.z + pad;
                var radius = 2.5f * scale + node.Degree * 1.2f * scale;
                sb.Append("<circle cx=\"").Append(N(cx)).Append("\" cy=\"").Append(N(cy))
                    .Append("\" r=\"").Append(N(radius))
                    .Append("\" fill=\"#ffffff\" stroke=\"#333333\" stroke-width=\"" +
                            N(0.8f * scale) + "\"/>");
                sb.Append("<text x=\"").Append(N(cx)).Append("\" y=\"").Append(N(cy + 2f * scale))
                    .Append("\" font-family=\"sans-serif\" font-size=\"").Append(N(4.5f * scale))
                    .Append("\" fill=\"#333\" text-anchor=\"middle\">").Append(node.Degree)
                    .AppendLine("</text>");
            }

            if (failures != null)
            {
                foreach (var failure in failures)
                {
                    var cx = failure.Position.x - minX + pad;
                    var cy = maxZ - failure.Position.y + pad;
                    var radius = 5f * scale;
                    sb.Append("<circle cx=\"").Append(N(cx)).Append("\" cy=\"").Append(N(cy))
                        .Append("\" r=\"").Append(N(radius))
                        .Append("\" fill=\"none\" stroke=\"#d62728\" stroke-width=\"" +
                                N(1.4f * scale) + "\"/>");
                    sb.Append("<line x1=\"").Append(N(cx - radius)).Append("\" y1=\"").Append(N(cy - radius))
                        .Append("\" x2=\"").Append(N(cx + radius)).Append("\" y2=\"").Append(N(cy + radius))
                        .Append("\" stroke=\"#d62728\" stroke-width=\"").Append(N(1.2f * scale)).Append("\"/>");
                    sb.Append("<line x1=\"").Append(N(cx - radius)).Append("\" y1=\"").Append(N(cy + radius))
                        .Append("\" x2=\"").Append(N(cx + radius)).Append("\" y2=\"").Append(N(cy - radius))
                        .Append("\" stroke=\"#d62728\" stroke-width=\"").Append(N(1.2f * scale)).Append("\"/>");
                    sb.Append("<text x=\"").Append(N(cx + radius + 2f * scale)).Append("\" y=\"")
                        .Append(N(cy - radius)).Append("\" font-family=\"sans-serif\" font-size=\"" +
                                                       N(5f * scale) + "\" fill=\"#d62728\">" +
                        Escape(failure.Label) + "</text>");
                    sb.AppendLine();
                }
            }

            sb.AppendLine("</svg>");
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? TestPaths.SvgDir);
            File.WriteAllText(path, sb.ToString());
        }

        private static IEnumerable<Vector2> ToXZ(IReadOnlyList<Vector3> points)
        {
            for (var i = 0; i < points.Count; i++) yield return new Vector2(points[i].x, points[i].z);
        }

        private static string Escape(string text)
        {
            return (text ?? string.Empty)
                .Replace("&", "&amp;")
                .Replace("<", "&lt;")
                .Replace(">", "&gt;");
        }
    }
}
