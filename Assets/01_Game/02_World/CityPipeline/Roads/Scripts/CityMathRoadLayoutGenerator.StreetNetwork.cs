using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    // Final street-network pass: a street centreline may only run in the gap between blocks, and every
    // street joins one component. Both are geometry fixes on the emitted street set; blocks and lots
    // are untouched, so the town keeps its buildings.
    public static partial class CityMathRoadLayoutGenerator
    {
        private const float StreetBlockGuardMeters = 1.2f;
        private const float StreetConnectMaxMeters = 320f;
        private const float StreetJoinTouchMeters = 4f;
        private const float StreetConnectSampleMeters = 4f;
        private const int MaxStreetConnectors = 24;

        private static void FinishOrganicStreetNetwork(OrganicStreetLayout streets,
            CityMathRoadLayout layout, CityMathRoadLayoutResolved resolved,
            InlandWaterFootprintPlan water, float width)
        {
            if (streets == null || streets.DetailStreets.Count + streets.Streets.Count == 0)
                return;
            FlattenOrganicStreets(streets, width);
            CutBlocksAgainstStreets(streets);
            ConnectStreetComponents(streets, water, width);
            CleanOrganicMacroTopology(streets);
            CutBlocksAgainstStreets(streets);
        }

        private static void FlattenOrganicStreets(OrganicStreetLayout streets, float width)
        {
            foreach (var street in streets.Streets)
                streets.DetailStreets.Add(new RoadPolyline
                {
                    roadClass = RoadClass.Local,
                    widthMeters = width,
                    pointsXZ = new List<Vector2> { street.Start, street.End }
                });
            streets.Streets.Clear();
        }

        // -------------------------------------------------------------------
        // One connected network per town
        // -------------------------------------------------------------------

        private static void ConnectStreetComponents(OrganicStreetLayout streets,
            InlandWaterFootprintPlan water, float width)
        {
            var blocks = new BlockFaceIndex(streets.Blocks);
            var plan = water?.SourcePlan;
            var tried = new HashSet<long>();
            for (int attempt = 0, added = 0; attempt < 48 && added < MaxStreetConnectors; attempt++)
            {
                if (!TryFindClosestComponents(streets.DetailStreets, tried, out var from, out var to, out var gap) ||
                    gap > StreetConnectMaxMeters)
                    return;

                var connector = ResolveConnector(from, to, blocks, plan);
                if (connector == null || !ConnectorWaterOk(connector, plan, out var bridge))
                {
                    tried.Add(PointKey(from));
                    continue;
                }

                streets.DetailStreets.Add(new RoadPolyline
                {
                    id = 850000 + added,
                    roadClass = RoadClass.Local,
                    widthMeters = width,
                    preserveWorldPath = true,
                    isOrganicRiverBridge = bridge,
                    pointsXZ = connector
                });
                added++;
            }
        }

        private static bool TryFindClosestComponents(List<RoadPolyline> roads,
            HashSet<long> tried, out Vector2 from, out Vector2 to, out float gap)
        {
            from = to = default;
            gap = float.PositiveInfinity;
            var components = BuildRoadComponents(roads);
            if (components.Count < 2)
                return false;
            var main = 0;
            for (var i = 1; i < components.Count; i++)
                if (components[i].Length > components[main].Length)
                    main = i;
            var mainSegments = components[main].Segments;
            var grid = new Dictionary<long, List<int>>();
            for (var i = 0; i < mainSegments.Count; i++)
            {
                var min = Vector2.Min(mainSegments[i].A, mainSegments[i].B);
                var max = Vector2.Max(mainSegments[i].A, mainSegments[i].B);
                var x0 = Mathf.FloorToInt(min.x / 128f);
                var x1 = Mathf.FloorToInt(max.x / 128f);
                var z0 = Mathf.FloorToInt(min.y / 128f);
                var z1 = Mathf.FloorToInt(max.y / 128f);
                for (var x = x0; x <= x1; x++)
                for (var z = z0; z <= z1; z++)
                {
                    var key = ((long)x << 32) ^ (uint)z;
                    if (!grid.TryGetValue(key, out var list))
                        grid[key] = list = new List<int>(4);
                    list.Add(i);
                }
            }

            for (var c = 0; c < components.Count; c++)
            {
                if (c == main)
                    continue;
                foreach (var segment in components[c].Segments)
                {
                    ConsiderConnect(segment.A, mainSegments, grid, tried, ref gap, ref from, ref to);
                    ConsiderConnect(segment.B, mainSegments, grid, tried, ref gap, ref from, ref to);
                }
            }

            return !float.IsPositiveInfinity(gap);
        }

        private static void ConsiderConnect(Vector2 point, List<(Vector2 A, Vector2 B)> targets,
            Dictionary<long, List<int>> grid, HashSet<long> tried,
            ref float gap, ref Vector2 from, ref Vector2 to)
        {
            if (tried.Contains(PointKey(point)))
                return;
            var gx = Mathf.FloorToInt(point.x / 128f);
            var gz = Mathf.FloorToInt(point.y / 128f);
            for (var x = gx - 3; x <= gx + 3; x++)
            for (var z = gz - 3; z <= gz + 3; z++)
            {
                if (!grid.TryGetValue(((long)x << 32) ^ (uint)z, out var list))
                    continue;
                foreach (var index in list)
                {
                    var target = targets[index];
                    ConsiderEndpoint(point, target.A, ref gap, ref from, ref to);
                    ConsiderEndpoint(point, target.B, ref gap, ref from, ref to);
                }
            }
        }

        private static void ConsiderEndpoint(Vector2 point, Vector2 target,
            ref float gap, ref Vector2 from, ref Vector2 to)
        {
            var distance = Vector2.Distance(point, target);
            if (distance >= gap)
                return;
            gap = distance;
            from = point;
            to = target;
        }

        private static long PointKey(Vector2 point) =>
            ((long)Mathf.RoundToInt(point.x) << 32) ^ (uint)Mathf.RoundToInt(point.y);

        private static List<RoadComponent> BuildRoadComponents(List<RoadPolyline> roads)
        {
            var segments = new List<(Vector2 A, Vector2 B, int Road)>();
            for (var r = 0; r < roads.Count; r++)
            {
                var points = roads[r].pointsXZ;
                if (points == null)
                    continue;
                for (var i = 1; i < points.Count; i++)
                    segments.Add((points[i - 1], points[i], r));
            }

            var dsu = new int[segments.Count];
            for (var i = 0; i < dsu.Length; i++)
                dsu[i] = i;
            var grid = new Dictionary<long, List<int>>();
            for (var i = 0; i < segments.Count; i++)
            {
                var min = Vector2.Min(segments[i].A, segments[i].B);
                var max = Vector2.Max(segments[i].A, segments[i].B);
                var x0 = Mathf.FloorToInt(min.x / 48f);
                var x1 = Mathf.FloorToInt(max.x / 48f);
                var z0 = Mathf.FloorToInt(min.y / 48f);
                var z1 = Mathf.FloorToInt(max.y / 48f);
                for (var x = x0; x <= x1; x++)
                for (var z = z0; z <= z1; z++)
                {
                    var key = ((long)x << 32) ^ (uint)z;
                    if (!grid.TryGetValue(key, out var list))
                        grid[key] = list = new List<int>(4);
                    list.Add(i);
                }
            }

            for (var key = 0; key < segments.Count; key++)
            {
                var min = Vector2.Min(segments[key].A, segments[key].B) - Vector2.one * StreetJoinTouchMeters;
                var max = Vector2.Max(segments[key].A, segments[key].B) + Vector2.one * StreetJoinTouchMeters;
                var gx0 = Mathf.FloorToInt(min.x / 48f);
                var gx1 = Mathf.FloorToInt(max.x / 48f);
                var gz0 = Mathf.FloorToInt(min.y / 48f);
                var gz1 = Mathf.FloorToInt(max.y / 48f);
                for (var gx = gx0; gx <= gx1; gx++)
                for (var gz = gz0; gz <= gz1; gz++)
                {
                    if (!grid.TryGetValue(((long)gx << 32) ^ (uint)gz, out var list))
                        continue;
                    foreach (var other in list)
                        if (other > key && SegmentsJoin(segments[key], segments[other]))
                            Union(dsu, key, other);
                }
            }

            var byRoot = new Dictionary<int, RoadComponent>();
            for (var i = 0; i < segments.Count; i++)
            {
                var root = Find(dsu, i);
                if (!byRoot.TryGetValue(root, out var component))
                    byRoot[root] = component = new RoadComponent();
                var length = Vector2.Distance(segments[i].A, segments[i].B);
                component.Length += length;
                component.Segments.Add((segments[i].A, segments[i].B));
            }

            return new List<RoadComponent>(byRoot.Values);
        }

        private static bool SegmentsJoin((Vector2 A, Vector2 B, int Road) first,
            (Vector2 A, Vector2 B, int Road) second)
        {
            if (first.Road == second.Road)
                return true;
            if (Vector2.Distance(first.A, second.A) <= StreetJoinTouchMeters ||
                Vector2.Distance(first.A, second.B) <= StreetJoinTouchMeters ||
                Vector2.Distance(first.B, second.A) <= StreetJoinTouchMeters ||
                Vector2.Distance(first.B, second.B) <= StreetJoinTouchMeters)
                return true;
            if (PointSegmentDistance(first.A, second.A, second.B) <= StreetJoinTouchMeters ||
                PointSegmentDistance(first.B, second.A, second.B) <= StreetJoinTouchMeters ||
                PointSegmentDistance(second.A, first.A, first.B) <= StreetJoinTouchMeters ||
                PointSegmentDistance(second.B, first.A, first.B) <= StreetJoinTouchMeters)
                return true;
            return ProperCross(first.A, first.B, second.A, second.B);
        }

        private static bool ProperCross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            var o1 = Orient(a, b, c);
            var o2 = Orient(a, b, d);
            var o3 = Orient(c, d, a);
            var o4 = Orient(c, d, b);
            return o1 * o2 < -1e-6f && o3 * o4 < -1e-6f;
        }

        private static float Orient(Vector2 a, Vector2 b, Vector2 c) =>
            (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);

        private static int Find(int[] dsu, int index)
        {
            while (dsu[index] != index)
            {
                dsu[index] = dsu[dsu[index]];
                index = dsu[index];
            }

            return index;
        }

        private static void Union(int[] dsu, int a, int b)
        {
            a = Find(dsu, a);
            b = Find(dsu, b);
            if (a != b)
                dsu[b] = a;
        }

        // -------------------------------------------------------------------
        // Connector route: straight if clear, else around the blocking block
        // -------------------------------------------------------------------

        private static List<Vector2> ResolveConnector(Vector2 from, Vector2 to, BlockFaceIndex blocks,
            HydrologyPlan water)
        {
            if (!ConnectorCrossesBlock(from, to, blocks))
                return ConnectorWaterOk(new List<Vector2> { from, to }, water, out _)
                    ? new List<Vector2> { from, to }
                    : null;

            var blocking = blocks.BlockingBounds(from, to);
            if (blocking is { } bounds)
            {
                var margin = 8f;
                var corners = new[]
                {
                    new Vector2(bounds.xMin - margin, bounds.yMin - margin),
                    new Vector2(bounds.xMax + margin, bounds.yMin - margin),
                    new Vector2(bounds.xMax + margin, bounds.yMax + margin),
                    new Vector2(bounds.xMin - margin, bounds.yMax + margin)
                };
                var best = float.PositiveInfinity;
                List<Vector2> route = null;
                foreach (var corner in corners)
                {
                    if (ConnectorCrossesBlock(from, corner, blocks) ||
                        ConnectorCrossesBlock(corner, to, blocks))
                        continue;
                    var length = Vector2.Distance(from, corner) + Vector2.Distance(corner, to);
                    if (length >= best)
                        continue;
                    best = length;
                    route = new List<Vector2> { from, corner, to };
                }

                if (route != null)
                    return ConnectorWaterOk(route, water, out _) ? route : null;
            }

            return null;
        }

        private static bool ConnectorCrossesBlock(Vector2 from, Vector2 to, BlockFaceIndex blocks)
        {
            var length = Vector2.Distance(from, to);
            var steps = Mathf.Max(1, Mathf.CeilToInt(length / StreetConnectSampleMeters));
            for (var s = 0; s <= steps; s++)
                if (blocks.ContainsInterior(Vector2.Lerp(from, to, s / (float)steps)))
                    return true;
            return false;
        }

        private static bool ConnectorWaterOk(List<Vector2> points, HydrologyPlan water, out bool bridge)
        {
            bridge = false;
            if (water?.WaterClass == null)
                return true;
            var inlandWet = 0f;
            for (var i = 1; i < points.Count; i++)
            {
                var a = points[i - 1];
                var b = points[i];
                var steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / 4f));
                for (var s = 0; s <= steps; s++)
                {
                    var point = Vector2.Lerp(a, b, s / (float)steps);
                    var x = Mathf.FloorToInt((point.x - water.OriginXZ.x) / water.CellSizeMeters);
                    var z = Mathf.FloorToInt((point.y - water.OriginXZ.y) / water.CellSizeMeters);
                    if (x < 0 || z < 0 || x >= water.Width || z >= water.Height)
                        continue;
                    var cls = water.WaterClass[water.Index(x, z)];
                    if (cls == WorldWaterClass.Ocean)
                        return false;
                    if (cls == WorldWaterClass.River || cls == WorldWaterClass.Lake)
                        inlandWet += Vector2.Distance(a, b) / (steps + 1);
                }
            }

            if (inlandWet > 150f)
                return false;
            bridge = inlandWet > 1f;
            return true;
        }

        // -------------------------------------------------------------------
        // Spatial block index
        // -------------------------------------------------------------------

        private sealed class BlockFaceIndex
        {
            private const float CellMeters = 64f;
            private readonly List<List<Vector2>> _outlines = new();
            private readonly List<Rect> _bounds = new();
            private readonly Dictionary<long, List<int>> _cells = new();

            public BlockFaceIndex(List<OrganicStreetBlock> blocks)
            {
                if (blocks == null)
                    return;
                for (var i = 0; i < blocks.Count; i++)
                {
                    var outline = blocks[i].Outline;
                    if (outline == null || outline.Count < 3)
                        continue;
                    var bounds = CityNamedAreaPolygonUtility.ComputeBounds(outline);
                    var index = _outlines.Count;
                    _outlines.Add(outline);
                    _bounds.Add(bounds);
                    var x0 = Mathf.FloorToInt((bounds.xMin - 1f) / CellMeters);
                    var x1 = Mathf.FloorToInt((bounds.xMax + 1f) / CellMeters);
                    var z0 = Mathf.FloorToInt((bounds.yMin - 1f) / CellMeters);
                    var z1 = Mathf.FloorToInt((bounds.yMax + 1f) / CellMeters);
                    for (var x = x0; x <= x1; x++)
                    for (var z = z0; z <= z1; z++)
                    {
                        var key = ((long)x << 32) ^ (uint)z;
                        if (!_cells.TryGetValue(key, out var list))
                            _cells[key] = list = new List<int>(4);
                        list.Add(index);
                    }
                }
            }

            public int Count => _outlines.Count;

            public bool ContainsInterior(Vector2 point)
            {
                var key = ((long)Mathf.FloorToInt(point.x / CellMeters) << 32) ^
                          (uint)Mathf.FloorToInt(point.y / CellMeters);
                if (!_cells.TryGetValue(key, out var list))
                    return false;
                foreach (var index in list)
                {
                    if (!_bounds[index].Contains(point) ||
                        !CityNamedAreaPolygonUtility.ContainsPoint(_outlines[index], point))
                        continue;
                    if (DistanceToOutline(_outlines[index], point) > StreetBlockGuardMeters)
                        return true;
                }

                return false;
            }

            public Rect? BlockingBounds(Vector2 from, Vector2 to)
            {
                var length = Vector2.Distance(from, to);
                var steps = Mathf.Max(1, Mathf.CeilToInt(length / StreetConnectSampleMeters));
                for (var s = 0; s <= steps; s++)
                {
                    var point = Vector2.Lerp(from, to, s / (float)steps);
                    var key = ((long)Mathf.FloorToInt(point.x / CellMeters) << 32) ^
                              (uint)Mathf.FloorToInt(point.y / CellMeters);
                    if (!_cells.TryGetValue(key, out var list))
                        continue;
                    foreach (var index in list)
                        if (_bounds[index].Contains(point) &&
                            CityNamedAreaPolygonUtility.ContainsPoint(_outlines[index], point))
                            return _bounds[index];
                }

                return null;
            }

            private static float DistanceToOutline(List<Vector2> outline, Vector2 point)
            {
                var best = float.PositiveInfinity;
                for (var i = 0; i < outline.Count; i++)
                    best = Mathf.Min(best, PointSegmentDistance(point, outline[i],
                        outline[(i + 1) % outline.Count]));
                return best;
            }
        }

        private sealed class RoadComponent
        {
            public float Length;
            public List<(Vector2 A, Vector2 B)> Segments { get; } = new();
        }

    }
}
