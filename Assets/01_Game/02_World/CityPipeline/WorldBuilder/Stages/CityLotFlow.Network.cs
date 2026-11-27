using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // After the pad trim and the shore streets, a town can still be several street islands. Link
    // each island to the main one with the shortest dry, grade-legal street, or remove it.
    public static partial class CityLotFlow
    {
        private const float LinkMaxMeters = 450f;
        private const float LinkMaxGrade = 0.25f;
        private const float LinkMaxRelief = 0.30f;
        private const float LinkMaxBridgeMeters = 170f;
        private const float JoinSegmentCellMeters = 30f;

        private static void JoinStreetComponents(List<CityNamedArea> blocks, List<RoadPolyline> roads,
            TownInput input)
        {
            if (roads.Count < 2)
                return;
            var component = RoadComponents(roads, out var count);
            if (count <= 1)
                return;
            var main = LargestComponent(roads, component, count);
            var inMain = new bool[roads.Count];
            for (var r = 0; r < roads.Count; r++)
                inMain[r] = component[r] == main;

            var drop = new bool[count];
            var links = new List<(Vector2 A, Vector2 B, bool Bridge)>();
            var pending = new List<int>(count);
            var memo = new LinkMemo();
            for (var c = 0; c < count; c++)
                if (c != main)
                    pending.Add(c);
            // Shortest link first: a group joins through its nearest neighbour, whatever its place in the list.
            while (pending.Count > 0)
            {
                var best = -1;
                var bestLength = float.MaxValue;
                Vector2 bestA = default, bestB = default;
                for (var p = 0; p < pending.Count; p++)
                {
                    if (!memo.TryLink(blocks, roads, component, inMain, pending[p], input, out var a, out var b) ||
                        (a - b).sqrMagnitude >= bestLength)
                        continue;
                    best = p;
                    bestLength = (a - b).sqrMagnitude;
                    bestA = a;
                    bestB = b;
                }

                if (best < 0)
                    break;
                AddGridLink(blocks, links, bestA, bestB, input);
                for (var r = 0; r < roads.Count; r++)
                    if (component[r] == pending[best])
                        inMain[r] = true;
                pending.RemoveAt(best);
            }

            // A shore run that cannot reach the town has no block on its land side; it is not
            // a street, so it goes rather than sitting beside the grid as an island.
            for (var p = 0; p < pending.Count; p++)
                drop[pending[p]] = true;

            for (var r = roads.Count - 1; r >= 0; r--)
                if (drop[component[r]])
                    roads.RemoveAt(r);
            var first = roads.Count;
            for (var i = 0; i < links.Count; i++)
            {
                var road = new RoadPolyline
                {
                    id = 580000 + i, roadClass = RoadClass.Local, widthMeters = 7f,
                    isOrganicRiverBridge = links[i].Bridge, preserveWorldPath = true
                };
                road.pointsXZ.Add(links[i].A);
                road.pointsXZ.Add(links[i].B);
                roads.Add(road);
            }
            DropBlocksUnderLinks(blocks, roads, first);
            RemoveUnservedBlocks(blocks, roads);
        }

        private static int[] RoadComponents(List<RoadPolyline> roads, out int count)
        {
            var parent = new int[roads.Count];
            for (var i = 0; i < parent.Length; i++)
                parent[i] = i;
            var cells = new Dictionary<long, List<int>>();
            var segments = new List<(Vector2 A, Vector2 B, int Road)>();
            for (var r = 0; r < roads.Count; r++)
            {
                var points = roads[r].pointsXZ;
                for (var i = 1; i < points.Count; i++)
                {
                    var index = segments.Count;
                    segments.Add((points[i - 1], points[i], r));
                    AddSegment(cells, points[i - 1], points[i], index);
                }
            }

            for (var r = 0; r < roads.Count; r++)
            {
                var points = roads[r].pointsXZ;
                for (var p = 0; p < points.Count; p += Mathf.Max(1, points.Count - 1))
                {
                    foreach (var index in NearbySegments(cells, points[p]))
                    {
                        var segment = segments[index];
                        if (segment.Road == r)
                            continue;
                        if (PointSegmentDistance(points[p], segment.A, segment.B) <= 1f)
                            Union(parent, r, segment.Road);
                    }

                    if (p == points.Count - 1)
                        break;
                }
            }

            var component = new int[roads.Count];
            for (var i = 0; i < component.Length; i++)
                component[i] = Find(parent, i);
            var map = new Dictionary<int, int>();
            for (var i = 0; i < component.Length; i++)
            {
                var root = component[i];
                if (!map.TryGetValue(root, out var id))
                    map[root] = id = map.Count;
                component[i] = id;
            }

            count = map.Count;
            return component;
        }

        private static void AddSegment(Dictionary<long, List<int>> cells, Vector2 a, Vector2 b, int index)
        {
            var x0 = Mathf.FloorToInt(Mathf.Min(a.x, b.x) - 1f);
            var x1 = Mathf.FloorToInt(Mathf.Max(a.x, b.x) + 1f);
            var z0 = Mathf.FloorToInt(Mathf.Min(a.y, b.y) - 1f);
            var z1 = Mathf.FloorToInt(Mathf.Max(a.y, b.y) + 1f);
            for (var x = Mathf.FloorToInt(x0 / JoinSegmentCellMeters); x <= Mathf.FloorToInt(x1 / JoinSegmentCellMeters); x++)
            for (var z = Mathf.FloorToInt(z0 / JoinSegmentCellMeters); z <= Mathf.FloorToInt(z1 / JoinSegmentCellMeters); z++)
            {
                var key = ((long)x << 32) ^ (uint)z;
                if (!cells.TryGetValue(key, out var list))
                    cells[key] = list = new List<int>(4);
                list.Add(index);
            }
        }

        private static IEnumerable<int> NearbySegments(Dictionary<long, List<int>> cells, Vector2 point)
        {
            var x = Mathf.FloorToInt(point.x / JoinSegmentCellMeters);
            var z = Mathf.FloorToInt(point.y / JoinSegmentCellMeters);
            for (var dx = -1; dx <= 1; dx++)
            for (var dz = -1; dz <= 1; dz++)
            {
                var key = ((long)(x + dx) << 32) ^ (uint)(z + dz);
                if (cells.TryGetValue(key, out var list))
                    foreach (var index in list)
                        yield return index;
            }
        }

        private static int LargestComponent(List<RoadPolyline> roads, int[] component, int count)
        {
            var length = new float[count];
            for (var r = 0; r < roads.Count; r++)
                length[component[r]] += PolylineLength(roads[r].pointsXZ);
            var best = 0;
            for (var c = 1; c < count; c++)
                if (length[c] > length[best])
                    best = c;
            return best;
        }

        private static bool ClearLink(Vector2 a, Vector2 b, TownInput input, bool startToo = true)
        {
            var field = input.Field;
            var plan = input.Water?.SourcePlan;
            if (field?.WorldHeights == null)
                return false;
            var length = Vector2.Distance(a, b);
            var steps = Mathf.Max(1, Mathf.CeilToInt(length / 8f));
            var wet = 0f;
            for (var s = startToo ? 0 : 1; s <= steps; s++)
            {
                var point = Vector2.Lerp(a, b, s / (float)steps);
                var x = Mathf.FloorToInt((point.x - field.OriginXZ.x) / field.CellSize);
                var z = Mathf.FloorToInt((point.y - field.OriginXZ.y) / field.CellSize);
                if (!InGrid(field, x, z))
                    return false;
                var index = z * field.Width + x;
                if (field.WorldHeights[index] <= input.SeaLevel + 0.1f)
                    return false;
                var cls = plan?.WaterClass != null && index < plan.WaterClass.Length
                    ? plan.WaterClass[index]
                    : WorldWaterClass.None;
                if (cls == WorldWaterClass.Ocean || cls == WorldWaterClass.Lake)
                    return false;
                if (cls == WorldWaterClass.None && input.WaterMask != null && input.WaterMask[index] != 0)
                    return false;
                if (cls == WorldWaterClass.River)
                {
                    wet += length / steps;
                    if (wet > LinkMaxBridgeMeters)
                        return false;
                }
                else
                {
                    wet = 0f;
                }
            }

            return true;
        }

        private static List<Vector2> DryPoints(List<Vector2> points, TownInput input)
        {
            var kept = new List<Vector2>(points.Count);
            for (var i = 0; i < points.Count; i++)
            {
                var field = input.Field;
                if (field?.WorldHeights == null)
                    return points;
                var x = Mathf.FloorToInt((points[i].x - field.OriginXZ.x) / field.CellSize);
                var z = Mathf.FloorToInt((points[i].y - field.OriginXZ.y) / field.CellSize);
                if (!InGrid(field, x, z))
                    continue;
                // A bank street node may share a wet raster cell; the link's interior is checked dry.
                if (field.WorldHeights[z * field.Width + x] <= input.SeaLevel - 1f)
                    continue;
                kept.Add(points[i]);
            }

            return kept;
        }

        private static List<Vector2> ComponentPoints(List<RoadPolyline> roads, int[] component, int target,
            int limit)
        {
            var points = new List<Vector2>(limit);
            var stride = 1;
            while (true)
            {
                points.Clear();
                for (var r = 0; r < roads.Count; r++)
                    if (component[r] == target)
                        TakePoints(roads[r].pointsXZ, points, stride);
                if (points.Count <= limit || stride >= 64)
                    return points;
                stride *= 2;
            }
        }

        private static List<Vector2> MainPoints(List<RoadPolyline> roads, bool[] inMain, int limit)
        {
            var points = new List<Vector2>(limit);
            var stride = 1;
            while (true)
            {
                points.Clear();
                for (var r = 0; r < roads.Count; r++)
                    if (inMain[r])
                        TakePoints(roads[r].pointsXZ, points, stride);
                if (points.Count <= limit || stride >= 64)
                    return points;
                stride *= 2;
            }
        }

        // No cap here: a cap kept only the first points in list order, so a group linked to a far street.
        private static void TakePoints(List<Vector2> source, List<Vector2> into, int stride)
        {
            for (var i = 0; i < source.Count; i += stride)
                into.Add(source[i]);
            if (source.Count > 1 && (source.Count - 1) % stride != 0)
                into.Add(source[source.Count - 1]);
        }

        private static bool GradedLink(Vector2 a, Vector2 b, TownInput input)
        {
            var length = Vector2.Distance(a, b);
            if (length < 1f || length > LinkMaxMeters)
                return false;
            var field = input.Field;
            if (field?.WorldHeights == null)
                return false;
            var plan = input.Water?.SourcePlan;
            var steps = Mathf.Max(1, Mathf.CeilToInt(length / 8f));
            var low = float.MaxValue;
            var high = float.MinValue;
            var wet = 0f;
            var longestWet = 0f;
            for (var s = 0; s <= steps; s++)
            {
                var point = Vector2.Lerp(a, b, s / (float)steps);
                var x = Mathf.FloorToInt((point.x - field.OriginXZ.x) / field.CellSize);
                var z = Mathf.FloorToInt((point.y - field.OriginXZ.y) / field.CellSize);
                if (!InGrid(field, x, z))
                    return false;
                var index = z * field.Width + x;
                var height = field.WorldHeights[index];
                var end = s == 0 || s == steps;
                if (end)
                {
                    // A shore-street node may sit on the waterline cell; the rest of the link must not.
                    if (height <= input.SeaLevel - 1f)
                        return false;
                    low = Mathf.Min(low, height);
                    high = Mathf.Max(high, height);
                    continue;
                }

                if (height <= input.SeaLevel + 0.1f)
                    return false;
                var cls = plan?.WaterClass != null && index < plan.WaterClass.Length
                    ? plan.WaterClass[index]
                    : WorldWaterClass.None;
                if (cls == WorldWaterClass.Ocean || cls == WorldWaterClass.Lake)
                    return false;
                if (cls == WorldWaterClass.None && input.WaterMask != null && input.WaterMask[index] != 0)
                    return false;
                if (cls == WorldWaterClass.River)
                {
                    wet += length / steps;
                    longestWet = Mathf.Max(longestWet, wet);
                    if (longestWet > LinkMaxBridgeMeters)
                        return false;
                }
                else
                {
                    wet = 0f;
                }

                low = Mathf.Min(low, height);
                high = Mathf.Max(high, height);
            }

            return Mathf.Abs(high - low) / length <= LinkMaxRelief &&
                   Mathf.Abs(field.WorldHeights[CellIndex(field, a)] -
                             field.WorldHeights[CellIndex(field, b)]) / length <= LinkMaxGrade;
        }

        private static int CellIndex(LandformField field, Vector2 point)
        {
            var x = Mathf.Clamp(Mathf.FloorToInt((point.x - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            var z = Mathf.Clamp(Mathf.FloorToInt((point.y - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            return z * field.Width + x;
        }

        private static bool LinkNeedsBridge(Vector2 a, Vector2 b, TownInput input)
        {
            var field = input.Field;
            var plan = input.Water?.SourcePlan;
            if (field?.WorldHeights == null || plan?.WaterClass == null)
                return false;
            var steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / 8f));
            for (var s = 0; s <= steps; s++)
            {
                var point = Vector2.Lerp(a, b, s / (float)steps);
                var x = Mathf.FloorToInt((point.x - field.OriginXZ.x) / field.CellSize);
                var z = Mathf.FloorToInt((point.y - field.OriginXZ.y) / field.CellSize);
                if (!InGrid(field, x, z))
                    continue;
                var index = z * field.Width + x;
                if (index < plan.WaterClass.Length && plan.WaterClass[index] == WorldWaterClass.River)
                    return true;
            }

            return false;
        }

        private static void RemoveUnservedBlocks(List<CityNamedArea> blocks, List<RoadPolyline> roads)
        {
            for (var b = blocks.Count - 1; b >= 0; b--)
            {
                if (BlockHasRoad(blocks[b], roads, 25f))
                    continue;
                blocks.RemoveAt(b);
            }
        }

        private static bool BlockHasRoad(CityNamedArea block, List<RoadPolyline> roads, float reach)
        {
            for (var r = 0; r < roads.Count; r++)
                if (RoadReachesBlock(block, roads[r], reach))
                    return true;
            return false;
        }

        private static bool BlockHasRoad(CityNamedArea block, List<RoadPolyline> roads, int onlyRoad, float reach) =>
            onlyRoad >= 0 && onlyRoad < roads.Count && RoadReachesBlock(block, roads[onlyRoad], reach);

        private static bool RoadReachesBlock(CityNamedArea block, RoadPolyline road, float reach)
        {
            var bounds = block.boundsXZ;
            var points = road.pointsXZ;
            for (var i = 1; i < points.Count; i++)
            {
                var segment = Rect.MinMaxRect(
                    Mathf.Min(points[i - 1].x, points[i].x), Mathf.Min(points[i - 1].y, points[i].y),
                    Mathf.Max(points[i - 1].x, points[i].x), Mathf.Max(points[i - 1].y, points[i].y));
                if (!Expanded(segment, reach).Overlaps(bounds))
                    continue;
                for (var s = 0; s <= 4; s++)
                {
                    var point = Vector2.Lerp(points[i - 1], points[i], s / 4f);
                    if (PointSegmentDistance(point, new Vector2(bounds.xMin, bounds.yMin),
                            new Vector2(bounds.xMin, bounds.yMax)) <= reach ||
                        PointSegmentDistance(point, new Vector2(bounds.xMax, bounds.yMin),
                            new Vector2(bounds.xMax, bounds.yMax)) <= reach ||
                        PointSegmentDistance(point, new Vector2(bounds.xMin, bounds.yMin),
                            new Vector2(bounds.xMax, bounds.yMin)) <= reach ||
                        PointSegmentDistance(point, new Vector2(bounds.xMin, bounds.yMax),
                            new Vector2(bounds.xMax, bounds.yMax)) <= reach)
                        return true;
                }
            }

            return false;
        }

        private static float PolylineLength(List<Vector2> points)
        {
            var length = 0f;
            for (var i = 1; i < points.Count; i++)
                length += Vector2.Distance(points[i - 1], points[i]);
            return length;
        }

        private static int Find(int[] parent, int index)
        {
            while (parent[index] != index)
            {
                parent[index] = parent[parent[index]];
                index = parent[index];
            }

            return index;
        }

        private static void Union(int[] parent, int a, int b)
        {
            a = Find(parent, a);
            b = Find(parent, b);
            if (a != b)
                parent[b] = a;
        }
    }
}
