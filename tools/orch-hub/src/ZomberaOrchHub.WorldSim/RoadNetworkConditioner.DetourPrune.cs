// RoadNetworkConditioner.DetourPrune.cs — Macro topology passes for iter41:
// 1. Prunes single-edge acute hairpin detour loops enclosing empty grass triangles (#1)
// 2. Collapses twin diagonal Y-connectors pinching narrow unbuildable islands onto a corridor (#3)
// 3. Smooths tight back-to-back reverse S-hooks (including across deg-2 width seams) into one continuous bend (#4).

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadNetworkConditioner
    {
        private const float MinHairpinDetourLenM = 85.0f;
        private const float MaxHairpinDetourLenM = 280.0f;
        private const float MinHairpinApexOffsetM = 32.0f;
        private const float MaxTwinDiagLegM = 72.0f;
        private const float MaxTwinCorridorM = 95.0f;
        private const float MaxTwinClearAltM = 21.0f;
        private const float MinSHookTurnRad = 1.22f; // ~70 deg across k+-4 bend window

        // --- 1. Single-edge acute hairpin detour loop pruning (#1) ---
        private static List<RoadPolyline> PruneAcuteHairpinDetourLoops(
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
                if (removed[i] || roads[i].roadClass != RoadClass.Local) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var pts = roads[i].pointsXZ;
                var len = TotalLength(pts);
                var chord = Vector2.Distance(pts[0], pts[^1]);
                if (len < MinHairpinDetourLenM || len > MaxHairpinDetourLenM || chord < 20f || len < chord * 1.65f)
                    continue;
                if (!FindSharpInteriorHairpinApex(pts, out var apex, out var apexOff) || apexOff < MinHairpinApexOffsetM)
                    continue;
                if (HasBuildingWithinRadius(apex, 24.0f, bGrid)) continue;
                if (!HasShortAlternativePath(inc, removed, i, nA, nB, maxHops: 3, maxDist: len * 1.05f)) continue;
                if (HasUniquelyServedBldgOnDetour(roads, removed, i, bGrid, 28.0f)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }

        private static bool FindSharpInteriorHairpinApex(List<Vector2> pts, out Vector2 apex, out float apexOff)
        {
            apex = default; apexOff = 0f;
            var res = ResampleUniform(pts, 6.0f);
            if (res.Count < 10) return false;
            var minDot = 1f;
            var bestK = -1;
            var first = Math.Max(4, res.Count / 6);
            var last = Math.Min(res.Count - 5, res.Count - 1 - res.Count / 6);
            for (var k = first; k <= last; k++)
            {
                var vIn = res[k - 1] - res[k - 4];
                var vOut = res[k + 4] - res[k + 1];
                if (vIn.sqrMagnitude < 16f || vOut.sqrMagnitude < 16f) continue;
                var dot = Vector2.Dot(vIn.normalized, vOut.normalized);
                if (dot < minDot) { minDot = dot; bestK = k; }
            }
            if (bestK < 0 || minDot > -0.35f) return false;
            apex = res[bestK];
            apexOff = DistPointToSeg2D(apex, pts[0], pts[^1]);
            return true;
        }

        private static bool HasUniquelyServedBldgOnDetour(
            List<RoadPolyline> roads, bool[] removed, int selfIdx,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, float maxAltRoadDistM)
        {
            var rd = roads[selfIdx];
            var hw = MathF.Max(2.4f, rd.widthMeters * 0.5f);
            var seen = new HashSet<int>();
            for (var s = 1; s <= 7; s++)
            {
                var p = SamplePolylineAtFrac(rd.pointsXZ, s / 8.0f);
                CollectNearbyBuildings(p, hw + 10.5f, bGrid, seen, out var hits);
                for (var k = 0; k < hits.Count; k++)
                    if (!IsBuildingServedByOtherRoad(hits[k], roads, removed, selfIdx, maxAltRoadDistM)) return true;
            }
            return false;
        }

        // --- 2. Twin diagonal Y-connector triangle collapse onto a through corridor (#3) ---
        private static List<RoadPolyline> PruneTwinDiagonalYConnectors(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 5 || buildings == null || buildings.Count == 0) return roads;
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var deg = ComputeNodeDegrees(inc);
            var bGrid = BuildBuildingGrid(buildings);
            var removed = new bool[roads.Count];
            var any = false;

            for (var n = 0; n < clusters.Count; n++)
            {
                if (deg[n] != 3 || inc[n] == null || inc[n].Count != 3) continue;
                if (TryCollapseTwinConnectorsAtApex(roads, clusters, inc, deg, removed, bGrid, n))
                    any = true;
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }

        private static bool TryCollapseTwinConnectorsAtApex(
            List<RoadPolyline> roads, List<(Vector2 Pos, int Deg, float Weight)> clusters,
            List<AdjEdge>[] inc, int[] deg, bool[] removed,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, int apex)
        {
            var edges = inc[apex];
            var pApex = clusters[apex].Pos;
            for (var a = 0; a < edges.Count; a++)
            for (var b = a + 1; b < edges.Count; b++)
            {
                var e1 = edges[a]; var e2 = edges[b];
                if (removed[e1.RoadIdx] || removed[e2.RoadIdx]) continue;
                if (roads[e1.RoadIdx].roadClass != RoadClass.Local || roads[e2.RoadIdx].roadClass != RoadClass.Local) continue;
                if (e1.Length > MaxTwinDiagLegM || e2.Length > MaxTwinDiagLegM) continue;
                int nA = e1.OtherNode, nB = e2.OtherNode;
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                if (!TryFindShortThroughCorridor(roads, clusters, inc, removed, e1.RoadIdx, e2.RoadIdx, nA, nB, out var corrW))
                    continue;
                var legW = MathF.Max(roads[e1.RoadIdx].widthMeters, roads[e2.RoadIdx].widthMeters);
                if (corrW < legW - 0.25f) continue;
                var clearAlt = DistPointToSeg2D(pApex, clusters[nA].Pos, clusters[nB].Pos) - 0.5f * corrW - 0.5f * legW;
                if (clearAlt >= MaxTwinClearAltM || HasBuildingInsideTriangle(clusters[nA].Pos, clusters[nB].Pos, pApex, bGrid))
                    continue;
                var drop = PickMoreAcuteTwinLeg(roads, clusters, removed, bGrid, apex, e1, e2);
                if (drop < 0) continue;
                removed[drop] = true;
                deg[apex]--;
                deg[drop == e1.RoadIdx ? nA : nB]--;
                return true;
            }
            return false;
        }

        private static bool TryFindShortThroughCorridor(
            List<RoadPolyline> roads, List<(Vector2 Pos, int Deg, float Weight)> clusters,
            List<AdjEdge>[] inc, bool[] removed, int skip1, int skip2, int nA, int nB, out float minW)
        {
            minW = 0f;
            var eA = inc[nA];
            if (eA == null) return false;
            var direct = Vector2.Distance(clusters[nA].Pos, clusters[nB].Pos);
            var maxLen = MathF.Min(MaxTwinCorridorM, direct * 1.15f + 5.0f);
            for (var i = 0; i < eA.Count; i++)
            {
                var s1 = eA[i];
                if (s1.RoadIdx == skip1 || s1.RoadIdx == skip2 || removed[s1.RoadIdx] || s1.Length > maxLen) continue;
                if (s1.OtherNode == nB) { minW = roads[s1.RoadIdx].widthMeters; return true; }
                var eM = inc[s1.OtherNode];
                if (eM == null) continue;
                for (var j = 0; j < eM.Count; j++)
                {
                    var s2 = eM[j];
                    if (s2.RoadIdx == skip1 || s2.RoadIdx == skip2 || s2.RoadIdx == s1.RoadIdx || removed[s2.RoadIdx]) continue;
                    if (s2.OtherNode != nB || s1.Length + s2.Length > maxLen) continue;
                    minW = MathF.Min(roads[s1.RoadIdx].widthMeters, roads[s2.RoadIdx].widthMeters);
                    return true;
                }
            }
            return false;
        }

        private static int PickMoreAcuteTwinLeg(
            List<RoadPolyline> roads, List<(Vector2 Pos, int Deg, float Weight)> clusters,
            bool[] removed, Dictionary<long, List<WorldSimBuildingMeta>> bGrid, int apex, AdjEdge e1, AdjEdge e2)
        {
            var free1 = !HasUniquelyServedBldgOnDetour(roads, removed, e1.RoadIdx, bGrid, 24.0f);
            var free2 = !HasUniquelyServedBldgOnDetour(roads, removed, e2.RoadIdx, bGrid, 24.0f);
            if (!free1 && !free2) return -1;
            if (free1 && !free2) return e1.RoadIdx;
            if (free2 && !free1) return e2.RoadIdx;

            var pA = clusters[e1.OtherNode].Pos; var pB = clusters[e2.OtherNode].Pos; var pX = clusters[apex].Pos;
            var corrDir = (pB - pA).normalized;
            var align1 = MathF.Abs(Vector2.Dot((pA - pX).normalized, corrDir));
            var align2 = MathF.Abs(Vector2.Dot((pB - pX).normalized, corrDir));
            if (MathF.Abs(align1 - align2) > 0.06f) return align1 > align2 ? e1.RoadIdx : e2.RoadIdx;
            return e1.Length >= e2.Length ? e1.RoadIdx : e2.RoadIdx;
        }

        private static bool HasBuildingInsideTriangle(
            Vector2 a, Vector2 b, Vector2 c, Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            var minX = MathF.Min(a.x, MathF.Min(b.x, c.x)); var maxX = MathF.Max(a.x, MathF.Max(b.x, c.x));
            var minZ = MathF.Min(a.y, MathF.Min(b.y, c.y)); var maxZ = MathF.Max(a.y, MathF.Max(b.y, c.y));
            int gx0 = (int)MathF.Floor(minX / 32f), gx1 = (int)MathF.Floor(maxX / 32f);
            int gz0 = (int)MathF.Floor(minZ / 32f), gz1 = (int)MathF.Floor(maxZ / 32f);
            for (var gx = gx0; gx <= gx1; gx++)
            for (var gz = gz0; gz <= gz1; gz++)
                if (bGrid.TryGetValue(CellKey(gx, gz), out var list))
                    for (var k = 0; k < list.Count; k++)
                        if (PointInTri2D(new Vector2(list[k].X, list[k].Z), a, b, c)) return true;
            return false;
        }

        private static bool PointInTri2D(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            var s1 = (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
            var s2 = (c.x - b.x) * (p.y - b.y) - (c.y - b.y) * (p.x - b.x);
            var s3 = (a.x - c.x) * (p.y - c.y) - (a.y - c.y) * (p.x - c.x);
            return (s1 >= 0f && s2 >= 0f && s3 >= 0f) || (s1 <= 0f && s2 <= 0f && s3 <= 0f);
        }

        // --- 3. Tight back-to-back reverse S-hook smoothing (#4) ---
        private static List<RoadPolyline> SmoothTightReverseSHooks(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 2) return roads;
            var bGrid = BuildBuildingGrid(buildings);
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var deg = ComputeNodeDegrees(inc);
            var removed = new bool[roads.Count];
            var anyRemoved = false;

            // First inspect deg-2 Local chains (including across modest width seams like 6m <-> 9m)
            for (var n = 0; n < clusters.Count; n++)
            {
                if (deg[n] != 2 || inc[n] == null || inc[n].Count != 2) continue;
                var e0 = inc[n][0]; var e1 = inc[n][1];
                if (e0.RoadIdx == e1.RoadIdx || removed[e0.RoadIdx] || removed[e1.RoadIdx]) continue;
                var r0 = roads[e0.RoadIdx]; var r1 = roads[e1.RoadIdx];
                if (r0.roadClass != RoadClass.Local || r1.roadClass != RoadClass.Local) continue;
                if (MathF.Abs(r0.widthMeters - r1.widthMeters) > 3.5f) continue;

                var combined = JoinDeg2Pair(r0.pointsXZ, sNode[e0.RoadIdx] == n, r1.pointsXZ, sNode[e1.RoadIdx] == n);
                var hw = MathF.Max(2.4f, MathF.Max(r0.widthMeters, r1.widthMeters) * 0.5f);
                if (!TrySmoothSHookPoints(combined, hw, roads, removed, e0.RoadIdx, e1.RoadIdx, bGrid, out var smoothed))
                    continue;
                r0.pointsXZ = smoothed;
                r0.widthMeters = MathF.Max(r0.widthMeters, r1.widthMeters);
                r0.profileY = new List<float>(smoothed.Count);
                removed[e1.RoadIdx] = true; anyRemoved = true;
            }

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || roads[i].roadClass != RoadClass.Local) continue;
                var hw = MathF.Max(2.4f, roads[i].widthMeters * 0.5f);
                if (!TrySmoothSHookPoints(roads[i].pointsXZ, hw, roads, removed, i, -1, bGrid, out var smoothed))
                    continue;
                roads[i].pointsXZ = smoothed;
                roads[i].profileY = new List<float>(smoothed.Count);
            }
            return anyRemoved ? FilterRemoved(roads, removed) : roads;
        }

        private static List<Vector2> JoinDeg2Pair(List<Vector2> a, bool aStartsAtNode, List<Vector2> b, bool bStartsAtNode)
        {
            var res = new List<Vector2>(a.Count + b.Count);
            if (aStartsAtNode) for (var i = a.Count - 1; i >= 0; i--) res.Add(a[i]);
            else res.AddRange(a);
            if (bStartsAtNode) for (var i = 1; i < b.Count; i++) res.Add(b[i]);
            else for (var i = b.Count - 2; i >= 0; i--) res.Add(b[i]);
            return res;
        }

        private static bool TrySmoothSHookPoints(
            List<Vector2> pts, float hw, List<RoadPolyline> roads, bool[] removed, int skipA, int skipB,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, out List<Vector2> result)
        {
            result = pts;
            var res = ResampleUniform(pts, 6.0f);
            if (res.Count < 10) return false;
            if (!FindOppositeSharpTurnPair(res, out var kA, out var kB)) return false;

            var k0 = kA <= 6 ? 0 : kA - 4;
            var k1 = res.Count - 1 - kB <= 6 ? res.Count - 1 : kB + 5;
            if (k1 - k0 < 5) return false;

            var oldSub = res.GetRange(k0, k1 - k0 + 1);
            var oldLen = TotalLength(oldSub);
            var arc = BuildSmoothSHookArc(res, k0, k1);
            var newLen = TotalLength(arc);
            if (newLen > oldLen * 0.82f) return false;
            if (bGrid.Count > 0 && HasBuildingBoxNearPolyline(arc, hw, bGrid, 2.2f)) return false;
            if (bGrid.Count > 0 && HasStrandedSHookBuilding(oldSub, arc, hw, roads, removed, skipA, skipB, bGrid))
                return false;

            var merged = new List<Vector2>(k0 + arc.Count + (res.Count - k1));
            for (var i = 0; i < k0; i++) merged.Add(res[i]);
            merged.AddRange(arc);
            for (var i = k1 + 1; i < res.Count; i++) merged.Add(res[i]);
            result = merged;
            return true;
        }

        private static bool FindOppositeSharpTurnPair(List<Vector2> res, out int bestA, out int bestB)
        {
            bestA = -1; bestB = -1;
            var n = res.Count;
            if (n < 11) return false;
            var turns = new float[n];
            for (var k = 4; k < n - 4; k++)
            {
                var vIn = res[k - 1] - res[k - 4]; var vOut = res[k + 4] - res[k + 1];
                if (vIn.sqrMagnitude < 16f || vOut.sqrMagnitude < 16f) continue;
                turns[k] = MathF.Atan2(vIn.x * vOut.y - vIn.y * vOut.x, Vector2.Dot(vIn, vOut));
            }
            var bestScore = 0f;
            for (var a = 4; a < n - 7; a++)
            {
                if (MathF.Abs(turns[a]) < MinSHookTurnRad) continue;
                for (var b = a + 3; b <= Math.Min(n - 5, a + 14); b++)
                {
                    if (MathF.Abs(turns[b]) < MinSHookTurnRad || turns[a] * turns[b] >= 0f) continue;
                    var sc = MathF.Abs(turns[a]) + MathF.Abs(turns[b]);
                    if (sc > bestScore) { bestScore = sc; bestA = a; bestB = b; }
                }
            }
            return bestA >= 0;
        }

        private static List<Vector2> BuildSmoothSHookArc(List<Vector2> res, int k0, int k1)
        {
            var p0 = res[k0]; var p1 = res[k1];
            var chord = p1 - p0; var cLen = MathF.Max(1f, chord.magnitude); var cDir = chord / cLen;
            var e0 = k0 > 0 ? (res[k0] - res[k0 - 1]).normalized : (res[1] - res[0]).normalized;
            var e1 = k1 + 1 < res.Count ? (res[k1 + 1] - res[k1]).normalized : (res[k1] - res[k1 - 1]).normalized;
            var t0 = Vector2.Lerp(e0, cDir, k0 == 0 ? 0.65f : 0.45f).normalized;
            var t1 = Vector2.Lerp(e1, cDir, k1 == res.Count - 1 ? 0.65f : 0.40f).normalized;
            var c0 = p0 + t0 * (cLen * 0.34f);
            var c1 = p1 - t1 * (cLen * 0.34f);
            var steps = Math.Clamp((int)MathF.Ceiling(cLen / 5.5f), 6, 18);
            var arc = new List<Vector2>(steps + 1);
            for (var s = 0; s <= steps; s++)
            {
                var t = (float)s / steps; var omt = 1f - t;
                arc.Add(omt * omt * omt * p0 + 3f * omt * omt * t * c0 + 3f * omt * t * t * c1 + t * t * t * p1);
            }
            return arc;
        }

        private static bool HasStrandedSHookBuilding(
            List<Vector2> oldSub, List<Vector2> newArc, float hw,
            List<RoadPolyline> roads, bool[] removed, int skipA, int skipB,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            var seen = new HashSet<int>();
            for (var s = 1; s <= 6; s++)
            {
                var p = SamplePolylineAtFrac(oldSub, s / 7.0f);
                CollectNearbyBuildings(p, hw + 9.0f, bGrid, seen, out var hits);
                for (var k = 0; k < hits.Count; k++)
                {
                    var b = hits[k];
                    var bp = new Vector2(b.X, b.Z);
                    if (DistPointToPolyline(bp, newArc) - hw <= 24.0f) continue;
                    var served = false;
                    for (var i = 0; i < roads.Count; i++)
                    {
                        if (i == skipA || i == skipB || removed[i]) continue;
                        if (DistPointToPolyline(bp, roads[i].pointsXZ) - MathF.Max(2.4f, roads[i].widthMeters * 0.5f) <= 26.0f)
                        { served = true; break; }
                    }
                    if (!served) return true;
                }
            }
            return false;
        }

        private static List<Vector2> ResampleUniform(List<Vector2> pts, float stepM)
        {
            var total = TotalLength(pts);
            var count = Math.Max(2, (int)MathF.Ceiling(total / stepM));
            var outPts = new List<Vector2>(count + 1);
            for (var s = 0; s <= count; s++) outPts.Add(SamplePolylineAtFrac(pts, (float)s / count));
            return outPts;
        }

        private static float DistPointToSeg2D(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a; var l2 = ab.sqrMagnitude;
            var t = l2 > 1e-5f ? Math.Clamp(Vector2.Dot(p - a, ab) / l2, 0f, 1f) : 0f;
            return Vector2.Distance(p, a + ab * t);
        }
    }
}
