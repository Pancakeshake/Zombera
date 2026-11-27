using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Block keep/drop tests for the network link pass.
    public static partial class CityLotFlow
    {
        /// <summary>Keep the one built-up cluster; a detached remnant is not part of the town.</summary>
        public static void KeepMainBlockCluster(List<CityNamedArea> blocks,
            List<RoadPolyline> roads = null)
        {
            if (blocks == null || blocks.Count < 2)
                return;
            // Organic faces carry no grid cell (all share one); they are faces of one connected street net.
            if (blocks.TrueForAll(block => block.gridX == blocks[0].gridX && block.gridZ == blocks[0].gridZ))
                return;
            var parent = new int[blocks.Count];
            for (var i = 0; i < parent.Length; i++)
                parent[i] = i;
            for (var i = 0; i < blocks.Count; i++)
            for (var j = i + 1; j < blocks.Count; j++)
            {
                // Grid blocks are one cluster when they share a full street edge, not a corner.
                // Two riverfront blocks one gap apart are the two banks of the same bridge.
                var du = Mathf.Abs(blocks[i].gridX - blocks[j].gridX);
                var dz = Mathf.Abs(blocks[i].gridZ - blocks[j].gridZ);
                if (du + dz != 1 &&
                    !(blocks[i].riverfront && blocks[j].riverfront &&
                      (du == 2 && dz == 0 || du == 0 && dz == 2)) &&
                    !BridgeJoins(blocks[i], blocks[j], roads))
                    continue;
                var a = FindRoot(parent, i);
                var b = FindRoot(parent, j);
                if (a != b)
                    parent[b] = a;
            }

            var size = new int[blocks.Count];
            var best = 0;
            for (var i = 0; i < blocks.Count; i++)
            {
                var root = FindRoot(parent, i);
                size[root]++;
                if (size[root] > size[best])
                    best = root;
            }

            for (var i = blocks.Count - 1; i >= 0; i--)
                if (FindRoot(parent, i) != best && !blocks[i].lotScaleExplicit)
                    blocks.RemoveAt(i);
        }

        /// <summary>The far bank is one cluster when a bridge road's two ends meet the two blocks.</summary>
        private static bool BridgeJoins(CityNamedArea a, CityNamedArea b, List<RoadPolyline> roads)
        {
            if (roads == null)
                return false;
            for (var r = 0; r < roads.Count; r++)
                if (roads[r].isOrganicRiverBridge && RoadReachesBlock(a, roads[r], 25f) &&
                    RoadReachesBlock(b, roads[r], 25f))
                    return true;
            return false;
        }

        /// <summary>Drop a grid street left with no block on either side: an empty frame, not a street.</summary>
        private static void PruneOrphanRoads(List<CityNamedArea> blocks, List<RoadPolyline> roads)
        {
            for (var r = roads.Count - 1; r >= 0; r--)
            {
                // Suburb loops, radials and cul-de-sac lanes are bounded by their own ring blocks.
                // A bridge runs over the river gap, where no block can stand beside it.
                if (roads[r].id >= 660000 || roads[r].isOrganicRiverBridge)
                    continue;
                if (roads[r].isShoreAccess)
                {                    var pts = roads[r].pointsXZ;
                    var length = PolylineLength(pts);
                    var ring = pts.Count > 2 && Vector2.Distance(pts[0], pts[pts.Count - 1]) <= 60f;
                    // A ring around a lake with no town beside it, or a long spur to one, is not a street.
                    if (ring && BlockDistance(blocks, pts[pts.Count / 2]) > 60f)
                    {
                        roads.RemoveAt(r);
                        continue;
                    }
                    if (pts.Count <= 4 && length > 120f)
                    {
                        roads.RemoveAt(r);
                        continue;
                    }
                    if (ShoreHasBlock(blocks, roads[r], 300f))
                        continue;
                    roads.RemoveAt(r);
                    continue;
                }
                // A link is judged below, once the streets it joins are settled.
                if (roads[r].preserveWorldPath)
                    continue;
                if (roads[r].pointsXZ.Count < 2 || RoadBoundsBlock(blocks, roads[r]))
                    continue;
                roads.RemoveAt(r);
            }

            PruneLooseLinks(blocks, roads);
        }

        /// <summary>A link holds only while both ends meet a street; dropping one can strand the next.</summary>
        private static void PruneLooseLinks(List<CityNamedArea> blocks, List<RoadPolyline> roads)
        {
            for (var removed = true; removed;)
            {
                removed = false;
                for (var r = roads.Count - 1; r >= 0; r--)
                {
                    if (roads[r].isShoreAccess || !CanBeLoose(blocks, roads[r]) || RoadConnects(roads, r))
                        continue;
                    roads.RemoveAt(r);
                    removed = true;
                }
            }
        }

        // A join link, or a kit street that ended up with no lots beside it.
        private static bool CanBeLoose(List<CityNamedArea> blocks, RoadPolyline road) =>
            road.id < 660000 ? road.preserveWorldPath : road.id < 670000 && !RoadBoundsBlock(blocks, road);

        private static bool ShoreHasBlock(List<CityNamedArea> blocks, RoadPolyline road, float reach)
        {
            var points = road.pointsXZ;
            var best = float.MaxValue;
            var stride = Mathf.Max(1, points.Count / 16);
            for (var p = 0; p < points.Count; p += stride)
                best = Mathf.Min(best, BlockDistance(blocks, points[p]));
            var closed = Vector2.Distance(points[0], points[points.Count - 1]) <= 2f;
            // A ring with no block beside it is a decorative lake loop, not a street.
            if (closed && best > reach)
                return false;
            return best <= 300f;
        }

        private static float BlockDistance(List<CityNamedArea> blocks, Vector2 point)
        {
            var best = float.MaxValue;
            for (var b = 0; b < blocks.Count; b++)
            {
                var outline = blocks[b].outlineXZ;
                for (var i = 0; i < outline.Length; i++)
                    best = Mathf.Min(best,
                        PointSegmentDistance(point, outline[i], outline[(i + 1) % outline.Length]));
            }

            return best;
        }

        private static bool LinkHasBlocks(List<CityNamedArea> blocks, RoadPolyline road, float reach)
        {
            var points = road.pointsXZ;
            return NearBlock(blocks, points[0], reach) &&
                   NearBlock(blocks, points[points.Count - 1], reach);
        }

        private static bool NearBlock(List<CityNamedArea> blocks, Vector2 point, float reach)
        {
            for (var b = 0; b < blocks.Count; b++)
            {
                var outline = blocks[b].outlineXZ;
                for (var i = 0; i < outline.Length; i++)
                    if (PointSegmentDistance(point, outline[i], outline[(i + 1) % outline.Length]) <= reach)
                        return true;
            }

            return false;
        }

        private static bool RoadBoundsBlock(List<CityNamedArea> blocks, RoadPolyline road)
        {
            var points = road.pointsXZ;
            for (var b = 0; b < blocks.Count; b++)
            {
                var outline = blocks[b].outlineXZ;
                for (var i = 0; i < outline.Length; i++)
                {
                    var middle = (outline[i] + outline[(i + 1) % outline.Length]) * 0.5f;
                    for (var p = 1; p < points.Count; p++)
                        if (PointSegmentDistance(middle, points[p - 1], points[p]) <= 18f)
                            return true;
                }
            }

            return false;
        }

        private static bool RoadConnects(List<RoadPolyline> roads, int index)
        {
            var points = roads[index].pointsXZ;
            return TouchesAnyRoad(roads, index, points[0]) &&
                   TouchesAnyRoad(roads, index, points[points.Count - 1]);
        }

        private static bool TouchesAnyRoad(List<RoadPolyline> roads, int index, Vector2 point)
        {
            for (var r = 0; r < roads.Count; r++)
            {
                if (r == index)
                    continue;
                var points = roads[r].pointsXZ;
                for (var p = 1; p < points.Count; p++)
                    if (PointSegmentDistance(point, points[p - 1], points[p]) <= 2f)
                        return true;
            }

            return false;
        }

        private static int FindRoot(int[] parent, int index)
        {
            while (parent[index] != index)
            {
                parent[index] = parent[parent[index]];
                index = parent[index];
            }

            return index;
        }
        private static void DropBlocksCrossed(List<CityNamedArea> blocks,
            List<(Vector2 A, Vector2 B, bool Bridge)> links)
        {
            for (var i = links.Count - 1; i >= 0; i--)
            {
                var cut = new List<int>();
                for (var b = 0; b < blocks.Count; b++)
                    if (SegmentCrosses(links[i].A, links[i].B, blocks[b].outlineXZ))
                        cut.Add(b);
                if (cut.Count == 0)
                    continue;
                var keepsStub = false;
                for (var c = 0; c < cut.Count && !keepsStub; c++)
                    keepsStub = RemovalMakesStub(blocks, cut[c]);
                if (keepsStub)
                {
                    // Cutting this block would leave its neighbour hanging, the stub the review sees.
                    // Keep the block and the link; the island stays connected to the town.
                    continue;
                }

                for (var c = cut.Count - 1; c >= 0; c--)
                    blocks.RemoveAt(cut[c]);
            }
        }

        private static bool RemovalMakesStub(List<CityNamedArea> blocks, int at)
        {
            for (var o = 0; o < blocks.Count; o++)
            {
                if (o == at || Mathf.Abs(blocks[o].gridX - blocks[at].gridX) +
                    Mathf.Abs(blocks[o].gridZ - blocks[at].gridZ) != 1)
                    continue;
                var degree = 0;
                for (var p = 0; p < blocks.Count; p++)
                    if (p != o && p != at && Mathf.Abs(blocks[p].gridX - blocks[o].gridX) +
                        Mathf.Abs(blocks[p].gridZ - blocks[o].gridZ) == 1)
                        degree++;
                if (degree == 1)
                    return true;
            }

            return false;
        }

        private static bool SegmentCrosses(Vector2 a, Vector2 b, IReadOnlyList<Vector2> quad)
        {
            var steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / 4f));
            for (var s = 0; s <= steps; s++)
                if (InsideInset(quad, Vector2.Lerp(a, b, s / (float)steps)))
                    return true;
            return false;
        }

        // P19 R19: a block outline is a polygon; vertices 0, 1, 3 framed a parallelogram that misjudged organic blocks.
        private static bool InsideInset(IReadOnlyList<Vector2> quad, Vector2 point) => CityPolygonMath.InsideInset(quad, point, 0.5f);
    }
}

