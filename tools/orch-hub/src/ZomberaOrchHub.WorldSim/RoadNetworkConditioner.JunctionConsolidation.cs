// RoadNetworkConditioner.JunctionConsolidation.cs — Macro topology passes for iter44:
// 1. Prunes vacant double-bent 2-hop bypass loops enclosing empty grass parcels (#7)
// 2. Prunes shallow-angle vacant triangular scrap links & crowded 5-arm diagonals (#3, #4)
// 3. Relaxes tight endpoint approach hooks entering junctions (#3 polish).

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadNetworkConditioner
    {
        private const float MaxVacantBypassLenM = 138.0f;
        private const float MinVacantBypassRatio = 1.15f;
        private const float MinVacantBypassApexM = 14.0f;
        private const float MaxShallowLinkLenM = 98.0f;
        private const float ShallowTriggerMinDot = 0.56f;

        // --- 1. Vacant bent 2-hop bypass loop pruning (#7) ---
        private static List<RoadPolyline> PruneVacantBentBypassLoops(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 4 || buildings == null || buildings.Count == 0) return roads;
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var deg = ComputeNodeDegrees(inc);
            var bGrid = BuildBuildingGrid(buildings);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || roads[i].roadClass != RoadClass.Local || roads[i].widthMeters > 7.5f) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var pts = roads[i].pointsXZ;
                var len = TotalLength(pts);
                var chord = Vector2.Distance(pts[0], pts[^1]);
                if (len < 45f || len > MaxVacantBypassLenM || chord < 24f || len < chord * MinVacantBypassRatio) continue;
                if (MaxOffsetFromChord(pts) < MinVacantBypassApexM) continue;
                if (!TryFindTwoHopHubAlt(inc, removed, i, nA, nB, MathF.Max(140f, len * 1.40f), deg, out var e1, out var e2, out var nMid))
                    continue;
                if (!IsPreferredAltHub(roads, inc, nMid, bGrid, roads[e1.RoadIdx], roads[e2.RoadIdx])) continue;
                if (HasBuildingNearInteriorSpan(pts, 0.16f, 0.84f, bGrid, 22.0f)) continue;
                if (HasUniquelyServedBldgOnDetour(roads, removed, i, bGrid, 28.0f)) continue;
                var poly = BuildLoopPolygon(roads[i].pointsXZ, new List<int> { e1.RoadIdx, e2.RoadIdx }, roads);
                if (HasBuildingInsidePolygon(poly, bGrid)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }

        private static bool TryFindTwoHopHubAlt(
            List<AdjEdge>[] inc, bool[] removed, int skipIdx, int nA, int nB, float maxAltLen, int[] deg,
            out AdjEdge best1, out AdjEdge best2, out int bestMid)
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

        private static bool IsPreferredAltHub(
            List<RoadPolyline> roads, List<AdjEdge>[] inc, int nMid,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, RoadPolyline r1, RoadPolyline r2)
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
            return HasBuildingNearInteriorSpan(r1.pointsXZ, 0.1f, 0.9f, bGrid, 22f)
                || HasBuildingNearInteriorSpan(r2.pointsXZ, 0.1f, 0.9f, bGrid, 22f);
        }

        // --- 2. Shallow-angle vacant triangular scrap & 5-arm diagonal pruning (#3, #4) ---
        private static List<RoadPolyline> PruneShallowVacantTriangularLinks(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 4 || buildings == null || buildings.Count == 0) return roads;
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var deg = ComputeNodeDegrees(inc);
            var bGrid = BuildBuildingGrid(buildings);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || roads[i].roadClass != RoadClass.Local || roads[i].widthMeters > 6.5f) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var len = TotalLength(roads[i].pointsXZ);
                if (len < 30f || len > MaxShallowLinkLenM) continue;
                if (!HasShallowOrCrowdedWiderTrigger(roads, inc, deg, removed, i, nA, nB)) continue;
                if (!TryFindShortPathRoads(inc, removed, i, nA, nB, 3, MathF.Max(142f, len * 2.55f), out var altRoads)) continue;
                if (!HasStrongerRoadInSet(roads, altRoads, roads[i].widthMeters + 1.5f)) continue;
                if (MaxClearDistToRoadSet(roads, i, altRoads) > 34.0f) continue;
                if (HasUniquelyServedBldgOnDetour(roads, removed, i, bGrid, 26.0f)) continue;
                var poly = BuildLoopPolygon(roads[i].pointsXZ, altRoads, roads);
                if (HasBuildingInsidePolygon(poly, bGrid)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }

        private static bool HasShallowOrCrowdedWiderTrigger(
            List<RoadPolyline> roads, List<AdjEdge>[] inc, int[] deg, bool[] removed, int idx, int nA, int nB) =>
            HasShallowOrCrowdedAtNode(roads, inc, deg, removed, idx, nA, false)
            || HasShallowOrCrowdedAtNode(roads, inc, deg, removed, idx, nB, true);

        private static bool HasShallowOrCrowdedAtNode(
            List<RoadPolyline> roads, List<AdjEdge>[] inc, int[] deg, bool[] removed, int idx, int node, bool atEnd)
        {
            var es = inc[node];
            if (es == null) return false;
            var pts = roads[idx].pointsXZ;
            var jPos = atEnd ? pts[^1] : pts[0];
            var selfDir = ((atEnd ? SampleFromEnd(pts, 16f) : SampleFromStart(pts, 16f)) - jPos).normalized;
            var minWiderW = roads[idx].widthMeters + 2.0f;
            for (var k = 0; k < es.Count; k++)
            {
                var e = es[k];
                if (e.RoadIdx == idx || removed[e.RoadIdx]) continue;
                var oRd = roads[e.RoadIdx];
                if (oRd.widthMeters < minWiderW && oRd.roadClass == RoadClass.Local) continue;
                if (e.Length <= 26.0f && deg[e.OtherNode] >= 3) return true;
                var oPts = oRd.pointsXZ;
                var oDir = ((e.AtEnd ? SampleFromEnd(oPts, 16f) : SampleFromStart(oPts, 16f)) - jPos).normalized;
                if (Vector2.Dot(selfDir, oDir) >= ShallowTriggerMinDot) return true;
            }
            return false;
        }

        // --- 3. Relax tight endpoint approach hooks entering junctions (#3 polish) ---
        private static void RelaxSharpEndpointApproachHooks(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 3) return;
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var deg = ComputeNodeDegrees(inc);
            var bGrid = BuildBuildingGrid(buildings ?? new List<WorldSimBuildingMeta>());
            var rGrid = BuildSegmentGrid(roads);

            for (var i = 0; i < roads.Count; i++)
            {
                var rd = roads[i];
                if (rd.roadClass != RoadClass.Local || rd.widthMeters > 7.5f || TotalLength(rd.pointsXZ) < 38f) continue;
                if (deg[sNode[i]] >= 3) TryRelaxOneApproachHook(roads, i, false, bGrid, rGrid);
                if (deg[eNode[i]] >= 3) TryRelaxOneApproachHook(roads, i, true, bGrid, rGrid);
            }
        }

        private static void TryRelaxOneApproachHook(
            List<RoadPolyline> roads, int idx, bool atEnd,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, Dictionary<long, List<int>> rGrid)
        {
            var rd = roads[idx];
            var pts = new List<Vector2>(rd.pointsXZ);
            if (!atEnd) pts.Reverse();
            var tot = TotalLength(pts);
            var jPos = pts[^1];
            var p7 = SampleFromEnd(pts, 7f);
            var p20 = SampleFromEnd(pts, 20f);
            var shortHook = Vector2.Dot((jPos - p7).normalized, (p7 - p20).normalized) < 0.40f;
            var p12 = SampleFromEnd(pts, 12f);
            var p16 = SampleFromEnd(pts, 16f);
            var p30 = SampleFromEnd(pts, 30f);
            var wideHook = tot >= 52f && Vector2.Dot((jPos - p12).normalized, (p16 - p30).normalized) < 0.45f;
            if (!shortHook && !wideHook) return;

            var cuts = shortHook ? new[] { 22f, 28f, 18f } : new[] { 34f, 28f, 24f };
            var hw = MathF.Max(2.5f, rd.widthMeters * 0.5f);
            for (var c = 0; c < cuts.Length; c++)
            {
                if (tot - cuts[c] < 14f) continue;
                var kept = TruncatePolylineFromStart(pts, tot - cuts[c], out var endTan);
                if (kept.Count < 2) continue;
                var span = Vector2.Distance(kept[^1], jPos);
                var tangCtrl = kept[^1] + endTan * (span * 0.38f);
                var ctrl = Vector2.Lerp(tangCtrl, 0.5f * (kept[^1] + jPos), shortHook ? 0.15f : 0.40f);
                var arc = BuildQuadArc(kept[^1], ctrl, jPos, 6);
                if (HasBuildingOnArc(arc, hw, bGrid, 1.8f)) continue;
                if (CrossesAnyOtherRoadMultiSeg(arc, roads, rGrid, idx)) continue;
                kept.AddRange(arc);
                if (!atEnd) kept.Reverse();
                rd.pointsXZ = kept;
                rd.profileY = new List<float>(kept.Count);
                return;
            }
        }

        // --- Compact geometric helpers ---
        private static float MaxOffsetFromChord(List<Vector2> pts)
        {
            float maxOff = 0f;
            for (var k = 1; k < pts.Count - 1; k++)
                maxOff = MathF.Max(maxOff, DistPointToSeg2D(pts[k], pts[0], pts[^1]));
            return maxOff;
        }

        private static bool HasBuildingNearInteriorSpan(
            List<Vector2> pts, float f0, float f1, Dictionary<long, List<WorldSimBuildingMeta>> bGrid, float radius)
        {
            for (var s = 0; s <= 6; s++)
            {
                var p = SamplePolylineAtFrac(pts, f0 + (f1 - f0) * (s / 6f));
                if (HasBuildingNearPoint(p, 0f, bGrid, radius)) return true;
            }
            return false;
        }

        private static List<Vector2> BuildLoopPolygon(List<Vector2> selfPts, List<int> altRoadIdxs, List<RoadPolyline> roads)
        {
            var poly = new List<Vector2>(selfPts);
            var used = new bool[altRoadIdxs.Count];
            var cur = poly[^1];
            for (var step = 0; step < altRoadIdxs.Count; step++)
            {
                var best = -1; var bestRev = false; var bestD = float.MaxValue;
                for (var k = 0; k < altRoadIdxs.Count; k++)
                {
                    if (used[k]) continue;
                    var aPts = roads[altRoadIdxs[k]].pointsXZ;
                    var d0 = Vector2.Distance(cur, aPts[0]);
                    var d1 = Vector2.Distance(cur, aPts[^1]);
                    if (d0 < bestD) { bestD = d0; best = k; bestRev = false; }
                    if (d1 < bestD) { bestD = d1; best = k; bestRev = true; }
                }
                if (best < 0) break;
                used[best] = true;
                var seg = roads[altRoadIdxs[best]].pointsXZ;
                if (!bestRev) for (var p = 1; p < seg.Count; p++) poly.Add(seg[p]);
                else for (var p = seg.Count - 2; p >= 0; p--) poly.Add(seg[p]);
                cur = poly[^1];
            }
            return poly;
        }

        private static bool HasBuildingInsidePolygon(List<Vector2> poly, Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            if (poly == null || poly.Count < 3) return false;
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            for (var i = 0; i < poly.Count; i++)
            {
                var p = poly[i];
                if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x;
                if (p.y < minZ) minZ = p.y; if (p.y > maxZ) maxZ = p.y;
            }
            int gx0 = (int)MathF.Floor(minX / 32f), gx1 = (int)MathF.Floor(maxX / 32f);
            int gz0 = (int)MathF.Floor(minZ / 32f), gz1 = (int)MathF.Floor(maxZ / 32f);
            for (var gx = gx0; gx <= gx1; gx++)
            for (var gz = gz0; gz <= gz1; gz++)
            {
                if (!bGrid.TryGetValue(CellKey(gx, gz), out var bucket)) continue;
                for (var b = 0; b < bucket.Count; b++)
                {
                    var m = bucket[b];
                    if (m.X < minX || m.X > maxX || m.Z < minZ || m.Z > maxZ) continue;
                    if (PointInPolygon2D(new Vector2(m.X, m.Z), poly)) return true;
                }
            }
            return false;
        }

        private static bool PointInPolygon2D(Vector2 p, List<Vector2> poly)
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

        private static void SmoothCollectorBendBulges(List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var bGrid = BuildBuildingGrid(buildings ?? new List<WorldSimBuildingMeta>());
            var rGrid = BuildSegmentGrid(roads);
            for (var i = 0; i < roads.Count; i++)
            {
                var rd = roads[i];
                if (rd.roadClass != RoadClass.Local || rd.widthMeters < 8.5f || rd.pointsXZ == null || rd.pointsXZ.Count < 5) continue;
                if (clusters[sNode[i]].Deg < 3 || clusters[eNode[i]].Deg < 3) continue;
                var len = TotalLength(rd.pointsXZ);
                if (len < 22f || len > 140f) continue;
                var res = ResampleUniform(rd.pointsXZ, 4.0f);
                if (res.Count < 6 || !HasCollectorBulgeOrSag(res)) continue;
                var relaxed = new List<Vector2>(res);
                var hw = rd.widthMeters * 0.5f;
                for (var it = 0; it < 36; it++)
                {
                    var maxMove = 0f;
                    for (var k = 1; k < relaxed.Count - 1; k++)
                    {
                        var cand = Vector2.Lerp(relaxed[k], 0.5f * (relaxed[k - 1] + relaxed[k + 1]), 0.42f);
                        if (!IsBendMoveBuildingSafe(relaxed[k], cand, hw, bGrid, 1.6f)) continue;
                        var mv = Vector2.Distance(relaxed[k], cand);
                        if (mv > maxMove) maxMove = mv;
                        relaxed[k] = cand;
                    }
                    if (maxMove < 0.015f) break;
                }
                if (CrossesAnyOtherRoadMultiSeg(relaxed, roads, rGrid, i)) continue;
                rd.pointsXZ = relaxed;
                rd.profileY = new List<float>(relaxed.Count);
            }
        }

        private static bool HasCollectorBulgeOrSag(List<Vector2> res)
        {
            var chord = Vector2.Distance(res[0], res[^1]);
            if (chord < 18f) return false;
            var maxOff = MaxOffsetFromChord(res);
            if (res.Count <= 12 && maxOff >= 4.0f) return true;
            var turns = ComputeWindowTurns(res, 2);
            float maxAbs = 0f; int pos = 0, neg = 0;
            for (var k = 2; k < turns.Length - 2; k++)
            {
                if (MathF.Abs(turns[k]) > maxAbs) maxAbs = MathF.Abs(turns[k]);
                if (turns[k] > 0.25f) pos++; else if (turns[k] < -0.25f) neg++;
            }
            return maxAbs >= 0.72f || (maxOff >= 8.5f && pos > 0 && neg > 0 && res.Count <= 28);
        }
    }
}
