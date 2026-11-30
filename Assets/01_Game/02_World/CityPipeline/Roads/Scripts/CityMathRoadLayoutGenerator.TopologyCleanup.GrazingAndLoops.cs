using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    // Upstream iter48 macro topology cleanup (mirroring RoadNetworkConditioner.GrazingAndLoops):
    // 1. Prunes vacant bowed 1-edge bypass loops off wider corridors enclosing empty grass blocks (#7)
    // 2. Relocates grazing acute diagonal side-street merges & converging parcel-squeezing diagonals
    //    back upstream into crisp >= 68 deg cubic-Hermite T-junctions (#2, #4)
    // 3. Trims ultra-short <= 26 m dead-end corner projection stubs whose neighbors already have frontage (#8).
    public static partial class CityMathRoadLayoutGenerator
    {
        private const float TopoMinVacantLoopLenM = 65f;
        private const float TopoMaxVacantLoopLenM = 220f;
        private const float TopoMinVacantLoopOffM = 18f;
        private const float TopoMaxCornerStubLenM = 24f;
        private const float TopoGrazingNearMinDot = 0.68f;
        private const float TopoGrazingMidMinDot = 0.82f;

        private static List<RoadPolyline> TopoCleanGrazingLoopsAndStubs(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads == null || roads.Count < 3) return roads;
            var touched = new List<Vector2>();
            var cur = TopoPruneVacantCorridorLoops(roads, blocks, blockGrid, touched);
            if (touched.Count > 0) { cur = TopoMergeDeg2Near(cur, touched); touched.Clear(); }

            cur = TopoRelocateGrazingMerges(cur, blocks, blockGrid, touched);
            if (touched.Count > 0) { cur = TopoMergeDeg2Near(cur, touched); touched.Clear(); }

            cur = TopoPruneShortCornerStubs(cur, blocks, blockGrid, touched);
            if (touched.Count > 0) cur = TopoMergeDeg2Near(cur, touched);
            return cur;
        }

        private static List<RoadPolyline> TopoMergeDeg2Near(List<RoadPolyline> roads, List<Vector2> nearPts)
        {
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var removed = new bool[roads.Count];
            var any = false;
            for (var n = 0; n < nodes.Count; n++)
            {
                if (deg[n] != 2 || inc[n] == null || inc[n].Count != 2 || !TopoIsNearAny(nodes[n], nearPts, 3f)) continue;
                var e0 = inc[n][0]; var e1 = inc[n][1];
                if (e0.RoadIdx == e1.RoadIdx || removed[e0.RoadIdx] || removed[e1.RoadIdx]) continue;
                var r0 = roads[e0.RoadIdx]; var r1 = roads[e1.RoadIdx];
                if (TopoIsProtectedRoad(r0) || TopoIsProtectedRoad(r1) || Mathf.Abs(r0.widthMeters - r1.widthMeters) > 0.5f) continue;
                r0.pointsXZ = TopoJoinDeg2Pair(r0.pointsXZ, sNode[e0.RoadIdx] == n, r1.pointsXZ, sNode[e1.RoadIdx] == n);
                if (r0.profileY != null && r0.profileY.Count > 0) r0.profileY.Clear();
                removed[e1.RoadIdx] = true; any = true;
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        private static bool TopoIsNearAny(Vector2 p, List<Vector2> pts, float maxDist)
        {
            var lim2 = maxDist * maxDist;
            for (var i = 0; i < pts.Count; i++)
                if ((p - pts[i]).sqrMagnitude <= lim2) return true;
            return false;
        }

        // --- 1. Vacant bowed 1-edge corridor bypass loop pruner (#7) ---
        private static List<RoadPolyline> TopoPruneVacantCorridorLoops(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid, List<Vector2> touched)
        {
            if (roads.Count < 4 || blocks.Count == 0) return roads;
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
                if (len < TopoMinVacantLoopLenM || len > TopoMaxVacantLoopLenM || chord < 30f || len < chord * 1.10f) continue;
                if (TopoMaxOffsetFromChord(pts) < TopoMinVacantLoopOffM) continue;
                var maxAlt = Mathf.Min(245f, len * 1.48f);
                if (!TopoFindShortAltRoadSet(inc, removed, i, nA, nB, 3, maxAlt, out var altRoads)) continue;
                if (!TopoHasWiderRoad(roads, altRoads, roads[i].widthMeters + 0.9f)) continue;
                if (TopoHasExtStraightPartner(inc[nA], i, altRoads, -0.78f) || TopoHasExtStraightPartner(inc[nB], i, altRoads, -0.78f))
                    continue;
                if (TopoHasInteriorBlock(roads[i], blocks, blockGrid, 16f, 18f)) continue;
                var poly = TopoBuildLoopPolygon(pts, altRoads, roads);
                if (TopoCountBlocksInsidePolygon(poly, blocks, blockGrid) > 0) continue;
                if (TopoHasUniquelyServedBlock(roads, removed, i, blocks, blockGrid)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
                touched.Add(nodes[nA]); touched.Add(nodes[nB]);
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        // --- 2. Grazing acute diagonal merge & converging parcel-sliver relocator (#2, #4) ---
        private static List<RoadPolyline> TopoRelocateGrazingMerges(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid, List<Vector2> touchedNodes)
        {
            if (roads.Count < 4) return roads;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var extraSplits = new List<RoadPolyline>();
            var touched = new HashSet<int>();

            for (var n = 0; n < nodes.Count; n++)
            {
                var es = inc[n];
                if (es == null || es.Count < 3) continue;
                for (var a = 0; a < es.Count; a++)
                for (var b = 0; b < es.Count; b++)
                {
                    if (a == b) continue;
                    var sideE = es[a]; var mainE = es[b];
                    if (deg[sideE.OtherNode] < 2) continue;
                    if (touched.Contains(sideE.RoadIdx) || touched.Contains(mainE.RoadIdx)) continue;
                    if (TopoTryRelocateGrazingPair(roads, sideE, mainE, nodes[n], blocks, blockGrid, extraSplits))
                    {
                        touched.Add(sideE.RoadIdx); touched.Add(mainE.RoadIdx);
                        touchedNodes.Add(nodes[n]);
                    }
                }
            }
            if (extraSplits.Count == 0) return roads;
            var merged = new List<RoadPolyline>(roads.Count + extraSplits.Count);
            merged.AddRange(roads); merged.AddRange(extraSplits);
            return merged;
        }

        private static bool TopoTryRelocateGrazingPair(
            List<RoadPolyline> roads, TopoAdjEdge sideE, TopoAdjEdge mainE, Vector2 jPos,
            List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid, List<RoadPolyline> extraSplits)
        {
            var sideRd = roads[sideE.RoadIdx]; var mainRd = roads[mainE.RoadIdx];
            if (TopoIsProtectedRoad(sideRd) || sideRd.widthMeters > 7.5f) return false;
            if (mainRd.widthMeters < sideRd.widthMeters + 0.8f) return false;
            if (sideE.Length < 44f || mainE.Length < 55f) return false;

            var sideAtEnd = Vector2.Distance(sideRd.pointsXZ[sideRd.pointsXZ.Count - 1], jPos) <= Vector2.Distance(sideRd.pointsXZ[0], jPos);
            var mainAtEnd = Vector2.Distance(mainRd.pointsXZ[mainRd.pointsXZ.Count - 1], jPos) <= Vector2.Distance(mainRd.pointsXZ[0], jPos);
            var sidePts = new List<Vector2>(sideRd.pointsXZ);
            if (!sideAtEnd) sidePts.Reverse();
            var mainPts = new List<Vector2>(mainRd.pointsXZ);
            if (mainAtEnd) mainPts.Reverse();
            if (!TopoIsGrazingOrConvergingSliver(sidePts, sideE.Length, mainPts, mainE.Length)) return false;

            var hw = Mathf.Max(2.4f, sideRd.widthMeters * 0.5f);
            var mainTotal = TopoPolyLength(mainRd.pointsXZ);
            var mainFwd = mainAtEnd ? 1f : -1f;
            var backDists = new[] { 36f, 44f, 52f, 28f };
            var fwdSteps = new[] { 0f, 8f, 14f };

            for (var bi = 0; bi < backDists.Length; bi++)
            {
                var bd = backDists[bi];
                if (bd >= sideE.Length - 20f) continue;
                var kept = TopoTrimSpurPoints(sidePts, false, sideE.Length - bd);
                if (kept.Count < 2) continue;
                var pCut = kept[kept.Count - 1];
                var endTan = (pCut - kept[kept.Count - 2]).normalized;
                if (!TopoProjectOnPolyline(pCut, mainRd.pointsXZ, out _, out _, out var baseAlong)) continue;

                for (var fi = 0; fi < fwdSteps.Length; fi++)
                {
                    var hitAlong = baseAlong + mainFwd * fwdSteps[fi];
                    if (hitAlong < 18f || mainTotal - hitAlong < 18f) continue;
                    if (!TopoSamplePointAndTanAt(mainRd.pointsXZ, hitAlong, out var segIdx, out var pHit, out var mainTan))
                        continue;
                    if (Vector2.Distance(pHit, jPos) < 18f) continue;

                    var arc = TopoBuildSteepMergeArc(pCut, endTan, pHit, mainTan);
                    if (arc == null) continue;
                    var mainHw = Mathf.Max(3f, mainRd.widthMeters * 0.5f);
                    if (TopoHasBlockOnMergeArc(arc, pHit, mainHw, hw + 2.4f, blocks, blockGrid)) continue;
                    if (TopoArcCrossesOther(arc, roads, sideE.RoadIdx, mainE.RoadIdx)) continue;

                    var cand = new List<Vector2>(kept.Count + arc.Count);
                    cand.AddRange(kept); cand.AddRange(arc);
                    if (TopoTailHasUnservedBlock(sidePts, sideE.Length - bd, hw, cand, roads, sideE.RoadIdx, blocks, blockGrid))
                        continue;

                    if (!sideAtEnd) cand.Reverse();
                    sideRd.pointsXZ = cand;
                    if (sideRd.profileY != null && sideRd.profileY.Count > 0) sideRd.profileY.Clear();
                    TopoSplitRoadAtSegment(mainRd, segIdx, pHit, extraSplits);
                    return true;
                }
            }
            return false;
        }

        private static bool TopoIsGrazingOrConvergingSliver(
            List<Vector2> sidePts, float sideLen, List<Vector2> mainPts, float mainLen)
        {
            var jPos = sidePts[sidePts.Count - 1];
            var sideNear = (TopoSampleAtFrac(sidePts, Mathf.Clamp01(1f - 16f / sideLen)) - jPos).normalized;
            var mainNear = (TopoSampleAtFrac(mainPts, Mathf.Clamp01(16f / mainLen)) - jPos).normalized;
            if (Vector2.Dot(sideNear, mainNear) >= TopoGrazingNearMinDot
                && TopoDistToPolyline(TopoSampleAtFrac(sidePts, Mathf.Clamp01(1f - 22f / sideLen)), mainPts) <= 21f)
                return true;

            if (sideLen < 75f || mainLen < 60f) return false;
            var pMidA = TopoSampleAtFrac(sidePts, Mathf.Clamp01(1f - 28f / sideLen));
            var pMidB = TopoSampleAtFrac(sidePts, Mathf.Clamp01(1f - Mathf.Min(52f, sideLen - 10f) / sideLen));
            var mMidA = TopoSampleAtFrac(mainPts, Mathf.Clamp01(20f / mainLen));
            var mMidB = TopoSampleAtFrac(mainPts, Mathf.Clamp01(Mathf.Min(52f, mainLen - 6f) / mainLen));
            if (Vector2.Dot((pMidB - pMidA).normalized, (mMidB - mMidA).normalized) < TopoGrazingMidMinDot)
                return false;
            return TopoDistToPolyline(pMidA, mainPts) <= 24f
                && TopoDistToPolyline(TopoSampleAtFrac(sidePts, Mathf.Clamp01(1f - 44f / sideLen)), mainPts) <= 30f;
        }

        private static List<Vector2> TopoBuildSteepMergeArc(Vector2 pCut, Vector2 endTan, Vector2 pHit, Vector2 mainTan)
        {
            var chord = pHit - pCut;
            var span = chord.magnitude;
            if (span < 12f || span > 44f) return null;
            var chordDir = chord / span;
            if (Vector2.Dot(endTan, chordDir) < 0.45f) return null;

            var perp = new Vector2(-mainTan.y, mainTan.x);
            if (Vector2.Dot(perp, chordDir) < 0f) perp = -perp;
            var parComp = Mathf.Clamp(Vector2.Dot(chordDir, mainTan), -0.32f, 0.32f);
            var arriveDir = (perp * Mathf.Sqrt(1f - parComp * parComp) + mainTan * parComp).normalized;
            if (Vector2.Dot(chordDir, arriveDir) < 0.45f) return null;

            var arc = new List<Vector2>(8);
            TopoAppendCubicPiece(arc, pCut, endTan, pHit, arriveDir, 8, false, 0.36f, 0.36f);
            return arc;
        }

        private static bool TopoSamplePointAndTanAt(
            List<Vector2> pts, float dist, out int segIdx, out Vector2 pt, out Vector2 tan)
        {
            segIdx = 0; pt = pts[0]; tan = Vector2.right;
            var acc = 0f;
            for (var i = 1; i < pts.Count; i++)
            {
                var d = Vector2.Distance(pts[i - 1], pts[i]);
                if (acc + d >= dist || i == pts.Count - 1)
                {
                    segIdx = i - 1;
                    var t = d > 1e-4f ? Mathf.Clamp01((dist - acc) / d) : 0f;
                    pt = Vector2.Lerp(pts[i - 1], pts[i], t);
                    tan = d > 1e-4f ? (pts[i] - pts[i - 1]) / d : Vector2.right;
                    return d > 1e-4f;
                }
                acc += d;
            }
            return false;
        }

        private static bool TopoHasBlockOnMergeArc(
            List<Vector2> arc, Vector2 pHit, float mainHw, float marginM,
            List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            for (var s = 0; s < arc.Count - 1; s++)
            {
                if (Vector2.Distance(arc[s], pHit) <= mainHw + 0.5f) continue;
                if (TopoHasBlockNearPoint(arc[s], marginM, blocks, blockGrid)) return true;
            }
            return false;
        }

        private static bool TopoTailHasUnservedBlock(
            List<Vector2> sidePts, float cutDist, float hw, List<Vector2> relocatedPts,
            List<RoadPolyline> roads, int sideIdx, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            var total = TopoPolyLength(sidePts);
            if (total <= cutDist + 1f || blocks.Count == 0) return false;
            var seen = new HashSet<int>();
            var lim = hw + 14f;
            for (var s = 1; s <= 5; s++)
            {
                var p = TopoSampleAtFrac(sidePts, Mathf.Clamp01((cutDist + (total - cutDist) * (s / 5f)) / total));
                int gx0 = Mathf.FloorToInt((p.x - lim) / TopoBlockCellMeters), gx1 = Mathf.FloorToInt((p.x + lim) / TopoBlockCellMeters);
                int gz0 = Mathf.FloorToInt((p.y - lim) / TopoBlockCellMeters), gz1 = Mathf.FloorToInt((p.y + lim) / TopoBlockCellMeters);
                for (var gx = gx0; gx <= gx1; gx++)
                for (var gz = gz0; gz <= gz1; gz++)
                {
                    if (!blockGrid.TryGetValue(((long)gx << 32) ^ (uint)gz, out var bucket)) continue;
                    for (var k = 0; k < bucket.Count; k++)
                    {
                        var bi = bucket[k];
                        if (TopoDistPointToBlock(p, blocks[bi], lim) > lim || !seen.Add(bi)) continue;
                        var b = blocks[bi];
                        var rad = Mathf.Max(b.Bounds.width, b.Bounds.height) * 0.5f;
                        if (TopoDistToPolyline(b.Bounds.center, relocatedPts) <= rad + 18f) continue;
                        if (TopoIsBlockServedByOtherRoad(b, roads, new bool[roads.Count], sideIdx)) continue;
                        return true;
                    }
                }
            }
            return false;
        }

        // --- 3. Ultra-short dead-end corner projection stub trimmer (#8) ---
        private static List<RoadPolyline> TopoPruneShortCornerStubs(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid, List<Vector2> touched)
        {
            if (roads.Count < 3 || blocks.Count == 0) return roads;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || TopoIsProtectedRoad(roads[i]) || roads[i].widthMeters > 8f) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB) continue;
                var leafStart = deg[nA] == 1 && deg[nB] >= 3;
                var leafEnd = deg[nB] == 1 && deg[nA] >= 3;
                if (!leafStart && !leafEnd) continue;
                if (TopoPolyLength(roads[i].pointsXZ) > TopoMaxCornerStubLenM) continue;
                if (TopoHasUniquelyServedBlock(roads, removed, i, blocks, blockGrid)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
                touched.Add(nodes[leafStart ? nB : nA]);
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }
    }
}
