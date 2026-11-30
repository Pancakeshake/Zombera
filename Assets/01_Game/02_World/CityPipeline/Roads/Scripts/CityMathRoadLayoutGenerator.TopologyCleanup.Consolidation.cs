using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    // Upstream iter44 macro topology passes (mirroring RoadNetworkConditioner.JunctionConsolidation):
    // 1. Prunes vacant double-bent 2-hop bypass loops enclosing empty parcels (#7)
    // 2. Prunes shallow-angle vacant triangular scrap links & crowded 5-arm diagonals (#3, #4)
    // 3. Relaxes sharp endpoint approach hooks entering junctions (#3 polish).
    public static partial class CityMathRoadLayoutGenerator
    {
        private const float TopoMaxVacantBypassM = 138f;
        private const float TopoMinVacantBypassRatio = 1.15f;
        private const float TopoMinVacantBypassApexM = 14f;
        private const float TopoMaxShallowLinkM = 98f;
        private const float TopoShallowTriggerDot = 0.56f;

        // --- #7: Vacant double-bent 2-hop bypass loop pruning ---
        private static List<RoadPolyline> TopoPruneVacantBentBypasses(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads.Count < 4) return roads;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || TopoIsProtectedRoad(roads[i]) || roads[i].widthMeters > 7.5f) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var pts = roads[i].pointsXZ;
                var len = TopoPolyLength(pts);
                var chord = Vector2.Distance(pts[0], pts[pts.Count - 1]);
                if (len < 45f || len > TopoMaxVacantBypassM || chord < 24f || len < chord * TopoMinVacantBypassRatio) continue;
                if (TopoMaxOffsetFromChord(pts) < TopoMinVacantBypassApexM) continue;
                if (!TopoFindTwoHopHubAlt(inc, removed, i, nA, nB, Mathf.Max(140f, len * 1.40f), deg, out var e1, out var e2, out var nMid))
                    continue;
                if (!TopoIsPreferredAltHub(roads, inc, nMid, blocks, blockGrid, roads[e1.RoadIdx], roads[e2.RoadIdx])) continue;
                if (TopoHasBlockNearInteriorSpan(pts, 0.16f, 0.84f, blocks, blockGrid, 22f)) continue;
                if (TopoHasUniquelyServedBlock(roads, removed, i, blocks, blockGrid)) continue;
                var poly = TopoBuildLoopPolygon(pts, new List<int> { e1.RoadIdx, e2.RoadIdx }, roads);
                if (TopoHasBlockInsidePolygon(poly, blocks, blockGrid)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        private static bool TopoFindTwoHopHubAlt(
            List<TopoAdjEdge>[] inc, bool[] removed, int skipIdx, int nA, int nB, float maxAltLen, int[] deg,
            out TopoAdjEdge best1, out TopoAdjEdge best2, out int bestMid)
        {
            best1 = default; best2 = default; bestMid = -1;
            var bestLen = maxAltLen;
            var esA = inc[nA];
            if (esA == null) return false;
            for (var a = 0; a < esA.Count; a++)
            {
                var e1 = esA[a];
                if (e1.RoadIdx == skipIdx || removed[e1.RoadIdx] || deg[e1.OtherNode] < 3) continue;
                var esM = inc[e1.OtherNode];
                if (esM == null) continue;
                for (var b = 0; b < esM.Count; b++)
                {
                    var e2 = esM[b];
                    if (e2.RoadIdx == skipIdx || e2.RoadIdx == e1.RoadIdx || removed[e2.RoadIdx] || e2.OtherNode != nB) continue;
                    var tot = e1.Length + e2.Length;
                    if (tot < bestLen) { bestLen = tot; best1 = e1; best2 = e2; bestMid = e1.OtherNode; }
                }
            }
            return bestMid >= 0;
        }

        private static bool TopoIsPreferredAltHub(
            List<RoadPolyline> roads, List<TopoAdjEdge>[] inc, int nMid,
            List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid, RoadPolyline r1, RoadPolyline r2)
        {
            var es = inc[nMid];
            if (es != null)
            {
                for (var k = 0; k < es.Count; k++)
                {
                    var rd = roads[es[k].RoadIdx];
                    if (rd.roadClass != RoadClass.Local || rd.widthMeters >= 8.5f) return true;
                }
            }
            return TopoHasBlockNearInteriorSpan(r1.pointsXZ, 0.1f, 0.9f, blocks, blockGrid, 22f)
                || TopoHasBlockNearInteriorSpan(r2.pointsXZ, 0.1f, 0.9f, blocks, blockGrid, 22f);
        }

        // --- #3 & #4: Shallow-angle vacant triangular scrap & 5-arm diagonal pruning ---
        private static List<RoadPolyline> TopoPruneShallowVacantTriangularLinks(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads.Count < 4) return roads;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || TopoIsProtectedRoad(roads[i]) || roads[i].widthMeters > 6.5f) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var len = TopoPolyLength(roads[i].pointsXZ);
                if (len < 30f || len > TopoMaxShallowLinkM) continue;
                if (!TopoHasShallowOrCrowdedWider(roads, nodes, inc, deg, removed, i, nA, nB)) continue;
                if (!TopoFindShortAltRoadSet(inc, removed, i, nA, nB, 3, Mathf.Max(142f, len * 2.55f), out var altRoads)) continue;
                if (!TopoHasWiderRoad(roads, altRoads, roads[i].widthMeters + 1.5f)) continue;
                if (TopoMaxClearToSet(roads, i, altRoads) > 34f) continue;
                if (TopoHasUniquelyServedBlock(roads, removed, i, blocks, blockGrid)) continue;
                var poly = TopoBuildLoopPolygon(roads[i].pointsXZ, altRoads, roads);
                if (TopoHasBlockInsidePolygon(poly, blocks, blockGrid)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        private static bool TopoHasShallowOrCrowdedWider(
            List<RoadPolyline> roads, List<Vector2> nodes, List<TopoAdjEdge>[] inc, int[] deg,
            bool[] removed, int idx, int nA, int nB) =>
            TopoHasShallowOrCrowdedAtNode(roads, nodes[nA], inc[nA], deg, removed, idx, false)
            || TopoHasShallowOrCrowdedAtNode(roads, nodes[nB], inc[nB], deg, removed, idx, true);

        private static bool TopoHasShallowOrCrowdedAtNode(
            List<RoadPolyline> roads, Vector2 jPos, List<TopoAdjEdge> es, int[] deg, bool[] removed, int idx, bool atEnd)
        {
            if (es == null) return false;
            var pts = roads[idx].pointsXZ;
            var sLen = Mathf.Max(1f, TopoPolyLength(pts));
            var selfDir = (TopoSampleAtFrac(pts, atEnd ? Mathf.Clamp01(1f - 16f / sLen) : Mathf.Clamp01(16f / sLen)) - jPos).normalized;
            var minWiderW = roads[idx].widthMeters + 2.0f;
            for (var k = 0; k < es.Count; k++)
            {
                var e = es[k];
                if (e.RoadIdx == idx || removed[e.RoadIdx]) continue;
                var oRd = roads[e.RoadIdx];
                if (oRd.widthMeters < minWiderW && oRd.roadClass == RoadClass.Local) continue;
                if (e.Length <= 26f && deg[e.OtherNode] >= 3) return true;
                var oPts = oRd.pointsXZ;
                var oAtEnd = Vector2.Distance(oPts[oPts.Count - 1], jPos) <= Vector2.Distance(oPts[0], jPos);
                var oLen = Mathf.Max(1f, TopoPolyLength(oPts));
                var oDir = (TopoSampleAtFrac(oPts, oAtEnd ? Mathf.Clamp01(1f - 16f / oLen) : Mathf.Clamp01(16f / oLen)) - jPos).normalized;
                if (Vector2.Dot(selfDir, oDir) >= TopoShallowTriggerDot) return true;
            }
            return false;
        }

        // --- #3 polish: Relax sharp endpoint approach hooks ---
        private static void TopoRelaxSharpApproachHooks(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads.Count < 3) return;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            for (var i = 0; i < roads.Count; i++)
            {
                var rd = roads[i];
                if (TopoIsProtectedRoad(rd) || rd.widthMeters > 7.5f || TopoPolyLength(rd.pointsXZ) < 38f) continue;
                if (deg[sNode[i]] >= 3) TopoTryRelaxOneHook(roads, i, false, blocks, blockGrid);
                if (deg[eNode[i]] >= 3) TopoTryRelaxOneHook(roads, i, true, blocks, blockGrid);
            }
        }

        private static void TopoTryRelaxOneHook(
            List<RoadPolyline> roads, int idx, bool atEnd, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            var rd = roads[idx];
            var pts = new List<Vector2>(rd.pointsXZ);
            if (!atEnd) pts.Reverse();
            var len = TopoPolyLength(pts);
            var jPos = pts[pts.Count - 1];
            var p7 = TopoSampleAtFrac(pts, Mathf.Clamp01(1f - 7f / len));
            var p20 = TopoSampleAtFrac(pts, Mathf.Clamp01(1f - 20f / len));
            var shortHook = Vector2.Dot((jPos - p7).normalized, (p7 - p20).normalized) < 0.40f;
            var p12 = TopoSampleAtFrac(pts, Mathf.Clamp01(1f - 12f / len));
            var p16 = TopoSampleAtFrac(pts, Mathf.Clamp01(1f - 16f / len));
            var p30 = TopoSampleAtFrac(pts, Mathf.Clamp01(1f - 30f / len));
            var wideHook = len >= 52f && Vector2.Dot((jPos - p12).normalized, (p16 - p30).normalized) < 0.45f;
            if (!shortHook && !wideHook) return;

            var cuts = shortHook ? new[] { 22f, 28f, 18f } : new[] { 34f, 28f, 24f };
            var hw = Mathf.Max(2.5f, rd.widthMeters * 0.5f);
            for (var c = 0; c < cuts.Length; c++)
            {
                if (len - cuts[c] < 14f) continue;
                var kept = TopoTrimSpurPoints(pts, false, len - cuts[c]);
                if (kept.Count < 2) continue;
                var kEnd = kept[kept.Count - 1];
                var endTan = (kEnd - kept[kept.Count - 2]).normalized;
                var tangCtrl = kEnd + endTan * (Vector2.Distance(kEnd, jPos) * 0.38f);
                var ctrl = Vector2.Lerp(tangCtrl, 0.5f * (kEnd + jPos), shortHook ? 0.15f : 0.40f);
                var arc = TopoBuildQuadArc(kEnd, ctrl, jPos, 6);
                var blocked = false;
                for (var s = 0; s < arc.Count - 1; s++)
                    if (TopoHasBlockNearPoint(arc[s], hw + 1.8f, blocks, blockGrid)) { blocked = true; break; }
                if (blocked || TopoCrossesOtherRoad(arc, roads, idx)) continue;
                kept.AddRange(arc);
                if (!atEnd) kept.Reverse();
                rd.pointsXZ = kept;
                if (rd.profileY != null && rd.profileY.Count > 0) rd.profileY.Clear();
                return;
            }
        }

        // --- Compact C# 9.0 geometric helpers ---
        private static List<Vector2> TopoBuildQuadArc(Vector2 p0, Vector2 ctrl, Vector2 p1, int steps)
        {
            var arc = new List<Vector2>(steps);
            for (var s = 1; s <= steps; s++)
            {
                var t = (float)s / steps; var inv = 1f - t;
                arc.Add(inv * inv * p0 + 2f * inv * t * ctrl + t * t * p1);
            }
            return arc;
        }

        private static float TopoMaxOffsetFromChord(List<Vector2> pts)
        {
            var maxOff = 0f; var last = pts[pts.Count - 1];
            for (var k = 1; k < pts.Count - 1; k++)
                maxOff = Mathf.Max(maxOff, PointSegmentDistance(pts[k], pts[0], last));
            return maxOff;
        }

        private static bool TopoHasBlockNearInteriorSpan(
            List<Vector2> pts, float f0, float f1, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> grid, float radius)
        {
            for (var s = 0; s <= 6; s++)
                if (TopoHasBlockNearPoint(TopoSampleAtFrac(pts, f0 + (f1 - f0) * (s / 6f)), radius, blocks, grid)) return true;
            return false;
        }

        private static List<Vector2> TopoBuildLoopPolygon(List<Vector2> selfPts, List<int> altRoadIdxs, List<RoadPolyline> roads)
        {
            var poly = new List<Vector2>(selfPts);
            var used = new bool[altRoadIdxs.Count];
            var cur = poly[poly.Count - 1];
            for (var step = 0; step < altRoadIdxs.Count; step++)
            {
                var best = -1; var bestRev = false; var bestD = float.MaxValue;
                for (var k = 0; k < altRoadIdxs.Count; k++)
                {
                    if (used[k]) continue;
                    var aPts = roads[altRoadIdxs[k]].pointsXZ;
                    var d0 = Vector2.Distance(cur, aPts[0]);
                    var d1 = Vector2.Distance(cur, aPts[aPts.Count - 1]);
                    if (d0 < bestD) { bestD = d0; best = k; bestRev = false; }
                    if (d1 < bestD) { bestD = d1; best = k; bestRev = true; }
                }
                if (best < 0) break;
                used[best] = true;
                var seg = roads[altRoadIdxs[best]].pointsXZ;
                if (!bestRev) for (var p = 1; p < seg.Count; p++) poly.Add(seg[p]);
                else for (var p = seg.Count - 2; p >= 0; p--) poly.Add(seg[p]);
                cur = poly[poly.Count - 1];
            }
            return poly;
        }

        private static bool TopoHasBlockInsidePolygon(
            List<Vector2> poly, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> grid)
        {
            if (poly == null || poly.Count < 3 || blocks == null || blocks.Count == 0) return false;
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            for (var i = 0; i < poly.Count; i++)
            {
                var p = poly[i];
                if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x;
                if (p.y < minZ) minZ = p.y; if (p.y > maxZ) maxZ = p.y;
            }
            var x0 = Mathf.FloorToInt(minX / TopoBlockCellMeters); var x1 = Mathf.FloorToInt(maxX / TopoBlockCellMeters);
            var z0 = Mathf.FloorToInt(minZ / TopoBlockCellMeters); var z1 = Mathf.FloorToInt(maxZ / TopoBlockCellMeters);
            var seen = new HashSet<int>();
            for (var gx = x0; gx <= x1; gx++)
            for (var gz = z0; gz <= z1; gz++)
            {
                if (!grid.TryGetValue(((long)gx << 32) ^ (uint)gz, out var bucket)) continue;
                for (var b = 0; b < bucket.Count; b++)
                {
                    var bi = bucket[b];
                    if (!seen.Add(bi)) continue;
                    var ctr = blocks[bi].Bounds.center;
                    if (ctr.x >= minX && ctr.x <= maxX && ctr.y >= minZ && ctr.y <= maxZ && TopoPointInPoly2D(ctr, poly))
                        return true;
                }
            }
            return false;
        }

        private static bool TopoPointInPoly2D(Vector2 p, List<Vector2> poly)
        {
            var inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                var pi = poly[i]; var pj = poly[j];
                if ((pi.y > p.y) != (pj.y > p.y) && p.x < (pj.x - pi.x) * (p.y - pi.y) / (pj.y - pi.y + 1e-9f) + pi.x)
                    inside = !inside;
            }
            return inside;
        }
    }
}
