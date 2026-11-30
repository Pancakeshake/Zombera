using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    // Graph clustering, alternative-path search, polyline sampling, and OrganicStreetBlock
    // spatial frontage queries used by CityMathRoadLayoutGenerator.TopologyCleanup.cs.
    public static partial class CityMathRoadLayoutGenerator
    {
        private static List<Vector2> TopoClusterEndpoints(
            List<RoadPolyline> roads, out int[] sNode, out int[] eNode, out int[] deg)
        {
            sNode = new int[roads.Count];
            eNode = new int[roads.Count];
            var nodes = new List<Vector2>(roads.Count);
            var counts = new List<int>(roads.Count);
            var grid = new Dictionary<long, List<int>>(roads.Count);
            var weld2 = TopoWeldMeters * TopoWeldMeters;

            for (var i = 0; i < roads.Count; i++)
            {
                var pts = roads[i].pointsXZ;
                sNode[i] = TopoGetOrAddNode(pts[0], nodes, counts, grid, weld2);
                eNode[i] = TopoGetOrAddNode(pts[pts.Count - 1], nodes, counts, grid, weld2);
            }
            deg = counts.ToArray();
            return nodes;
        }

        private static int TopoGetOrAddNode(
            Vector2 p, List<Vector2> nodes, List<int> counts, Dictionary<long, List<int>> grid, float weld2)
        {
            var gx = Mathf.FloorToInt(p.x / 8f);
            var gz = Mathf.FloorToInt(p.y / 8f);
            var best = TopoFindNearestNode(p, gx, gz, nodes, grid, weld2);
            if (best >= 0) { counts[best]++; return best; }

            best = nodes.Count;
            nodes.Add(p);
            counts.Add(1);
            var key = ((long)gx << 32) ^ (uint)gz;
            if (!grid.TryGetValue(key, out var bucket)) grid[key] = bucket = new List<int>(4);
            bucket.Add(best);
            return best;
        }

        private static int TopoFindNearestNode(
            Vector2 p, int gx, int gz, List<Vector2> nodes, Dictionary<long, List<int>> grid, float bestD2)
        {
            var best = -1;
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
            {
                if (!grid.TryGetValue(((long)(gx + ox) << 32) ^ (uint)(gz + oz), out var list)) continue;
                for (var k = 0; k < list.Count; k++)
                {
                    var d2 = (nodes[list[k]] - p).sqrMagnitude;
                    if (d2 < bestD2) { bestD2 = d2; best = list[k]; }
                }
            }
            return best;
        }

        private static List<TopoAdjEdge>[] TopoBuildAdjacency(
            List<RoadPolyline> roads, int nodeCount, int[] sNode, int[] eNode)
        {
            var inc = new List<TopoAdjEdge>[nodeCount];
            for (var i = 0; i < roads.Count; i++)
            {
                var pts = roads[i].pointsXZ;
                var len = TopoPolyLength(pts);
                var d0 = (pts[1] - pts[0]).normalized;
                var d1 = (pts[pts.Count - 2] - pts[pts.Count - 1]).normalized;
                (inc[sNode[i]] ??= new List<TopoAdjEdge>(4)).Add(new TopoAdjEdge(i, eNode[i], d0, len));
                (inc[eNode[i]] ??= new List<TopoAdjEdge>(4)).Add(new TopoAdjEdge(i, sNode[i], d1, len));
            }
            return inc;
        }

        private static bool TopoHasAltPath(
            List<TopoAdjEdge>[] inc, bool[] removed, int skipIdx, int start, int target, int maxHops, float maxDist)
        {
            var queue = new Queue<(int Node, int Hops, float Dist)>(16);
            var best = new Dictionary<int, float>(16) { [start] = 0f };
            queue.Enqueue((start, 0, 0f));
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                if (cur.Hops >= maxHops || inc[cur.Node] == null) continue;
                var edges = inc[cur.Node];
                for (var i = 0; i < edges.Count; i++)
                {
                    var e = edges[i];
                    if (e.RoadIdx == skipIdx || removed[e.RoadIdx]) continue;
                    var nd = cur.Dist + e.Length;
                    if (nd > maxDist) continue;
                    if (e.OtherNode == target) return true;
                    if (!best.TryGetValue(e.OtherNode, out var prev) || nd < prev)
                    { best[e.OtherNode] = nd; queue.Enqueue((e.OtherNode, cur.Hops + 1, nd)); }
                }
            }
            return false;
        }

        private static bool TopoFindSharedEdge(
            List<TopoAdjEdge> edges, int targetNode, int skipA, int skipB, bool[] removed, out TopoAdjEdge hit)
        {
            for (var i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                if (e.OtherNode == targetNode && e.RoadIdx != skipA && e.RoadIdx != skipB && !removed[e.RoadIdx])
                { hit = e; return true; }
            }
            hit = default;
            return false;
        }

        private static List<TopoBlockEntry> TopoBuildBlockIndex(
            List<OrganicStreetBlock> blocks, out Dictionary<long, List<int>> grid)
        {
            var list = new List<TopoBlockEntry>(blocks != null ? blocks.Count : 0);
            grid = new Dictionary<long, List<int>>(list.Capacity * 2);
            if (blocks == null) return list;
            for (var i = 0; i < blocks.Count; i++)
            {
                var outline = blocks[i].Outline;
                if (outline == null || outline.Count < 3) continue;
                var bounds = CityNamedAreaPolygonUtility.ComputeBounds(outline);
                var idx = list.Count;
                list.Add(new TopoBlockEntry(idx, outline, bounds));
                TopoInsertBlockBounds(idx, bounds, grid);
            }
            return list;
        }

        private static void TopoInsertBlockBounds(int idx, Rect bounds, Dictionary<long, List<int>> grid)
        {
            var x0 = Mathf.FloorToInt((bounds.xMin - 16f) / TopoBlockCellMeters);
            var x1 = Mathf.FloorToInt((bounds.xMax + 16f) / TopoBlockCellMeters);
            var z0 = Mathf.FloorToInt((bounds.yMin - 16f) / TopoBlockCellMeters);
            var z1 = Mathf.FloorToInt((bounds.yMax + 16f) / TopoBlockCellMeters);
            for (var x = x0; x <= x1; x++)
            for (var z = z0; z <= z1; z++)
            {
                var key = ((long)x << 32) ^ (uint)z;
                if (!grid.TryGetValue(key, out var bucket)) grid[key] = bucket = new List<int>(4);
                bucket.Add(idx);
            }
        }

        private static bool TopoHasBlockNearPoint(
            Vector2 p, float marginM, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> grid)
        {
            if (blocks.Count == 0) return false;
            var gx = Mathf.FloorToInt(p.x / TopoBlockCellMeters);
            var gz = Mathf.FloorToInt(p.y / TopoBlockCellMeters);
            var span = Mathf.Max(1, Mathf.CeilToInt(marginM / TopoBlockCellMeters));
            for (var ox = -span; ox <= span; ox++)
            for (var oz = -span; oz <= span; oz++)
                if (TopoCellHasBlockWithin(p, gx + ox, gz + oz, marginM, blocks, grid)) return true;
            return false;
        }

        private static bool TopoCellHasBlockWithin(
            Vector2 p, int cx, int cz, float marginM, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> grid)
        {
            if (!grid.TryGetValue(((long)cx << 32) ^ (uint)cz, out var bucket)) return false;
            for (var k = 0; k < bucket.Count; k++)
                if (TopoDistPointToBlock(p, blocks[bucket[k]], marginM) <= marginM) return true;
            return false;
        }

        private static float TopoDistPointToBlock(Vector2 p, TopoBlockEntry b, float marginM)
        {
            if (p.x < b.Bounds.xMin - marginM || p.x > b.Bounds.xMax + marginM ||
                p.y < b.Bounds.yMin - marginM || p.y > b.Bounds.yMax + marginM)
                return marginM + 1f;
            if (CityNamedAreaPolygonUtility.ContainsPoint(b.Outline, p)) return 0f;
            var best = marginM + 1f;
            for (var i = 0; i < b.Outline.Count; i++)
                best = Mathf.Min(best, PointSegmentDistance(p, b.Outline[i], b.Outline[(i + 1) % b.Outline.Count]));
            return best;
        }

        private static bool TopoHasBlockAlongPolyline(
            List<Vector2> pts, float marginM, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> grid)
        {
            for (var s = 0; s <= 6; s++)
                if (TopoHasBlockNearPoint(TopoSampleAtFrac(pts, s / 6f), marginM, blocks, grid)) return true;
            return false;
        }

        private static bool TopoHasUniquelyServedBlock(
            List<RoadPolyline> roads, bool[] removed, int selfIdx,
            List<TopoBlockEntry> blocks, Dictionary<long, List<int>> grid)
        {
            if (blocks.Count == 0) return false;
            var rd = roads[selfIdx];
            var lim = Mathf.Max(2.4f, rd.widthMeters * 0.5f) + 9.5f;
            var seen = new HashSet<int>();
            for (var s = 1; s <= 5; s++)
                if (TopoHasUniqueBlockAtSample(TopoSampleAtFrac(rd.pointsXZ, s / 6f), lim, roads, removed, selfIdx, blocks, grid, seen))
                    return true;
            return false;
        }

        private static bool TopoHasUniqueBlockAtSample(
            Vector2 p, float lim, List<RoadPolyline> roads, bool[] removed, int selfIdx,
            List<TopoBlockEntry> blocks, Dictionary<long, List<int>> grid, HashSet<int> seen)
        {
            var gx = Mathf.FloorToInt(p.x / TopoBlockCellMeters);
            var gz = Mathf.FloorToInt(p.y / TopoBlockCellMeters);
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
                if (TopoCellHasUniquelyServedBlock(p, gx + ox, gz + oz, lim, roads, removed, selfIdx, blocks, grid, seen))
                    return true;
            return false;
        }

        private static bool TopoCellHasUniquelyServedBlock(
            Vector2 p, int cx, int cz, float lim, List<RoadPolyline> roads, bool[] removed, int selfIdx,
            List<TopoBlockEntry> blocks, Dictionary<long, List<int>> grid, HashSet<int> seen)
        {
            if (!grid.TryGetValue(((long)cx << 32) ^ (uint)cz, out var bucket)) return false;
            for (var k = 0; k < bucket.Count; k++)
            {
                var bi = bucket[k];
                if (TopoDistPointToBlock(p, blocks[bi], lim) > lim || !seen.Add(bi)) continue;
                if (!TopoIsBlockServedByOtherRoad(blocks[bi], roads, removed, selfIdx)) return true;
            }
            return false;
        }

        private static bool TopoIsBlockServedByOtherRoad(
            TopoBlockEntry b, List<RoadPolyline> roads, bool[] removed, int selfIdx)
        {
            var c = b.Bounds.center;
            var lim = Mathf.Max(b.Bounds.width, b.Bounds.height) * 0.5f + 22f;
            for (var i = 0; i < roads.Count; i++)
            {
                if (i == selfIdx || removed[i]) continue;
                var pts = roads[i].pointsXZ;
                if (pts == null || pts.Count < 2) continue;
                if (TopoDistToPolyline(c, pts) - Mathf.Max(2.4f, roads[i].widthMeters * 0.5f) <= lim)
                    return true;
            }
            return false;
        }

        private static bool TopoHasInteriorBlock(
            RoadPolyline rd, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> grid, float endSkipM, float marginM)
        {
            if (blocks.Count == 0) return false;
            var pts = rd.pointsXZ;
            var total = TopoPolyLength(pts);
            var hw = Mathf.Max(2.4f, rd.widthMeters * 0.5f);
            var skip = Mathf.Min(endSkipM, total * 0.30f);
            for (var s = 1; s <= 5; s++)
            {
                var d = total * (s / 6f);
                if (d >= skip && total - d >= skip && TopoHasBlockNearPoint(TopoSampleAtFrac(pts, s / 6f), hw + marginM, blocks, grid))
                    return true;
            }
            return false;
        }

        private static float TopoFarthestServedOnSpur(
            List<Vector2> pts, bool deadStart, float hw,
            List<TopoBlockEntry> blocks, Dictionary<long, List<int>> grid, float marginM)
        {
            var total = TopoPolyLength(pts);
            var juncSkip = Mathf.Min(total * 0.25f, 10f);
            var best = 0f;
            var steps = Mathf.Max(2, Mathf.CeilToInt(total / 6f));
            for (var s = 0; s <= steps; s++)
            {
                var frac = (float)s / steps;
                var distFromJunc = deadStart ? total * (1f - frac) : total * frac;
                if (distFromJunc < juncSkip || distFromJunc <= best) continue;
                if (TopoHasBlockNearPoint(TopoSampleAtFrac(pts, frac), hw + marginM, blocks, grid))
                    best = distFromJunc;
            }
            return best;
        }

        private static List<Vector2> TopoTrimSpurPoints(List<Vector2> pts, bool trimFromStart, float keepLen)
        {
            var ordered = new List<Vector2>(pts);
            if (trimFromStart) ordered.Reverse();
            var res = new List<Vector2>(ordered.Count) { ordered[0] };
            var acc = 0f;
            for (var i = 1; i < ordered.Count; i++)
            {
                var step = Vector2.Distance(ordered[i - 1], ordered[i]);
                if (acc + step >= keepLen)
                {
                    var cut = Vector2.Lerp(ordered[i - 1], ordered[i], step > 1e-4f ? (keepLen - acc) / step : 0f);
                    if ((cut - res[res.Count - 1]).sqrMagnitude > 0.04f) res.Add(cut);
                    break;
                }
                res.Add(ordered[i]);
                acc += step;
            }
            if (trimFromStart) res.Reverse();
            return res;
        }

        private static float TopoMaxSampleDistToPath(List<Vector2> testPts, List<Vector2> pathA, List<Vector2> pathB)
        {
            var maxD = 0f;
            for (var k = 1; k <= 3; k++)
            {
                var p = TopoSampleAtFrac(testPts, k * 0.25f);
                var d = TopoDistToPolyline(p, pathA);
                if (pathB != null) d = Mathf.Min(d, TopoDistToPolyline(p, pathB));
                if (d > maxD) maxD = d;
            }
            return maxD;
        }

        private static Vector2 TopoSampleAtFrac(List<Vector2> pts, float frac)
        {
            var target = TopoPolyLength(pts) * Mathf.Clamp01(frac);
            var acc = 0f;
            for (var i = 1; i < pts.Count; i++)
            {
                var step = Vector2.Distance(pts[i - 1], pts[i]);
                if (acc + step >= target)
                    return Vector2.Lerp(pts[i - 1], pts[i], step > 1e-4f ? (target - acc) / step : 0f);
                acc += step;
            }
            return pts[pts.Count - 1];
        }

        private static float TopoDistToPolyline(Vector2 p, List<Vector2> pts)
        {
            var best = float.PositiveInfinity;
            for (var i = 1; i < pts.Count; i++)
                best = Mathf.Min(best, PointSegmentDistance(p, pts[i - 1], pts[i]));
            return best;
        }

        private static float TopoPolyLength(List<Vector2> pts)
        {
            var sum = 0f;
            for (var i = 1; i < pts.Count; i++) sum += Vector2.Distance(pts[i - 1], pts[i]);
            return sum;
        }

        private static List<RoadPolyline> TopoFilterRemoved(List<RoadPolyline> roads, bool[] removed)
        {
            var kept = new List<RoadPolyline>(roads.Count);
            for (var i = 0; i < roads.Count; i++) if (!removed[i]) kept.Add(roads[i]);
            return kept;
        }

        private static Vector2 TopoProjectOnSeg(Vector2 p, Vector2 a, Vector2 b, out float t)
        {
            var ab = b - a; var l2 = ab.sqrMagnitude;
            t = l2 > 1e-5f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2) : 0f;
            return a + ab * t;
        }

        private static bool TopoProjectOnPolyline(Vector2 p, List<Vector2> pts, out int bestSeg, out Vector2 bestPt, out float along)
        {
            bestSeg = -1; bestPt = p; along = 0f;
            var best2 = float.MaxValue; var acc = 0f;
            for (var s = 0; s < pts.Count - 1; s++)
            {
                var q = TopoProjectOnSeg(p, pts[s], pts[s + 1], out var t);
                var d2 = (q - p).sqrMagnitude; var step = Vector2.Distance(pts[s], pts[s + 1]);
                if (d2 < best2) { best2 = d2; bestSeg = s; bestPt = q; along = acc + step * t; }
                acc += step;
            }
            return bestSeg >= 0;
        }

        private static void TopoSplitRoadAtSegment(RoadPolyline mainRd, int segIdx, Vector2 hitPt, List<RoadPolyline> extra)
        {
            var pts = mainRd.pointsXZ;
            var first = new List<Vector2>(segIdx + 2);
            for (var i = 0; i <= segIdx; i++) first.Add(pts[i]);
            if (Vector2.Distance(first[first.Count - 1], hitPt) > 0.25f) first.Add(hitPt);
            var second = new List<Vector2>(pts.Count - segIdx) { hitPt };
            for (var i = segIdx + 1; i < pts.Count; i++)
                if (Vector2.Distance(second[second.Count - 1], pts[i]) > 0.25f) second.Add(pts[i]);
            if (first.Count < 2 || second.Count < 2) return;
            mainRd.pointsXZ = first;
            if (mainRd.profileY != null && mainRd.profileY.Count > 0) mainRd.profileY.Clear();
            extra.Add(new RoadPolyline { id = mainRd.id + 500000, roadClass = mainRd.roadClass, widthMeters = mainRd.widthMeters, pointsXZ = second, profileY = new List<float>() });
        }

        private static bool TopoFindShortAltRoadSet(
            List<TopoAdjEdge>[] inc, bool[] removed, int skipIdx, int nA, int nB, int maxHops, float maxDist, out List<int> path)
        {
            path = null;
            var q = new Queue<(int Node, int Hops, float Dist, List<int> Path)>(16);
            var best = new Dictionary<int, float>(16) { [nA] = 0f };
            q.Enqueue((nA, 0, 0f, new List<int>(3)));
            var bestDist = maxDist + 1f;
            while (q.Count > 0)
            {
                var cur = q.Dequeue();
                if (cur.Hops >= maxHops || cur.Dist >= bestDist || inc[cur.Node] == null) continue;
                for (var i = 0; i < inc[cur.Node].Count; i++)
                {
                    var e = inc[cur.Node][i];
                    if (e.RoadIdx == skipIdx || removed[e.RoadIdx]) continue;
                    var nd = cur.Dist + e.Length;
                    if (nd >= bestDist) continue;
                    var np = new List<int>(cur.Path) { e.RoadIdx };
                    if (e.OtherNode == nB) { bestDist = nd; path = np; continue; }
                    if (!best.TryGetValue(e.OtherNode, out var prev) || nd < prev) { best[e.OtherNode] = nd; q.Enqueue((e.OtherNode, cur.Hops + 1, nd, np)); }
                }
            }
            return path != null;
        }

        private static bool TopoHasWiderRoad(List<RoadPolyline> roads, List<int> set, float selfW)
        {
            for (var i = 0; i < set.Count; i++)
                if (roads[set[i]].widthMeters >= selfW + 0.5f || roads[set[i]].roadClass != RoadClass.Local) return true;
            return false;
        }

        private static float TopoMaxClearToSet(List<RoadPolyline> roads, int selfIdx, List<int> set)
        {
            var pts = roads[selfIdx].pointsXZ; var hw = roads[selfIdx].widthMeters * 0.5f; var maxC = 0f;
            for (var s = 1; s <= 3; s++)
            {
                var p = TopoSampleAtFrac(pts, s * 0.25f); var best = float.MaxValue;
                for (var k = 0; k < set.Count; k++)
                    best = Mathf.Min(best, TopoDistToPolyline(p, roads[set[k]].pointsXZ) - hw - roads[set[k]].widthMeters * 0.5f);
                if (best > maxC) maxC = best;
            }
            return maxC;
        }

        private static bool TopoHasAltSkippingChain(List<TopoAdjEdge>[] inc, bool[] removed, List<int> chain, int nA, int nB, int maxHops, float maxDist)
        {
            var prev = new bool[chain.Count];
            for (var i = 0; i < chain.Count; i++) { prev[i] = removed[chain[i]]; removed[chain[i]] = true; }
            var ok = TopoHasAltPath(inc, removed, -1, nA, nB, maxHops, maxDist);
            for (var i = 0; i < chain.Count; i++) removed[chain[i]] = prev[i];
            return ok;
        }

        private static bool TopoHasUniqueBlockOnChain(List<RoadPolyline> roads, bool[] removed, List<int> chain, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> grid)
        {
            var prev = new bool[chain.Count];
            for (var i = 0; i < chain.Count; i++) { prev[i] = removed[chain[i]]; removed[chain[i]] = true; }
            var uniq = false;
            for (var i = 0; i < chain.Count && !uniq; i++) uniq = TopoHasUniquelyServedBlock(roads, removed, chain[i], blocks, grid);
            for (var i = 0; i < chain.Count; i++) removed[chain[i]] = prev[i];
            return uniq;
        }

        private static void TopoSampleSideClr(Vector2 p, Vector2 leftN, List<Vector2> oPts, float hwSum, ref float dL, ref float dR)
        {
            var best2 = float.MaxValue; var closest = p;
            for (var s = 1; s < oPts.Count; s++)
            {
                var q = TopoProjectOnSeg(p, oPts[s - 1], oPts[s], out _);
                var d2 = (q - p).sqrMagnitude;
                if (d2 < best2) { best2 = d2; closest = q; }
            }
            var clr = Mathf.Sqrt(best2) - hwSum;
            if (clr > 65f) return;
            var side = Vector2.Dot(closest - p, leftN);
            if (side > 2f && clr < dL) dL = clr; else if (side < -2f && clr < dR) dR = clr;
        }
    }
}
