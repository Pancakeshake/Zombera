// Self-contained SVG of the replayed graph: grey road centrelines, lanes by direction, red stranded lanes and
// red oversized weld clusters. No external packages.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.OfflineReplay
{
    internal static class SvgDump
    {
        private static string N(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        public static void Write(
            string path,
            IReadOnlyList<RoadPolyline> roads,
            WeldStats stats,
            string title)
        {
            var graph = stats.Graph;
            var bounds = CollectBounds(roads, graph, stats);
            var span = Math.Max(20f, Math.Max(bounds.maxX - bounds.minX, bounds.maxZ - bounds.minZ));
            var pad = Math.Max(8f, span * 0.06f);
            var width = bounds.maxX - bounds.minX + pad * 2f;
            var height = bounds.maxZ - bounds.minZ + pad * 2f;
            var scale = Math.Max(0.5, span / 1400f);

            var sb = new StringBuilder(1 << 20);
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
            sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"").Append(N(width / scale))
                .Append("\" height=\"").Append(N(height / scale)).Append("\" viewBox=\"0 0 ")
                .Append(N(width)).Append(' ').Append(N(height)).AppendLine("\">");
            sb.AppendLine("<rect width=\"100%\" height=\"100%\" fill=\"#ffffff\"/>");

            AppendHeader(sb, pad, scale, title, stats);
            AppendRoads(sb, roads, bounds, pad);
            AppendLanes(sb, graph, bounds, pad, scale);
            AppendStranded(sb, graph, bounds, pad, scale);
            AppendNodes(sb, graph, bounds, pad, scale);
            AppendOversized(sb, stats, bounds, pad, scale);
            sb.AppendLine("</svg>");

            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.WriteAllText(path, sb.ToString());
        }

        private static void AppendHeader(StringBuilder sb, float pad, double scale, string title, WeldStats stats)
        {
            sb.Append("<text x=\"").Append(N(pad)).Append("\" y=\"").Append(N(pad * 0.75))
                .Append("\" font-family=\"sans-serif\" font-size=\"").Append(N(10 * scale))
                .Append("\" fill=\"#222\">").Append(Escape(title)).AppendLine("</text>");
            sb.Append("<text x=\"").Append(N(pad)).Append("\" y=\"").Append(N(pad * 0.75 + 12 * scale))
                .Append("\" font-family=\"sans-serif\" font-size=\"").Append(N(6.5 * scale))
                .Append("\" fill=\"#555\">lanes=").Append(stats.Lanes)
                .Append(" nodes=").Append(stats.Nodes)
                .Append(" junctions(deg>=3)=").Append(stats.Junctions)
                .Append(" deadEnds=").Append(stats.DeadEnds)
                .Append(" orphanLanes=").Append(stats.OrphanLanes)
                .Append(" stranded(red)=").Append(stats.StrandedLanes)
                .Append(" oversizedClusters(red)=").Append(stats.OversizedClusters)
                .Append(" blue=forward orange=reverse</text>").AppendLine();
        }

        private static void AppendRoads(
            StringBuilder sb,
            IReadOnlyList<RoadPolyline> roads,
            Bounds bounds,
            float pad)
        {
            foreach (var road in roads)
            {
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2) continue;
                sb.Append("<polyline fill=\"none\" stroke=\"#bdbdbd\" stroke-width=\"1\" points=\"");
                foreach (var point in road.pointsXZ)
                {
                    sb.Append(N(point.x - bounds.minX + pad)).Append(',')
                        .Append(N(bounds.maxZ - point.y + pad)).Append(' ');
                }

                sb.AppendLine("\"/>");
            }
        }

        private static void AppendLanes(
            StringBuilder sb,
            TrafficLaneGraph graph,
            Bounds bounds,
            float pad,
            double scale)
        {
            for (var i = 0; i < graph.LaneCount; i++)
            {
                var lane = graph.Lanes[i];
                var colour = lane.Direction == TrafficLane.ForwardDirection ? "#1f77b4" : "#e07b00";
                sb.Append("<polyline fill=\"none\" stroke=\"").Append(colour)
                    .Append("\" stroke-width=\"").Append(N(1.1 * scale)).Append("\" points=\"");
                foreach (var point in lane.Points)
                {
                    sb.Append(N(point.x - bounds.minX + pad)).Append(',')
                        .Append(N(bounds.maxZ - point.z + pad)).Append(' ');
                }

                sb.AppendLine("\"/>");
            }
        }

        private static void AppendStranded(
            StringBuilder sb,
            TrafficLaneGraph graph,
            Bounds bounds,
            float pad,
            double scale)
        {
            for (var i = 0; i < graph.LaneCount; i++)
            {
                var lane = graph.Lanes[i];
                if (lane.Successors.Count > 0) continue;
                if (lane.EndNodeId < 0 || lane.EndNodeId >= graph.NodeCount) continue;
                if (graph.Nodes[lane.EndNodeId].IsDeadEnd) continue;
                sb.Append("<polyline fill=\"none\" stroke=\"#d62728\" stroke-width=\"")
                    .Append(N(3.0 * scale)).Append("\" opacity=\"0.9\" points=\"");
                foreach (var point in lane.Points)
                {
                    sb.Append(N(point.x - bounds.minX + pad)).Append(',')
                        .Append(N(bounds.maxZ - point.z + pad)).Append(' ');
                }

                sb.AppendLine("\"/>");
            }
        }

        private static void AppendNodes(
            StringBuilder sb,
            TrafficLaneGraph graph,
            Bounds bounds,
            float pad,
            double scale)
        {
            for (var i = 0; i < graph.NodeCount; i++)
            {
                var node = graph.Nodes[i];
                var cx = node.Position.x - bounds.minX + pad;
                var cy = bounds.maxZ - node.Position.z + pad;
                var radius = (1.6 + node.Degree * 0.8) * scale;
                sb.Append("<circle cx=\"").Append(N(cx)).Append("\" cy=\"").Append(N(cy))
                    .Append("\" r=\"").Append(N(radius))
                    .Append("\" fill=\"#ffffff\" stroke=\"#444444\" stroke-width=\"")
                    .Append(N(0.6 * scale)).AppendLine("\"/>");
            }
        }

        private static void AppendOversized(
            StringBuilder sb,
            WeldStats stats,
            Bounds bounds,
            float pad,
            double scale)
        {
            foreach (var cluster in stats.Oversized)
            {
                var cx = cluster.Centroid.x - bounds.minX + pad;
                var cy = bounds.maxZ - cluster.Centroid.y + pad;
                var radius = Math.Max(4.0, cluster.Diameter * 0.5) * scale;
                sb.Append("<circle cx=\"").Append(N(cx)).Append("\" cy=\"").Append(N(cy))
                    .Append("\" r=\"").Append(N(radius))
                    .Append("\" fill=\"none\" stroke=\"#d62728\" stroke-width=\"")
                    .Append(N(1.8 * scale)).AppendLine("\"/>");
                AppendX(sb, cx, cy, radius, scale);
                sb.Append("<text x=\"").Append(N(cx + radius + 2 * scale)).Append("\" y=\"")
                    .Append(N(cy - radius)).Append("\" font-family=\"sans-serif\" font-size=\"")
                    .Append(N(5.5 * scale)).Append("\" fill=\"#d62728\">weld ").Append(N(cluster.Diameter))
                    .Append(" m / ").Append(cluster.EndpointCount).AppendLine(" ends</text>");
            }
        }

        private static void AppendX(StringBuilder sb, double cx, double cy, double radius, double scale)
        {
            sb.Append("<line x1=\"").Append(N(cx - radius)).Append("\" y1=\"").Append(N(cy - radius))
                .Append("\" x2=\"").Append(N(cx + radius)).Append("\" y2=\"").Append(N(cy + radius))
                .Append("\" stroke=\"#d62728\" stroke-width=\"").Append(N(1.2 * scale)).AppendLine("\"/>");
            sb.Append("<line x1=\"").Append(N(cx - radius)).Append("\" y1=\"").Append(N(cy + radius))
                .Append("\" x2=\"").Append(N(cx + radius)).Append("\" y2=\"").Append(N(cy - radius))
                .Append("\" stroke=\"#d62728\" stroke-width=\"").Append(N(1.2 * scale)).AppendLine("\"/>");
        }

        private static Bounds CollectBounds(
            IReadOnlyList<RoadPolyline> roads,
            TrafficLaneGraph graph,
            WeldStats stats)
        {
            var bounds = new Bounds
            {
                minX = float.MaxValue,
                minZ = float.MaxValue,
                maxX = float.MinValue,
                maxZ = float.MinValue
            };
            foreach (var road in roads)
            {
                if (road?.pointsXZ == null) continue;
                foreach (var point in road.pointsXZ) bounds.Add(point);
            }

            for (var i = 0; i < graph.LaneCount; i++)
                foreach (var point in graph.Lanes[i].Points) bounds.Add(new Vector2(point.x, point.z));
            for (var i = 0; i < graph.NodeCount; i++)
                bounds.Add(new Vector2(graph.Nodes[i].Position.x, graph.Nodes[i].Position.z));
            foreach (var cluster in stats.Oversized) bounds.Add(cluster.Centroid);
            if (bounds.minX > bounds.maxX) bounds.Add(Vector2.zero);
            return bounds;
        }

        private static string Escape(string text)
        {
            return (text ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }

        private sealed class Bounds
        {
            public float minX = float.MaxValue;
            public float maxX = float.MinValue;
            public float minZ = float.MaxValue;
            public float maxZ = float.MinValue;

            public void Add(Vector2 point)
            {
                if (point.x < minX) minX = point.x;
                if (point.x > maxX) maxX = point.x;
                if (point.y < minZ) minZ = point.y;
                if (point.y > maxZ) maxZ = point.y;
            }
        }
    }
}
