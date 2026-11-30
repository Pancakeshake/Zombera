// RoadNetworkConditioner.MicroLoopsAndElbows.cs — Macro topology passes for iter47:
// 1. Prunes pinched curb-sized 180-deg self-loop / teardrop return hooks beside junctions (#3)
// 2. Prunes shortest transverse return leg of tiny <= 850 m^2 micro-loops wrapping <= 1 small
//    building with crowded <= 24m back-to-back junction spacing (#4)
// 3. Replaces sharp pointed interior bend elbows (even beside an adjacent house) with a smooth
//    G1 continuous-radius two-piece Hermite curve shifted clear of the house (#8).

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadNetworkConditioner
    {
        private const float MaxPinchedSelfLoopLenM = 85.0f;
        private const float MaxPinchedSelfLoopDiamM = 32.0f;
        private const float MaxMicroTriReturnLenM = 34.0f;
        private const float MaxMicroTriAltLenM = 95.0f;
        private const float MaxMicroTriAreaSqM = 860.0f;
        private const float MaxMicroTriCrowdHopM = 24.0f;
        private const float MaxSharpElbowDot = 0.35f;

        private static List<RoadPolyline> CleanMicroLoopsAndPointedElbows(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads == null || roads.Count < 2) return roads;
            var cur = PrunePinchedSelfLoops(roads, buildings);
            var afterMicro = PruneMicroSingleBuildingLoops(cur, buildings);
            if (!ReferenceEquals(afterMicro, cur)) cur = MergeSameClassDeg2Chains(afterMicro);
            var afterBack = PruneBacksideSliverLoops(cur, buildings);
            if (!ReferenceEquals(afterBack, cur)) cur = MergeSameClassDeg2Chains(afterBack);
            SmoothPointedInteriorElbows(cur, buildings);
            return cur;
        }

        // --- 1. Pinched 180-deg curb-sized self-loop pruner (#3) ---
        private static List<RoadPolyline> PrunePinchedSelfLoops(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            var clusters = BuildEndpointClusters(roads, 2.4f, out var sNode, out var eNode);
            var bGrid = BuildBuildingGrid(buildings ?? new List<WorldSimBuildingMeta>());
            var rGrid = BuildSegmentGrid(roads);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                var rd = roads[i];
                if (rd.roadClass != RoadClass.Local || rd.widthMeters > 8.0f || rd.pointsXZ == null || rd.pointsXZ.Count < 4)
                    continue;
                var pts = rd.pointsXZ;
                var isSelfLoop = sNode[i] == eNode[i] || Vector2.Distance(pts[0], pts[^1]) <= 6.0f;
                if (!isSelfLoop || clusters[sNode[i]].Deg < 3) continue;
                var len = TotalLength(pts);
                if (len < 12f || len > MaxPinchedSelfLoopLenM) continue;
                var maxDiam = 0f;
                for (var p = 1; p < pts.Count - 1; p++)
                    maxDiam = MathF.Max(maxDiam, Vector2.Distance(pts[0], pts[p]));
                if (maxDiam > MaxPinchedSelfLoopDiamM) continue;
                if (HasBuildingInsidePolygon(pts, bGrid)) continue;
                if (bGrid.Count > 0 && HasUniquelyServedBldgFast(roads, rGrid, removed, i, bGrid, 24.0f)) continue;
                removed[i] = true; any = true;
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }

        // --- 2. Micro-triangle / single-building cramped return-leg pruner (#4) ---
        private static List<RoadPolyline> PruneMicroSingleBuildingLoops(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 4 || buildings == null || buildings.Count == 0) return roads;
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var deg = ComputeNodeDegrees(inc);
            var bGrid = BuildBuildingGrid(buildings);
            var rGrid = BuildSegmentGrid(roads);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || roads[i].roadClass != RoadClass.Local || roads[i].widthMeters > 7.5f) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var pts = roads[i].pointsXZ;
                var len = TotalLength(pts);
                if (len < 12f || len > MaxMicroTriReturnLenM) continue;
                if (!TryFindShortPathRoads(inc, removed, i, nA, nB, 4, MaxMicroTriAltLenM, out var altRoads)) continue;
                if (altRoads.Count < 2 || MinEdgeLength(roads, altRoads) > MaxMicroTriCrowdHopM) continue;
                if (HasExternalStraightPartner(inc[nA], i, altRoads) || HasExternalStraightPartner(inc[nB], i, altRoads))
                    continue;

                var poly = BuildLoopPolygon(pts, altRoads, roads);
                if (ComputePolygonAreaAbs(poly) > MaxMicroTriAreaSqM) continue;
                if (CountBuildingsInsidePolygon(poly, bGrid) > 1) continue;
                if (HasUniquelyServedBldgFast(roads, rGrid, removed, i, bGrid, 22.0f)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }

        private static List<RoadPolyline> PruneBacksideSliverLoops(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 4 || buildings == null || buildings.Count == 0) return roads;
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var deg = ComputeNodeDegrees(inc);
            var bGrid = BuildBuildingGrid(buildings);
            var rGrid = BuildSegmentGrid(roads);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || roads[i].roadClass != RoadClass.Local || roads[i].widthMeters > 7.5f) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var pts = roads[i].pointsXZ;
                var len = TotalLength(pts);
                var chord = Vector2.Distance(pts[0], pts[pts.Count - 1]);
                if (len < 30f || len > 98f || len < chord * 1.08f) continue;
                if (!TryFindShortPathRoads(inc, removed, i, nA, nB, 3, 130f, out var altRoads)) continue;
                if (altRoads.Count < 2 || MinEdgeLength(roads, altRoads) > MaxMicroTriCrowdHopM) continue;
                if (HasExternalStraightPartner(inc[nA], i, altRoads, -0.88f) || HasExternalStraightPartner(inc[nB], i, altRoads, -0.88f))
                    continue;
                if (MaxClearDistToRoadSet(roads, i, altRoads) > 24.0f) continue;
                var poly = BuildLoopPolygon(pts, altRoads, roads);
                if (CountBuildingsInsidePolygon(poly, bGrid) > 1) continue;
                if (HasUniquelyServedBldgFast(roads, rGrid, removed, i, bGrid, 22.0f)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }

        private static bool HasExternalStraightPartner(List<AdjEdge> es, int selfIdx, List<int> altRoads, float negDotLim = -0.72f)
        {
            if (es == null) return false;
            Vector2 selfDir = default; var found = false;
            for (var k = 0; k < es.Count; k++)
                if (es[k].RoadIdx == selfIdx) { selfDir = es[k].OutDir; found = true; break; }
            if (!found) return false;
            for (var k = 0; k < es.Count; k++)
            {
                var r = es[k].RoadIdx;
                if (r == selfIdx || altRoads.Contains(r)) continue;
                if (Vector2.Dot(selfDir, es[k].OutDir) <= negDotLim) return true;
            }
            return false;
        }

        private static float MinEdgeLength(List<RoadPolyline> roads, List<int> idxs)
        {
            var best = float.MaxValue;
            for (var k = 0; k < idxs.Count; k++)
                best = MathF.Min(best, TotalLength(roads[idxs[k]].pointsXZ));
            return best;
        }

        private static float ComputePolygonAreaAbs(List<Vector2> poly)
        {
            if (poly == null || poly.Count < 3) return float.MaxValue;
            double sum = 0;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                sum += (double)poly[j].x * poly[i].y - (double)poly[i].x * poly[j].y;
            return (float)(Math.Abs(sum) * 0.5);
        }

        private static int CountBuildingsInsidePolygon(List<Vector2> poly, Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            if (poly == null || poly.Count < 3 || bGrid.Count == 0) return 0;
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            for (var i = 0; i < poly.Count; i++)
            {
                var p = poly[i];
                if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x;
                if (p.y < minZ) minZ = p.y; if (p.y > maxZ) maxZ = p.y;
            }
            int gx0 = (int)MathF.Floor(minX / 32f), gx1 = (int)MathF.Floor(maxX / 32f);
            int gz0 = (int)MathF.Floor(minZ / 32f), gz1 = (int)MathF.Floor(maxZ / 32f);
            var cnt = 0;
            for (var gx = gx0; gx <= gx1; gx++)
            for (var gz = gz0; gz <= gz1; gz++)
            {
                if (!bGrid.TryGetValue(CellKey(gx, gz), out var list)) continue;
                for (var b = 0; b < list.Count; b++)
                {
                    var m = list[b];
                    if (m.X < minX || m.X > maxX || m.Z < minZ || m.Z > maxZ) continue;
                    if (PointInPolygon2D(new Vector2(m.X, m.Z), poly)) cnt++;
                }
            }
            return cnt;
        }

        // --- 3. Sharp pointed interior elbow continuous-radius smoother (#8) ---
        private static void SmoothPointedInteriorElbows(List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            var bGrid = BuildBuildingGrid(buildings ?? new List<WorldSimBuildingMeta>());
            var rGrid = BuildSegmentGrid(roads);
            for (var i = 0; i < roads.Count; i++)
            {
                var rd = roads[i];
                if (rd.roadClass != RoadClass.Local || rd.pointsXZ == null || rd.pointsXZ.Count < 6) continue;
                if (TotalLength(rd.pointsXZ) < 60f) continue;
                var res = ResampleUniform(rd.pointsXZ, 4.0f);
                if (res.Count < 16) continue;
                var hw = MathF.Max(2.5f, rd.widthMeters * 0.5f);
                var modified = false;
                for (var pass = 0; pass < 3; pass++)
                {
                    if (!TrySmoothOnePointedElbow(res, hw, roads, rGrid, i, bGrid, out var next)) break;
                    res = next; modified = true;
                }
                if (!modified) continue;
                rd.pointsXZ = res;
                rd.profileY = new List<float>(res.Count);
            }
        }

        private static bool TrySmoothOnePointedElbow(
            List<Vector2> res, float hw, List<RoadPolyline> roads, Dictionary<long, List<int>> rGrid,
            int selfIdx, Dictionary<long, List<WorldSimBuildingMeta>> bGrid, out List<Vector2> next)
        {
            next = res;
            var apexK = FindSharpestPointedElbow(res, out _, out _);
            if (apexK < 0) return false;
            var fracs = new[] { 0f, 0.30f, 0.60f, 0.85f, 1.00f };
            var armSamples = new[] { 10, 8, 6 };

            for (var ai = 0; ai < armSamples.Length; ai++)
            {
                var arm = armSamples[ai];
                int k0 = apexK - arm, k1 = apexK + arm;
                if (k0 < 2 || k1 > res.Count - 3) continue;
                Vector2 pA = res[k0], pB = res[k1], pApex = res[apexK];
                var tA = (res[k0] - res[k0 - 2]).normalized;
                var tB = (res[k1 + 2] - res[k1]).normalized;
                if (Vector2.Dot(tA, (pApex - pA).normalized) < 0.45f || Vector2.Dot(tB, (pB - pApex).normalized) < 0.45f)
                    continue;
                var tQ = (pB - pA).normalized;
                var baseMid = 0.25f * pA + 0.5f * pApex + 0.25f * pB;

                for (var si = 0; si < fracs.Length; si++)
                {
                    var q = Vector2.Lerp(baseMid, pApex, fracs[si]);
                    if (Vector2.Dot((q - pA).normalized, tA) < 0.35f || Vector2.Dot((pB - q).normalized, tB) < 0.35f)
                        continue;
                    var arc = BuildG1TwoPieceHermite(pA, tA, q, tQ, pB, tB);
                    if (HasBuildingBoxNearPolyline(arc, hw, bGrid, 2.4f)) continue;
                    if (CrossesAnyOtherRoadMultiSeg(arc, roads, rGrid, selfIdx)) continue;
                    var merged = new List<Vector2>(k0 + arc.Count + (res.Count - k1));
                    for (var k = 0; k < k0; k++) merged.Add(res[k]);
                    merged.AddRange(arc);
                    for (var k = k1 + 1; k < res.Count; k++) merged.Add(res[k]);
                    next = merged;
                    return true;
                }
            }
            return false;
        }

        private static int FindSharpestPointedElbow(List<Vector2> res, out Vector2 bestIn, out Vector2 bestOut)
        {
            bestIn = default; bestOut = default;
            var bestK = -1; var minDot = MaxSharpElbowDot;
            for (var k = 6; k < res.Count - 6; k++)
            {
                var dIn = res[k] - res[k - 4];
                var dOut = res[k + 4] - res[k];
                if (dIn.sqrMagnitude < 100f || dOut.sqrMagnitude < 100f) continue;
                var uIn = dIn.normalized; var uOut = dOut.normalized;
                var dot = Vector2.Dot(uIn, uOut);
                if (dot >= minDot) continue;
                // Require genuinely sharp pointed elbow (tight 8m bend + crisp 4m local kink, not an already-rounded curve)
                var locIn = (res[k] - res[k - 2]).normalized;
                var locOut = (res[k + 2] - res[k]).normalized;
                if (Vector2.Dot(locIn, locOut) > 0.38f) continue;
                var minD1 = 1f;
                for (var j = k - 1; j <= k + 1; j++)
                    minD1 = MathF.Min(minD1, Vector2.Dot((res[j] - res[j - 1]).normalized, (res[j + 1] - res[j]).normalized));
                if (minD1 > 0.68f) continue;
                minDot = dot; bestK = k; bestIn = uIn; bestOut = uOut;
            }
            return bestK;
        }

        private static List<Vector2> BuildG1TwoPieceHermite(
            Vector2 pA, Vector2 tA, Vector2 q, Vector2 tQ, Vector2 pB, Vector2 tB)
        {
            var pts = new List<Vector2>(17);
            AppendCubicPiece(pts, pA, tA, q, tQ, 8, true, 0.36f, 0.42f);
            AppendCubicPiece(pts, q, tQ, pB, tB, 8, false, 0.42f, 0.36f);
            return pts;
        }

        private static void AppendCubicPiece(
            List<Vector2> dst, Vector2 p0, Vector2 t0, Vector2 p1, Vector2 t1, int steps, bool includeStart, float f0, float f1)
        {
            var len = MathF.Max(1f, Vector2.Distance(p0, p1));
            var c0 = p0 + t0 * (len * f0);
            var c1 = p1 - t1 * (len * f1);
            for (var s = includeStart ? 0 : 1; s <= steps; s++)
            {
                var t = (float)s / steps; var inv = 1f - t;
                dst.Add(inv * inv * inv * p0 + 3f * inv * inv * t * c0 + 3f * inv * t * t * c1 + t * t * t * p1);
            }
        }
    }
}
