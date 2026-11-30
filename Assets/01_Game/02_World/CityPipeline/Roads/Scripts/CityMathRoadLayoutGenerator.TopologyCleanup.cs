using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    // Upstream macro street-network topology cleanup (promoted from Orch WorldSim conditioner):
    // prunes unserved dead-end spurs/U-hooks, empty 1/2-hop lens bypasses, redundant sliver
    // connectors/dividers, tight single-edge U-returns, and empty 2-edge boomerang loops,
    // and sweeps pointed degree-2 overshoot hairpins into drivable wide-radius curves
    // natively during seed generation while preserving all block frontage and connectivity.
    public static partial class CityMathRoadLayoutGenerator
    {
        private const float TopoWeldMeters = 2.0f;
        private const float TopoBlockCellMeters = 32f;
        private const float TopoSpurFrontMarginM = 14f;
        private const float TopoEmptyFieldTipClearM = 36f;
        private const float TopoMaxLocalSpurM = 240f;
        private const float TopoMaxLensLenM = 145f;
        private const float TopoMaxLensSepM = 28f;
        private const float TopoMaxSliverChordM = 72f;
        private const float TopoMaxSliverClearM = 24f;
        private const float TopoMaxUReturnChordM = 46f;
        private const float TopoMaxUReturnLenM = 130f;

        private readonly struct TopoAdjEdge
        {
            public TopoAdjEdge(int roadIdx, int otherNode, Vector2 outDir, float length)
            {
                RoadIdx = roadIdx;
                OtherNode = otherNode;
                OutDir = outDir;
                Length = length;
            }

            public int RoadIdx { get; }
            public int OtherNode { get; }
            public Vector2 OutDir { get; }
            public float Length { get; }
        }

        private readonly struct TopoBlockEntry
        {
            public TopoBlockEntry(int id, List<Vector2> outline, Rect bounds)
            {
                Id = id;
                Outline = outline;
                Bounds = bounds;
            }

            public int Id { get; }
            public List<Vector2> Outline { get; }
            public Rect Bounds { get; }
        }

        internal static void CleanOrganicMacroTopology(OrganicStreetLayout streets)
        {
            if (streets == null || streets.DetailStreets.Count < 3)
                return;

            var blocks = TopoBuildBlockIndex(streets.Blocks, out var blockGrid);
            var roads = streets.DetailStreets;
            var hasBlocks = blocks.Count > 0;

            if (hasBlocks)
                roads = TopoPruneUnservedSpurs(roads, blocks, blockGrid);
            roads = TopoPruneEmptyLensBypasses(roads, blocks, blockGrid);
            if (hasBlocks)
            {
                roads = TopoPruneSingleEdgeUReturns(roads, blocks, blockGrid);
                roads = TopoPruneSliverDividers(roads, blocks, blockGrid);
                roads = TopoPruneAcuteNeedleChords(roads, blocks, blockGrid);
                roads = TopoPruneEmptyBoomerangLoops(roads, blocks, blockGrid);
                roads = TopoPruneAcuteHairpinDetours(roads, blocks, blockGrid);
                roads = TopoPruneTwinDiagonalYConnectors(roads, blocks, blockGrid);
                roads = TopoPruneFanWedgeLinks(roads, blocks, blockGrid);
                roads = TopoPruneVacantBentBypasses(roads, blocks, blockGrid);
                roads = TopoPruneShallowVacantTriangularLinks(roads, blocks, blockGrid);
                roads = TopoConsolidateMicroForkClusters(roads, blocks, blockGrid);
                roads = TopoRunPostForkAndSliverPasses(roads, blocks, blockGrid);
            }
            TopoStraightenWigglyConnectors(roads, blocks, blockGrid);
            TopoSmoothAbruptReverseSBends(roads, blocks, blockGrid);
            TopoSmoothOvershootHairpins(roads, blocks, blockGrid);
            roads = TopoCleanMicroLoopsAndElbows(roads, blocks, blockGrid);
            roads = TopoCleanGrazingLoopsAndStubs(roads, blocks, blockGrid);
            roads = TopoPruneOrphanShards(roads);

            if (!ReferenceEquals(roads, streets.DetailStreets))
            {
                streets.DetailStreets.Clear();
                streets.DetailStreets.AddRange(roads);
            }
        }

        private static bool TopoIsProtectedRoad(RoadPolyline rd)
        {
            if (rd == null || rd.pointsXZ == null || rd.pointsXZ.Count < 2)
                return true;
            return rd.roadClass != RoadClass.Local || rd.isShoreAccess || rd.isOrganicRiverBridge ||
                   rd.isOrganicHarborAccess || rd.isRegionalConnector || rd.isGradeKeptForAccess ||
                   rd.preserveWorldPath;
        }

        // --- 1. Unserved dead-end spurs, short T-stubs, and U-hook stubs ---
        private static List<RoadPolyline> TopoPruneUnservedSpurs(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            var cur = roads;
            for (var pass = 0; pass < 3; pass++)
            {
                var nodes = TopoClusterEndpoints(cur, out var sNode, out var eNode, out var deg);
                var nonLeaf = TopoCountNonLeafDegrees(cur, sNode, eNode, deg, blocks, blockGrid);
                var next = new List<RoadPolyline>(cur.Count);
                var changed = false;

                for (var i = 0; i < cur.Count; i++)
                {
                    if (!TopoTryKeepOrTrimSpur(cur, i, cur[i], deg[sNode[i]], deg[eNode[i]],
                        deg[sNode[i]] == 1 ? nonLeaf[eNode[i]] : nonLeaf[sNode[i]],
                        blocks, blockGrid, out var kept, out var mod))
                    {
                        changed = true;
                        continue;
                    }
                    if (mod) changed = true;
                    next.Add(kept);
                }
                if (!changed || next.Count == 0) break;
                cur = next;
            }
            return cur;
        }

        private static int[] TopoCountNonLeafDegrees(
            List<RoadPolyline> roads, int[] sNode, int[] eNode, int[] deg,
            List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            var nonLeaf = new int[deg.Length];
            for (var i = 0; i < roads.Count; i++)
            {
                var dS = deg[sNode[i]];
                var dE = deg[eNode[i]];
                var hw = Mathf.Max(2.4f, roads[i].widthMeters * 0.5f);
                if (dE >= 2 || (dS >= 3 && TopoFarthestServedOnSpur(roads[i].pointsXZ, false, hw, blocks, blockGrid, 8f) > 0f))
                    nonLeaf[sNode[i]]++;
                if (dS >= 2 || (dE >= 3 && TopoFarthestServedOnSpur(roads[i].pointsXZ, true, hw, blocks, blockGrid, 8f) > 0f))
                    nonLeaf[eNode[i]]++;
            }
            return nonLeaf;
        }

        private static bool TopoTryKeepOrTrimSpur(
            List<RoadPolyline> allRoads, int selfIdx, RoadPolyline rd, int d0, int d1, int jNonLeaf,
            List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid,
            out RoadPolyline result, out bool modified)
        {
            result = rd;
            modified = false;
            if (TopoIsProtectedRoad(rd) || jNonLeaf < 2) return true;
            var deadStart = d0 == 1 && d1 >= 2;
            var deadEnd = d1 == 1 && d0 >= 2;
            if (!deadStart && !deadEnd) return true;

            var pts = rd.pointsXZ;
            var len = TopoPolyLength(pts);
            if (len > TopoMaxLocalSpurM) return true;

            var hw = Mathf.Max(2.4f, rd.widthMeters * 0.5f);
            var deadTip = deadStart ? pts[0] : pts[pts.Count - 1];
            var juncPt = deadStart ? pts[pts.Count - 1] : pts[0];

            // Short unserved T-extension stub into open grass beside a served T-junction
            if (len <= 42f && !TopoHasBlockNearPoint(deadTip, hw + 12f, blocks, blockGrid) &&
                TopoFarthestServedOnSpur(pts, deadStart, hw, blocks, blockGrid, 8.5f) <= 0f)
                return false;

            // Dead-end U-hook curling back toward its own junction with no abutting block
            if (len <= 85f && Vector2.Distance(deadTip, juncPt) <= len * 0.48f &&
                !TopoHasBlockAlongPolyline(pts, hw + 9.5f, blocks, blockGrid))
                return false;

            // Nearly-closed dead-end hook stopping within <= 24m of another road without connecting (iter43 #3)
            if (len <= 110f && TopoIsTipNearAnotherRoad(allRoads, selfIdx, deadTip, juncPt, 24f))
            {
                var servedNearLoop = TopoFarthestServedOnSpur(pts, deadStart, hw, blocks, blockGrid, 10.5f);
                if (servedNearLoop <= 0f) return false;
                if (len - servedNearLoop >= 16f)
                {
                    rd.pointsXZ = TopoTrimSpurPoints(pts, deadStart, Mathf.Max(14f, servedNearLoop + 10f));
                    if (rd.profileY != null && rd.profileY.Count > 0) rd.profileY.Clear();
                    modified = true;
                }
                return true;
            }

            if (TopoHasBlockNearPoint(deadTip, hw + TopoEmptyFieldTipClearM, blocks, blockGrid))
                return true;

            var lastServed = TopoFarthestServedOnSpur(pts, deadStart, hw, blocks, blockGrid, TopoSpurFrontMarginM);
            if (lastServed <= 0f) return false;
            if (len - lastServed <= 30f) return true;

            var keepLen = Mathf.Min(len, Mathf.Max(18f, lastServed + 14f));
            if (keepLen >= len - 6f) return true;

            rd.pointsXZ = TopoTrimSpurPoints(pts, deadStart, keepLen);
            if (rd.profileY != null && rd.profileY.Count > 0)
                rd.profileY.Clear();
            modified = true;
            return true;
        }

        // --- 2. Redundant 1/2-hop narrow lens bypass pruning ---
        private static List<RoadPolyline> TopoPruneEmptyLensBypasses(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads.Count < 4) return roads;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || TopoIsProtectedRoad(roads[i])) continue;
                var nA = sNode[i];
                var nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var len = TopoPolyLength(roads[i].pointsXZ);
                if (len < 12f || len > TopoMaxLensLenM) continue;
                if (!TopoHasNarrowLensAlternative(roads, inc, removed, blocks, blockGrid, i, nA, nB, len))
                    continue;
                removed[i] = true;
                deg[nA]--;
                deg[nB]--;
                any = true;
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        private static bool TopoHasNarrowLensAlternative(
            List<RoadPolyline> roads, List<TopoAdjEdge>[] inc, bool[] removed,
            List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid,
            int selfIdx, int nA, int nB, float selfLen)
        {
            var eA = inc[nA];
            if (eA == null) return false;
            var selfRd = roads[selfIdx];
            var maxAlt = Mathf.Min(165f, selfLen * 1.45f);
            for (var k = 0; k < eA.Count; k++)
            {
                var s1 = eA[k];
                if (s1.RoadIdx == selfIdx || removed[s1.RoadIdx] || s1.Length > maxAlt) continue;
                if (s1.OtherNode == nB && TopoMatchesLensAlt(selfRd, selfLen, roads[s1.RoadIdx], null, s1.Length, blocks, blockGrid))
                    return true;
                if (TopoMatchesTwoHopLens(roads, inc, removed, blocks, blockGrid, selfRd, selfIdx, selfLen, s1, nB, maxAlt))
                    return true;
            }
            return false;
        }

        private static bool TopoMatchesTwoHopLens(
            List<RoadPolyline> roads, List<TopoAdjEdge>[] inc, bool[] removed,
            List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid,
            RoadPolyline selfRd, int selfIdx, float selfLen, TopoAdjEdge s1, int nB, float maxAlt)
        {
            var eM = inc[s1.OtherNode];
            if (eM == null) return false;
            for (var j = 0; j < eM.Count; j++)
            {
                var s2 = eM[j];
                if (s2.RoadIdx == selfIdx || s2.RoadIdx == s1.RoadIdx || removed[s2.RoadIdx]) continue;
                if (s2.OtherNode != nB || s1.Length + s2.Length > maxAlt) continue;
                if (TopoMatchesLensAlt(selfRd, selfLen, roads[s1.RoadIdx], roads[s2.RoadIdx], s1.Length + s2.Length, blocks, blockGrid))
                    return true;
            }
            return false;
        }

        private static bool TopoMatchesLensAlt(
            RoadPolyline selfRd, float selfLen, RoadPolyline altA, RoadPolyline altB, float altLen,
            List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (altA.widthMeters < selfRd.widthMeters - 0.45f) return false;
            if (altB != null && altB.widthMeters < selfRd.widthMeters - 0.45f) return false;
            if (altB == null && Mathf.Abs(altA.widthMeters - selfRd.widthMeters) <= 0.45f && altLen > selfLen + 2f)
                return false;
            if (TopoMaxSampleDistToPath(selfRd.pointsXZ, altA.pointsXZ, altB?.pointsXZ) > TopoMaxLensSepM)
                return false;
            return !TopoHasInteriorBlock(selfRd, blocks, blockGrid, 10f, 11f);
        }

        // --- 3. Tight single-edge U-returns feeding back into same cross street ---
        private static List<RoadPolyline> TopoPruneSingleEdgeUReturns(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads.Count < 4) return roads;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || TopoIsProtectedRoad(roads[i])) continue;
                var nA = sNode[i];
                var nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var pts = roads[i].pointsXZ;
                var len = TopoPolyLength(pts);
                var chord = Vector2.Distance(pts[0], pts[pts.Count - 1]);
                if (len < 35f || len > TopoMaxUReturnLenM || chord < 8f || chord > TopoMaxUReturnChordM || len < chord * 2.15f)
                    continue;
                var dirA = (pts[1] - pts[0]).normalized;
                var dirB = (pts[pts.Count - 2] - pts[pts.Count - 1]).normalized;
                if (Vector2.Dot(dirA, dirB) < 0.45f) continue;
                if (!TopoHasAltPath(inc, removed, i, nA, nB, 2, chord * 1.25f + 5f)) continue;
                if (TopoHasUniquelyServedBlock(roads, removed, i, blocks, blockGrid)) continue;
                removed[i] = true;
                deg[nA]--;
                deg[nB]--;
                any = true;
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        // --- 4. Short unfronted chords splitting triangular blocks into unbuildable wedges ---
        private static List<RoadPolyline> TopoPruneSliverDividers(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads.Count < 6) return roads;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || TopoIsProtectedRoad(roads[i])) continue;
                var nA = sNode[i];
                var nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var len = TopoPolyLength(roads[i].pointsXZ);
                if (len < 20f || len > TopoMaxSliverChordM) continue;
                if (TopoHasUniquelyServedBlock(roads, removed, i, blocks, blockGrid)) continue;
                if (!TopoDividesNarrowWedge(roads, nodes, inc, removed, i, nA, nB, len)) continue;
                removed[i] = true;
                deg[nA]--;
                deg[nB]--;
                any = true;
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        private static bool TopoDividesNarrowWedge(
            List<RoadPolyline> roads, List<Vector2> nodes, List<TopoAdjEdge>[] inc, bool[] removed,
            int selfIdx, int nA, int nB, float len)
        {
            var pA = nodes[nA];
            var pB = nodes[nB];
            var chordLen = Mathf.Max(1f, Vector2.Distance(pA, pB));
            var eA = inc[nA];
            var eB = inc[nB];
            if (eA == null || eB == null) return false;
            var selfHw = roads[selfIdx].widthMeters * 0.5f;

            for (var a = 0; a < eA.Count; a++)
            {
                var ea = eA[a];
                if (ea.RoadIdx == selfIdx || removed[ea.RoadIdx]) continue;
                var nC = ea.OtherNode;
                if (nC == nA || nC == nB || !TopoFindSharedEdge(eB, nC, selfIdx, ea.RoadIdx, removed, out var eb))
                    continue;
                if (ea.Length + eb.Length > len * 1.92f) continue;
                var pC = nodes[nC];
                var cross = (pB.x - pA.x) * (pC.y - pA.y) - (pB.y - pA.y) * (pC.x - pA.x);
                var clearAlt = Mathf.Abs(cross) / chordLen - selfHw - 0.25f * (roads[ea.RoadIdx].widthMeters + roads[eb.RoadIdx].widthMeters);
                if (clearAlt < TopoMaxSliverClearM && TopoHasOppositeCycle(nodes, inc, removed, selfIdx, nA, nB, nC, cross > 0f ? 1 : -1))
                    return true;
            }
            return false;
        }

        private static bool TopoHasOppositeCycle(
            List<Vector2> nodes, List<TopoAdjEdge>[] inc, bool[] removed,
            int selfIdx, int nA, int nB, int excludeC, int wedgeSign)
        {
            var pA = nodes[nA];
            var pB = nodes[nB];
            var eA = inc[nA];
            if (eA == null) return false;
            for (var a = 0; a < eA.Count; a++)
            {
                var ea = eA[a];
                if (ea.RoadIdx == selfIdx || removed[ea.RoadIdx] || ea.OtherNode == excludeC || ea.OtherNode == nB)
                    continue;
                var pO = nodes[ea.OtherNode];
                var side = (pB.x - pA.x) * (pO.y - pA.y) - (pB.y - pA.y) * (pO.x - pA.x);
                if ((side > 0f ? 1 : (side < 0f ? -1 : 0)) == wedgeSign || Mathf.Abs(side) < 1f) continue;
                if (TopoHasAltPath(inc, removed, selfIdx, ea.OtherNode, nB, 3, 165f))
                    return true;
            }
            return false;
        }

        // --- 5. Unfronted 2-edge boomerang / crescent detour loop pruning ---
        private static List<RoadPolyline> TopoPruneEmptyBoomerangLoops(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads.Count < 5) return roads;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var removed = new bool[roads.Count];
            var any = false;

            for (var n = 0; n < nodes.Count; n++)
            {
                if (deg[n] != 2 || inc[n] == null || inc[n].Count != 2) continue;
                var e0 = inc[n][0];
                var e1 = inc[n][1];
                if (e0.RoadIdx == e1.RoadIdx || removed[e0.RoadIdx] || removed[e1.RoadIdx]) continue;
                if (TopoIsProtectedRoad(roads[e0.RoadIdx]) || TopoIsProtectedRoad(roads[e1.RoadIdx])) continue;
                if (e0.OtherNode == e1.OtherNode || deg[e0.OtherNode] < 3 || deg[e1.OtherNode] < 3) continue;
                if (Vector2.Dot(e0.OutDir, e1.OutDir) < 0.30f) continue;
                var loopLen = e0.Length + e1.Length;
                if (loopLen < 120f || loopLen > 620f) continue;
                if (TopoHasBlockNearPoint(nodes[n], 18f, blocks, blockGrid)) continue;
                if (TopoHasInteriorBlock(roads[e0.RoadIdx], blocks, blockGrid, 14f, 13.5f)) continue;
                if (TopoHasInteriorBlock(roads[e1.RoadIdx], blocks, blockGrid, 14f, 13.5f)) continue;

                removed[e0.RoadIdx] = true;
                removed[e1.RoadIdx] = true;
                if (!TopoHasAltPath(inc, removed, -1, e0.OtherNode, e1.OtherNode, 4, Mathf.Min(240f, loopLen * 0.62f)))
                {
                    removed[e0.RoadIdx] = false;
                    removed[e1.RoadIdx] = false;
                    continue;
                }
                deg[n] = 0;
                deg[e0.OtherNode]--;
                deg[e1.OtherNode]--;
                any = true;
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        // --- 6. Sharp degree-2 overshoot hairpin fillet sweep ---
        private static void TopoSmoothOvershootHairpins(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads.Count < 2) return;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            for (var n = 0; n < nodes.Count; n++)
            {
                if (deg[n] != 2 || inc[n] == null || inc[n].Count != 2) continue;
                var e0 = inc[n][0];
                var e1 = inc[n][1];
                if (e0.RoadIdx == e1.RoadIdx || TopoIsProtectedRoad(roads[e0.RoadIdx]) || TopoIsProtectedRoad(roads[e1.RoadIdx]))
                    continue;
                if (Vector2.Dot(e0.OutDir, e1.OutDir) < 0.50f || e0.Length < 14f || e1.Length < 14f)
                    continue;
                if (TopoHasBlockNearPoint(nodes[n], 8f, blocks, blockGrid)) continue;
                TopoApplyHairpinFillet(roads[e0.RoadIdx], roads[e1.RoadIdx], sNode[e0.RoadIdx] == n, sNode[e1.RoadIdx] == n, nodes[n], e0, e1);
            }
        }

        private static void TopoApplyHairpinFillet(
            RoadPolyline r0, RoadPolyline r1, bool start0, bool start1, Vector2 apex, TopoAdjEdge e0, TopoAdjEdge e1)
        {
            var trim0 = Mathf.Min(24f, e0.Length * 0.42f);
            var trim1 = Mathf.Min(24f, e1.Length * 0.42f);
            var keep0 = TopoTrimSpurPoints(r0.pointsXZ, start0, e0.Length - trim0);
            var keep1 = TopoTrimSpurPoints(r1.pointsXZ, start1, e1.Length - trim1);
            var pA = start0 ? keep0[0] : keep0[keep0.Count - 1];
            var pB = start1 ? keep1[0] : keep1[keep1.Count - 1];
            var mid = 0.5f * (pA + pB);
            var ctrl = Vector2.Lerp(mid, apex, 0.42f);
            var arc = new List<Vector2>(5);
            for (var s = 0; s <= 4; s++)
            {
                var t = s * 0.25f;
                var omt = 1f - t;
                arc.Add(omt * omt * pA + 2f * omt * t * ctrl + t * t * pB);
            }
            var midPt = arc[2];
            if (start0) { keep0.Insert(0, arc[1]); keep0.Insert(0, midPt); }
            else { keep0.Add(arc[1]); keep0.Add(midPt); }
            if (start1) { keep1.Insert(0, arc[3]); keep1.Insert(0, midPt); }
            else { keep1.Add(arc[3]); keep1.Add(midPt); }
            r0.pointsXZ = keep0;
            r1.pointsXZ = keep1;
        }
    }
}
