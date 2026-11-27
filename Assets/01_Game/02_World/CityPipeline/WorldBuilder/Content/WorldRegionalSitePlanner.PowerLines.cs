using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // WorldRegionalSitePlanner partial: routes transmission lines on pylons from the power station to every substation.
    public static partial class WorldRegionalSitePlanner
    {
        private const float PylonSpacingMeters = 320f;
        private const float MaxPylonSpanMeters = 650f;
        private const float PylonCityClearance = 40f;
        private static readonly Vector2[] PylonOffsets = BuildPylonOffsets();

        public static WorldPowerGridPlan PlanPowerGrid(int seed, LandformField field, HydrologyPlan hydrology,
            WorldSitePlan sites, IReadOnlyList<RoadPolyline> roads, WorldRailPlan railway,
            IReadOnlyList<RegionalSite> regionalSites)
        {
            if (field == null || hydrology == null || sites == null || roads == null || regionalSites == null)
                return WorldPowerGridPlan.Empty;

            var context = new RegionalSiteContext(seed, field, hydrology, sites, roads, railway, null);
            var station = FirstSiteOfKind(regionalSites, RegionalSiteKind.PowerStation);
            if (station == null)
                return new WorldPowerGridPlan(Array.Empty<RegionalSite>(), Array.Empty<WorldPowerLine>(),
                    new[] { "no power station" });

            var nodes = new List<RegionalSite> { station };
            foreach (var site in regionalSites)
                if (site != null && site.Kind == RegionalSiteKind.Substation)
                    nodes.Add(site);

            var omissions = new List<string>();
            var costs = new float[nodes.Count, nodes.Count];
            var grid = new PowerRouteGrid(in context);
            var previous = BuildEdgeCosts(nodes, grid, costs);
            var tree = BuildSpanningTree(nodes, costs, omissions);
            var lines = new List<WorldPowerLine>(tree.Count);
            foreach (var edge in tree)
            {
                var line = BuildPowerLine(in context, regionalSites, nodes[edge.Parent], nodes[edge.Child],
                    previous[edge.Parent], grid, omissions);
                if (line != null)
                    lines.Add(line);
            }
            return new WorldPowerGridPlan(nodes, lines, omissions);
        }

        private static RegionalSite FirstSiteOfKind(IReadOnlyList<RegionalSite> sites, RegionalSiteKind kind)
        {
            foreach (var site in sites)
                if (site != null && site.Kind == kind)
                    return site;
            return null;
        }

        private static int[][] BuildEdgeCosts(List<RegionalSite> nodes, PowerRouteGrid grid, float[,] costs)
        {
            var cells = new int[nodes.Count];
            for (var i = 0; i < nodes.Count; i++)
                cells[i] = grid.CellOf(nodes[i].CenterXZ);
            var distances = new float[nodes.Count][];
            var previous = new int[nodes.Count][];
            for (var i = 0; i < nodes.Count; i++)
                Dijkstra(grid, cells[i], out distances[i], out previous[i]);
            for (var i = 0; i < nodes.Count; i++)
            for (var j = i + 1; j < nodes.Count; j++)
            {
                var cost = Mathf.Min(distances[i][cells[j]], distances[j][cells[i]]);
                costs[i, j] = cost;
                costs[j, i] = cost;
            }
            return previous;
        }

        private static List<GridEdge> BuildSpanningTree(List<RegionalSite> nodes, float[,] costs, List<string> omissions)
        {
            var count = nodes.Count;
            var inTree = new bool[count];
            var best = new float[count];
            var parent = new int[count];
            for (var i = 0; i < count; i++)
            {
                best[i] = float.PositiveInfinity;
                parent[i] = -1;
            }
            var edges = new List<GridEdge>(Mathf.Max(0, count - 1));
            if (count == 0)
                return edges;

            inTree[0] = true;
            RelaxTreeEdges(0, inTree, costs, best, parent);
            for (var step = 1; step < count; step++)
            {
                var next = NextTreeNode(inTree, best);
                if (next < 0)
                    break;
                inTree[next] = true;
                edges.Add(new GridEdge(parent[next], next));
                RelaxTreeEdges(next, inTree, costs, best, parent);
            }
            for (var i = 0; i < count; i++)
                if (!inTree[i])
                    omissions.Add("unreached " + nodes[i].Id);
            return edges;
        }

        private static void RelaxTreeEdges(int from, bool[] inTree, float[,] costs, float[] best, int[] parent)
        {
            for (var i = 0; i < best.Length; i++)
            {
                if (inTree[i] || costs[from, i] >= best[i])
                    continue;
                best[i] = costs[from, i];
                parent[i] = from;
            }
        }

        private static int NextTreeNode(bool[] inTree, float[] best)
        {
            var next = -1;
            for (var i = 0; i < best.Length; i++)
            {
                if (inTree[i] || float.IsPositiveInfinity(best[i]))
                    continue;
                if (next < 0 || best[i] < best[next])
                    next = i;
            }
            return next;
        }

        private static WorldPowerLine BuildPowerLine(in RegionalSiteContext context,
            IReadOnlyList<RegionalSite> regionalSites, RegionalSite from, RegionalSite to, int[] parentPrev,
            PowerRouteGrid grid, List<string> omissions)
        {
            var a = from.CenterXZ;
            var b = to.CenterXZ;
            var cells = RoutePath(grid, parentPrev, grid.CellOf(b));
            if (cells.Count == 0)
            {
                omissions.Add("noroute " + from.Id + "-" + to.Id);
                return null;
            }
            var polyline = SimplifyRoute(grid, a, b, cells);
            var pylons = new List<Vector3>();
            for (var i = 1; i < polyline.Count; i++)
            {
                AddLegPylons(in context, regionalSites, polyline[i - 1], polyline[i], pylons);
                if (i < polyline.Count - 1)
                    TryAddAnglePylon(in context, regionalSites, polyline, i, pylons);
            }

            var span = LongestSpan(a, b, pylons, out var total);
            if (span > MaxPylonSpanMeters)
            {
                omissions.Add("span " + from.Id + "-" + to.Id + " " + Mathf.RoundToInt(span) + "m");
                return null;
            }
            return new WorldPowerLine(from.Id, to.Id, pylons, total);
        }

        private static void AddLegPylons(in RegionalSiteContext context,
            IReadOnlyList<RegionalSite> regionalSites, Vector2 a, Vector2 b, List<Vector3> pylons)
        {
            var length = Vector2.Distance(a, b);
            if (length < 0.001f)
                return;
            var direction = (b - a) / length;
            var perpendicular = SideOf(direction);
            var count = Mathf.Max(1, Mathf.CeilToInt(length / PylonSpacingMeters));
            for (var k = 1; k < count; k++)
            {
                var nominal = a + (b - a) * (k / (float)count);
                if (TryPlacePylon(in context, regionalSites, nominal, direction, perpendicular, out var pylon))
                    pylons.Add(pylon);
            }
        }

        private static void TryAddAnglePylon(in RegionalSiteContext context,
            IReadOnlyList<RegionalSite> regionalSites, List<Vector2> polyline, int index, List<Vector3> pylons)
        {
            var direction = polyline[index + 1] - polyline[index - 1];
            if (direction.sqrMagnitude < 0.0001f)
                return;
            direction.Normalize();
            if (TryPlacePylon(in context, regionalSites, polyline[index], direction, SideOf(direction), out var pylon))
                pylons.Add(pylon);
        }

        private static float LongestSpan(Vector2 a, Vector2 b, List<Vector3> pylons, out float total)
        {
            var previous = a;
            var longest = 0f;
            total = 0f;
            foreach (var pylon in pylons)
            {
                var point = new Vector2(pylon.x, pylon.z);
                var distance = Vector2.Distance(previous, point);
                longest = Mathf.Max(longest, distance);
                total += distance;
                previous = point;
            }
            var last = Vector2.Distance(previous, b);
            total += last;
            return Mathf.Max(longest, last);
        }

        private static bool TryPlacePylon(in RegionalSiteContext context,
            IReadOnlyList<RegionalSite> regionalSites, Vector2 nominal, Vector2 direction, Vector2 perpendicular,
            out Vector3 pylon)
        {
            foreach (var offset in PylonOffsets)
            {
                var point = nominal + direction * offset.x + perpendicular * offset.y;
                if (!PylonClear(in context, regionalSites, point))
                    continue;
                pylon = new Vector3(point.x, HeightAt(in context, point), point.y);
                return true;
            }
            pylon = default;
            return false;
        }

        private static bool PylonClear(in RegionalSiteContext context, IReadOnlyList<RegionalSite> regionalSites,
            Vector2 point)
        {
            if (!IsDry(in context, point, 6f) ||
                InsideCityFootprint(context.Sites, point, PylonCityClearance) ||
                !ClearsRoadsAtPylon(in context, point) ||
                !ClearsRailAtPylon(in context, point))
                return false;
            return ServiceSiteHasSpace(regionalSites, point, 12f, RegionalSiteKind.Substation);
        }

        private static bool ClearsRoadsAtPylon(in RegionalSiteContext context, Vector2 point)
        {
            for (var i = 0; i < context.Roads.Count; i++)
            {
                var road = context.Roads[i];
                if (road?.pointsXZ is not { Count: >= 2 } ||
                    !BoundsContain(context.ShoreRoadBounds[i], point, 40f))
                    continue;
                var clearance = road.widthMeters * 0.5f + 12f;
                for (var j = 1; j < road.pointsXZ.Count; j++)
                    if (CampDistanceToSegmentSq(point, road.pointsXZ[j - 1], road.pointsXZ[j]) <= clearance * clearance)
                        return false;
            }
            return true;
        }

        private static bool ClearsRailAtPylon(in RegionalSiteContext context, Vector2 point)
        {
            if (context.Railway == null)
                return true;
            var links = context.Railway.Links;
            for (var i = 0; i < links.Count; i++)
            {
                if (!BoundsContain(context.ShoreRailBounds[i], point, 40f))
                    continue;
                var line = links[i].Centerline;
                for (var j = 1; j < line.Count; j++)
                {
                    var a = new Vector2(line[j - 1].x, line[j - 1].z);
                    var b = new Vector2(line[j].x, line[j].z);
                    if (CampDistanceToSegmentSq(point, a, b) <= 225f)
                        return false;
                }
            }
            return true;
        }

        private static bool InsideCityFootprint(WorldSitePlan sites, Vector2 point, float clearance,
            float reachScale = TownReachScale)
        {
            foreach (var city in sites.CitySites)
            {
                if (city == null)
                    continue;
                var offset = point - city.CenterXZ;
                if (Mathf.Abs(offset.x) <= city.HalfWidthMeters * reachScale + clearance &&
                    Mathf.Abs(offset.y) <= city.HalfDepthMeters * reachScale + clearance)
                    return true;
            }
            return false;
        }

        private static bool BoundsContain(Rect bounds, Vector2 point, float clearance) =>
            point.x >= bounds.xMin - clearance && point.x <= bounds.xMax + clearance &&
            point.y >= bounds.yMin - clearance && point.y <= bounds.yMax + clearance;

        private static Vector2[] BuildPylonOffsets()
        {
            var along = new[] { 0f, 40f, -40f, 80f, -80f, 120f, -120f };
            var perp = new[] { 0f, 30f, -30f, 60f, -60f };
            var offsets = new Vector2[along.Length * perp.Length];
            var index = 0;
            foreach (var a in along)
            foreach (var p in perp)
                offsets[index++] = new Vector2(a, p);
            // Stable insertion sort by |along| + |perp|: the listed order breaks ties.
            for (var i = 1; i < offsets.Length; i++)
            {
                var current = offsets[i];
                var j = i - 1;
                for (; j >= 0 && OffsetRank(offsets[j]) > OffsetRank(current); j--)
                    offsets[j + 1] = offsets[j];
                offsets[j + 1] = current;
            }
            return offsets;
        }

        private static float OffsetRank(Vector2 offset) => Mathf.Abs(offset.x) + Mathf.Abs(offset.y);

        public static void PublishPowerGrid(WorldPowerGridPlan plan)
        {
            if (plan == null || !WorldFeatureExport.Enabled)
                return;

            var json = new StringBuilder(1 << 12);
            var pylonCount = 0;
            var length = 0f;
            json.Append("{\"nodes\":[");
            for (var i = 0; i < plan.Nodes.Count; i++)
            {
                if (i > 0)
                    json.Append(',');
                var node = plan.Nodes[i];
                json.Append("{\"id\":\"").Append(node.Id).Append("\",\"kind\":\"").Append(node.Kind.ToString())
                    .Append("\",\"center\":[").Append(Number(node.CenterXZ.x)).Append(',')
                    .Append(Number(node.CenterXZ.y)).Append("]}");
            }
            json.Append("],\"lines\":[");
            for (var i = 0; i < plan.Lines.Count; i++)
            {
                if (i > 0)
                    json.Append(',');
                AppendPowerLine(json, plan.Lines[i], ref pylonCount);
                length += plan.Lines[i].LengthMeters;
            }
            json.Append("],\"omissions\":[");
            for (var i = 0; i < plan.Omissions.Count; i++)
            {
                if (i > 0)
                    json.Append(',');
                json.Append('"').Append(Escape(plan.Omissions[i])).Append('"');
            }
            json.Append("],\"pylonCount\":").Append(pylonCount)
                .Append(",\"lineLengthMeters\":").Append(Number(length)).Append('}');
            WorldFeatureExport.Write("w17_power", json.ToString());
        }

        private static void AppendPowerLine(StringBuilder json, WorldPowerLine line, ref int pylonCount)
        {
            json.Append("{\"from\":\"").Append(line.FromSiteId).Append("\",\"to\":\"").Append(line.ToSiteId)
                .Append("\",\"length\":").Append(Number(line.LengthMeters)).Append(",\"pylons\":[");
            for (var i = 0; i < line.Pylons.Count; i++)
            {
                if (i > 0)
                    json.Append(',');
                var pylon = line.Pylons[i];
                json.Append('[').Append(Number(pylon.x)).Append(',').Append(Number(pylon.y)).Append(',')
                    .Append(Number(pylon.z)).Append(']');
            }
            pylonCount += line.Pylons.Count;
            json.Append("]}");
        }

        private static string Number(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);

        private static string Escape(string value) =>
            string.IsNullOrEmpty(value) ? string.Empty : value.Replace("\\", "\\\\").Replace("\"", "\\\"");

        private readonly struct GridEdge
        {
            public readonly int Parent;
            public readonly int Child;

            public GridEdge(int parent, int child)
            {
                Parent = parent;
                Child = child;
            }
        }
    }
}
