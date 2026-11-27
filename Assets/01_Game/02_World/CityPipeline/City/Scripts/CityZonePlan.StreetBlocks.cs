using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    public sealed partial class CityZonePlan
    {
        private const int BlockScale = 3;
        private const float MinBlockHectares = 0.3f;
        private const float MaxBlockHectares = 6f;
        private const float MinIndustrialWidth = 25f;

        /// <summary>Blocks are the dry house-zone faces between streets, rasterised 3x finer than the plan.</summary>
        private void BuildBlocks(OrganicStreetNet net, List<List<Vector2>> lines)
        {
            var width = _cols * BlockScale;
            var height = _rows * BlockScale;
            var fineCell = _cell / BlockScale;
            var hectare = fineCell * fineCell / 10000f;
            var streets = RasterLines(lines, BlockScale);
            var free = new bool[streets.Length];
            var landCells = 0;
            for (var z = 0; z < height; z++)
            for (var x = 0; x < width; x++)
            {
                var i = z * width + x;
                free[i] = !streets[i] && IsHouseZone(_zone[(z / BlockScale) * _cols + x / BlockScale]);
                if (free[i])
                    landCells++;
            }

            if (landCells == 0)
                return;
            var seen = new bool[free.Length];
            var parts = new List<List<int>>();
            for (var start = 0; start < free.Length; start++)
            {
                if (!free[start] || seen[start])
                    continue;
                var face = FloodFace(free, seen, start, width);
                SplitFace(face, width, height, hectare, parts);
            }

            for (var p = 0; p < parts.Count; p++)
            {
                var area = parts[p].Count * hectare;
                if (area < MinBlockHectares || area > MaxBlockHectares)
                    continue;
                AddBlock(net, parts[p], width, height, fineCell, area);
            }
        }

        private static bool IsHouseZone(CityZoneKind zone) => zone switch
        {
            CityZoneKind.Core or CityZoneKind.Mixed or CityZoneKind.Commercial or CityZoneKind.Industry
                or CityZoneKind.Port or CityZoneKind.Dense or CityZoneKind.Low or CityZoneKind.Terraced
                or CityZoneKind.Civic => true,
            _ => false
        };

        private static List<int> FloodFace(bool[] free, bool[] seen, int start, int width)
        {
            var face = new List<int>();
            var stack = new Stack<int>();
            stack.Push(start);
            seen[start] = true;
            while (stack.Count > 0)
            {
                var i = stack.Pop();
                face.Add(i);
                var x = i % width;
                var z = i / width;
                Visit(i - width, z > 0);
                Visit(i + width, z < free.Length / width - 1);
                Visit(i - 1, x > 0);
                Visit(i + 1, x < width - 1);

                void Visit(int next, bool ok)
                {
                    if (!ok || !free[next] || seen[next])
                        return;
                    seen[next] = true;
                    stack.Push(next);
                }
            }

            return face;
        }

        /// <summary>Faces over 6 ha are halved along their longer axis until each part fits.</summary>
        private void SplitFace(List<int> cells, int width, int height, float hectare, List<List<int>> parts)
        {
            if (cells.Count * hectare <= MaxBlockHectares)
            {
                parts.Add(cells);
                return;
            }

            var minX = width;
            var maxX = 0;
            var minZ = height;
            var maxZ = 0;
            for (var i = 0; i < cells.Count; i++)
            {
                var x = cells[i] % width;
                var z = cells[i] / width;
                minX = Mathf.Min(minX, x);
                maxX = Mathf.Max(maxX, x);
                minZ = Mathf.Min(minZ, z);
                maxZ = Mathf.Max(maxZ, z);
            }

            var cutX = maxX - minX >= maxZ - minZ;
            var cut = cutX ? (minX + maxX) / 2 : (minZ + maxZ) / 2;
            var first = new List<int>();
            var second = new List<int>();
            for (var i = 0; i < cells.Count; i++)
            {
                var at = cutX ? cells[i] % width : cells[i] / width;
                (at < cut ? first : second).Add(cells[i]);
            }

            if (first.Count == 0 || second.Count == 0)
            {
                parts.Add(cells);
                return;
            }

            SplitFace(first, width, height, hectare, parts);
            SplitFace(second, width, height, hectare, parts);
        }

        private void AddBlock(OrganicStreetNet net, List<int> cells, int width, int height, float fineCell,
            float area)
        {
            var outline = TraceBoundary(cells, width, height);
            if (outline == null)
                return;
            var zone = CommonZone(cells, width);
            // P16 R3: an industrial sliver between converging streets holds no yard or shed; it stays open verge.
            if (zone == CityZoneKind.Industry && 2f * Mathf.Abs(SignedArea(outline)) < MinIndustrialWidth * Perimeter(outline))
                return;
            var center = Vector2.zero;
            for (var i = 0; i < cells.Count; i++)
                center += FineCenter(cells[i] % width, cells[i] / width, fineCell);
            center /= cells.Count;
            net.Blocks.Add(new OrganicBlock
            {
                Outline = outline.ToArray(), Center = center, Zone = zone, AreaHectares = area
            });
        }

        private CityZoneKind CommonZone(List<int> cells, int width)
        {
            var counts = new int[Enum.GetValues(typeof(CityZoneKind)).Length];
            var best = 0;
            for (var i = 0; i < cells.Count; i++)
            {
                var zone = (int)ZoneOf(cells[i], width);
                counts[zone]++;
                if (counts[zone] > counts[best])
                    best = zone;
            }

            // P16 R2: a block fronting an arterial's shop band is a shop block even when houses fill most of its area.
            var housing = (CityZoneKind)best is CityZoneKind.Dense or CityZoneKind.Low or CityZoneKind.Terraced or CityZoneKind.Mixed;
            if (housing && counts[(int)CityZoneKind.Commercial] * 3 >= cells.Count)
                return CityZoneKind.Commercial;
            return (CityZoneKind)best;
        }

        private CityZoneKind ZoneOf(int fineCell, int width) =>
            _zone[(fineCell / width / BlockScale) * _cols + fineCell % width / BlockScale];

        private Vector2 FineCenter(int x, int z, float fineCell) =>
            _ground.OriginXZ + new Vector2((_x0 * BlockScale + x + 0.5f) * fineCell,
                (_z0 * BlockScale + z + 0.5f) * fineCell);

        /// <summary>Longest boundary loop of the face, simplified, counter-clockwise and simple.</summary>
        private List<Vector2> TraceBoundary(List<int> cells, int width, int height)
        {
            var inside = new bool[width * height];
            for (var i = 0; i < cells.Count; i++)
                inside[cells[i]] = true;
            var next = new Dictionary<long, long>();
            for (var i = 0; i < cells.Count; i++)
            {
                var x = cells[i] % width;
                var z = cells[i] / width;
                if (z == 0 || !inside[(z - 1) * width + x])
                    AddEdge(next, x, z, x + 1, z);
                if (x == width - 1 || !inside[z * width + x + 1])
                    AddEdge(next, x + 1, z, x + 1, z + 1);
                if (z == height - 1 || !inside[(z + 1) * width + x])
                    AddEdge(next, x + 1, z + 1, x, z + 1);
                if (x == 0 || !inside[z * width + x - 1])
                    AddEdge(next, x, z + 1, x, z);
            }

            var loop = LongestLoop(next);
            var outline = ToWorld(loop);
            // Straight street edges, not the raster staircase; the fine trace stays when the coarse one crosses itself.
            return CleanOutline(Simplify(outline, 1.5f * _cell / BlockScale)) ?? CleanOutline(Simplify(outline, 0.5f * _cell / BlockScale));
        }

        private static void AddEdge(Dictionary<long, long> next, int ax, int az, int bx, int bz)
        {
            var from = Key(ax, az);
            if (!next.ContainsKey(from))
                next[from] = Key(bx, bz);
        }

        private static long Key(int x, int z) => ((long)x << 32) | (uint)z;

        private static List<long> LongestLoop(Dictionary<long, long> next)
        {
            var best = new List<long>();
            while (next.Count > 0)
            {
                var start = FirstKey(next);
                var loop = new List<long>();
                var current = start;
                var closed = false;
                while (next.TryGetValue(current, out var following))
                {
                    next.Remove(current);
                    loop.Add(current);
                    if (following == start)
                    {
                        closed = true;
                        break;
                    }

                    current = following;
                }

                if (closed && loop.Count > best.Count)
                    best = loop;
            }

            return best;
        }

        private static long FirstKey(Dictionary<long, long> next)
        {
            foreach (var pair in next)
                return pair.Key;
            return 0;
        }

        private List<Vector2> ToWorld(List<long> loop)
        {
            var fineCell = _cell / BlockScale;
            var points = new List<Vector2>(loop.Count);
            for (var i = 0; i < loop.Count; i++)
            {
                var x = (int)(loop[i] >> 32);
                var z = (int)(uint)loop[i];
                points.Add(_ground.OriginXZ + new Vector2((_x0 * BlockScale + x) * fineCell,
                    (_z0 * BlockScale + z) * fineCell));
            }

            return points;
        }

        private static List<Vector2> CleanOutline(List<Vector2> points)
        {
            if (points.Count > 1 && Vector2.Distance(points[0], points[^1]) < 1e-4f)
                points.RemoveAt(points.Count - 1);
            if (points.Count < 3)
                return null;
            var area = SignedArea(points);
            if (Mathf.Abs(area) < 1e-3f)
                return null;
            if (area < 0f)
                points.Reverse();
            return SelfIntersects(points) ? null : points;
        }

        private static float SignedArea(List<Vector2> points)
        {
            var area = 0f;
            for (var i = 0; i < points.Count; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % points.Count];
                area += a.x * b.y - b.x * a.y;
            }

            return area * 0.5f;
        }

        private static float Perimeter(List<Vector2> points)
        {
            var length = 0f;
            for (var i = 0; i < points.Count; i++)
                length += Vector2.Distance(points[i], points[(i + 1) % points.Count]);
            return length;
        }

        private static bool SelfIntersects(List<Vector2> points)
        {
            var count = points.Count;
            for (var i = 0; i < count; i++)
            for (var j = i + 1; j < count; j++)
            {
                if (j == i + 1 || i == 0 && j == count - 1)
                    continue;
                if (Crosses(points[i], points[(i + 1) % count], points[j], points[(j + 1) % count]))
                    return true;
            }

            return false;
        }

        private static bool Crosses(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            var d1 = Side(a, b, c);
            var d2 = Side(a, b, d);
            var d3 = Side(c, d, a);
            var d4 = Side(c, d, b);
            return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) &&
                   ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
        }

        private static float Side(Vector2 a, Vector2 b, Vector2 p) =>
            (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
    }
}
