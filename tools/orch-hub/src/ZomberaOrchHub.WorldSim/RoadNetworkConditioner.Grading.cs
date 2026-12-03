// RoadNetworkConditioner.Grading.cs — Road geometry smoothing, dense subdivision,
// building-footprint clearance nudging, and smooth terrain-conforming grade solver.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadNetworkConditioner
    {
        // Removes redundant near-parallel overlapping duplicate road segments (e.g., < 28 deg overlapping
        // ramps or duplicate block edges within 0.72*(hwA+hwB)) while keeping higher-class roads intact!
        private static List<RoadPolyline> DeduplicateParallelOverlaps(List<RoadPolyline> roads)
        {
            if (roads.Count < 2) return roads;
            var order = new List<int>(roads.Count);
            for (var i = 0; i < roads.Count; i++) order.Add(i);
            order.Sort((a, b) =>
            {
                var ca = ClassPriority(roads[a].roadClass);
                var cb = ClassPriority(roads[b].roadClass);
                if (ca != cb) return cb.CompareTo(ca);
                return TotalLength(roads[b].pointsXZ).CompareTo(TotalLength(roads[a].pointsXZ));
            });

            var segGrid = new Dictionary<long, List<(Vector2 A, Vector2 B, Vector2 Dir, float Hw)>>(1024);
            var kept = new List<RoadPolyline>(roads.Count);
            var nextId = roads.Count + 8000;

            for (var oi = 0; oi < order.Count; oi++)
            {
                var rd = roads[order[oi]]; var pts = rd.pointsXZ;
                var hw = MathF.Max(2.4f, rd.widthMeters * 0.5f);
                var run = new List<Vector2>(pts.Count);
                for (var s = 0; s < pts.Count - 1; s++)
                {
                    var a = pts[s]; var b = pts[s + 1]; var ab = b - a; var len = ab.magnitude;
                    if (len < 0.3f) continue;
                    var dir = ab / len;
                    var subSteps = Math.Max(1, (int)MathF.Ceiling(len / 8.0f));
                    for (var k = 0; k < subSteps; k++)
                    {
                        var sa = Vector2.Lerp(a, b, (float)k / subSteps);
                        var sb = Vector2.Lerp(a, b, (float)(k + 1) / subSteps);
                        if (!IsParallelDuplicate(segGrid, sa, sb, dir, hw)) { if (run.Count == 0) run.Add(sa); run.Add(sb); }
                        else if (run.Count >= 2) { EmitAndIndexRun(kept, segGrid, rd, run, hw, ref nextId); run = new List<Vector2>(pts.Count - s); }
                        else run.Clear();
                    }
                }
                if (run.Count >= 2) EmitAndIndexRun(kept, segGrid, rd, run, hw, ref nextId);
            }
            return kept.Count > 0 ? kept : roads;
        }

        private static int ClassPriority(RoadClass c) => c == RoadClass.Highway ? 3 : c == RoadClass.Arterial ? 2 : 1;

        private static bool IsParallelDuplicate(
            Dictionary<long, List<(Vector2 A, Vector2 B, Vector2 Dir, float Hw)>> grid,
            Vector2 a, Vector2 b, Vector2 dir, float hw)
        {
            var mid = 0.5f * (a + b);
            var gx = (int)MathF.Floor(mid.x / 24f); var gz = (int)MathF.Floor(mid.y / 24f);
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
                if (grid.TryGetValue(CellKey(gx + ox, gz + oz), out var list) &&
                    BucketOverlapsCarriageway(list, mid, dir, hw, a, b)) return true;
            return false;
        }

        private static bool BucketOverlapsCarriageway(List<(Vector2 A, Vector2 B, Vector2 Dir, float Hw)> segments,
            Vector2 mid, Vector2 dir, float hw, Vector2 a, Vector2 b)
        {
            foreach (var segment in segments)
                if (OverlapsCarriageway(mid, dir, hw, segment, a, b)) return true;
            return false;
        }

        private static bool OverlapsCarriageway(Vector2 mid, Vector2 dir, float hw,
            (Vector2 A, Vector2 B, Vector2 Dir, float Hw) segment, Vector2 a, Vector2 b)
        {
            if (MathF.Abs(Vector2.Dot(dir, segment.Dir)) < 0.78f) return false;
            var closest = ProjectPointOnSegment(mid, segment.A, segment.B, out var t);
            var limit = (hw + segment.Hw) * 0.86f;
            if ((mid - closest).sqrMagnitude >= limit * limit) return false;
            // An outward continuation may share pavement at a welded end without overlapping its neighbour.
            if (t > 0f && t < 1f) return true;
            return (a - closest).sqrMagnitude > 0.0025f && (b - closest).sqrMagnitude > 0.0025f;
        }

        private static void EmitAndIndexRun(
            List<RoadPolyline> kept, Dictionary<long, List<(Vector2 A, Vector2 B, Vector2 Dir, float Hw)>> grid,
            RoadPolyline src, List<Vector2> run, float hw, ref int nextId)
        {
            if (TotalLength(run) < 2.2f) return;
            kept.Add(new RoadPolyline { id = kept.Count == 0 || run.Count == src.pointsXZ.Count ? src.id : nextId++, roadClass = src.roadClass, widthMeters = src.widthMeters, pointsXZ = run, profileY = new List<float>(run.Count) });
            for (var i = 1; i < run.Count; i++)
            {
                var a = run[i - 1]; var b = run[i]; var ab = b - a; var len = ab.magnitude;
                if (len < 0.2f) continue;
                var entry = (a, b, ab / len, hw);
                var steps = Math.Max(1, (int)MathF.Ceiling(len / 14f));
                for (var k = 0; k <= steps; k++)
                {
                    var p = Vector2.Lerp(a, b, (float)k / steps);
                    var key = CellKey((int)MathF.Floor(p.x / 24f), (int)MathF.Floor(p.y / 24f));
                    if (!grid.TryGetValue(key, out var list)) { list = new List<(Vector2, Vector2, Vector2, float)>(6); grid[key] = list; }
                    list.Add(entry);
                }
            }
        }

        private static List<RoadPolyline> SplitMidSpanCrossings(List<RoadPolyline> roads)
        {
            var grid = BuildSegmentGrid(roads);
            var splits = new Dictionary<int, List<(int SegIdx, float T, Vector2 Pt)>>();
            var checkedPairs = new HashSet<long>(1024);
            foreach (var bucket in grid.Values)
                for (var a = 0; a < bucket.Count; a++)
                    for (var b = a + 1; b < bucket.Count; b++)
                    {
                        var ri = bucket[a]; var rj = bucket[b];
                        if (ri == rj) continue;
                        var lo = Math.Min(ri, rj); var hi = Math.Max(ri, rj);
                        if (checkedPairs.Add(((long)lo << 32) | (uint)hi)) FindPolylineCrossings(roads, lo, hi, splits);
                    }
            return ApplySplits(roads, splits);
        }

        private static void FindPolylineCrossings(
            List<RoadPolyline> roads, int ri, int rj, Dictionary<int, List<(int SegIdx, float T, Vector2 Pt)>> splits)
        {
            var pi = roads[ri].pointsXZ; var pj = roads[rj].pointsXZ;
            for (var si = 0; si < pi.Count - 1; si++)
            {
                var a0 = pi[si]; var a1 = pi[si + 1];
                var minAx = MathF.Min(a0.x, a1.x); var maxAx = MathF.Max(a0.x, a1.x);
                var minAz = MathF.Min(a0.y, a1.y); var maxAz = MathF.Max(a0.y, a1.y);
                for (var sj = 0; sj < pj.Count - 1; sj++)
                {
                    var b0 = pj[sj]; var b1 = pj[sj + 1];
                    if (MathF.Max(b0.x, b1.x) < minAx - 1.5f || MathF.Min(b0.x, b1.x) > maxAx + 1.5f) continue;
                    if (MathF.Max(b0.y, b1.y) < minAz - 1.5f || MathF.Min(b0.y, b1.y) > maxAz + 1.5f) continue;
                    if (!TryIntersect2D(a0, a1, b0, b1, out var t, out var u, out var hit)) continue;
                    var iEnd = (si == 0 && (hit - pi[0]).sqrMagnitude < 1.44f) || (si == pi.Count - 2 && (hit - pi[^1]).sqrMagnitude < 1.44f);
                    var jEnd = (sj == 0 && (hit - pj[0]).sqrMagnitude < 1.44f) || (sj == pj.Count - 2 && (hit - pj[^1]).sqrMagnitude < 1.44f);
                    if (iEnd && jEnd) continue;
                    if (!iEnd) AddSplit(splits, ri, si, Math.Clamp(t, 0f, 1f), hit);
                    if (!jEnd) AddSplit(splits, rj, sj, Math.Clamp(u, 0f, 1f), hit);
                }
            }
        }

        private static bool TryIntersect2D(
            Vector2 a0, Vector2 a1, Vector2 b0, Vector2 b1, out float t, out float u, out Vector2 hit)
        {
            t = 0f; u = 0f; hit = default;
            var r = a1 - a0; var s = b1 - b0; var denom = r.x * s.y - r.y * s.x;
            if (MathF.Abs(denom) < 1e-4f) return false;
            var qp = b0 - a0;
            t = (qp.x * s.y - qp.y * s.x) / denom; u = (qp.x * r.y - qp.y * r.x) / denom;
            if (t < -0.005f || t > 1.005f || u < -0.005f || u > 1.005f) return false;
            hit = a0 + r * Math.Clamp(t, 0f, 1f);
            return true;
        }

        private static void AddSplit(
            Dictionary<int, List<(int SegIdx, float T, Vector2 Pt)>> splits, int rIdx, int seg, float t, Vector2 pt)
        {
            if (!splits.TryGetValue(rIdx, out var list)) { list = new List<(int, float, Vector2)>(4); splits[rIdx] = list; }
            list.Add((seg, t, pt));
        }

        private static List<RoadPolyline> RemoveDuplicateAndLoopEdges(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 2) return roads;
            var order = new List<int>(roads.Count);
            for (var i = 0; i < roads.Count; i++) order.Add(i);
            order.Sort((a, b) =>
            {
                var c = ClassPriority(roads[b].roadClass).CompareTo(ClassPriority(roads[a].roadClass));
                if (c != 0) return c;
                var w = roads[b].widthMeters.CompareTo(roads[a].widthMeters);
                return w != 0 ? w : TotalLength(roads[a].pointsXZ).CompareTo(TotalLength(roads[b].pointsXZ));
            });
            var bGrid = BuildBuildingGrid(buildings);
            var kept = new List<RoadPolyline>(roads.Count);
            var keptMeta = new List<(Vector2 A, Vector2 B, Vector2 Mid, float Hw)>(roads.Count);
            var grid = new Dictionary<long, List<int>>(roads.Count);
            for (var oi = 0; oi < order.Count; oi++)
            {
                var rd = roads[order[oi]]; var pts = rd.pointsXZ;
                if (pts.Count < 2) continue;
                var a = pts[0]; var b = pts[^1]; var len = TotalLength(pts);
                var hw = MathF.Max(2.4f, rd.widthMeters * 0.5f);
                if ((a - b).sqrMagnitude < 1.0f && IsRedundantSelfLoop(pts, len, hw, bGrid)) continue;
                var mid = pts[pts.Count / 2];
                if (HasCoincidentKeptEdge(grid, keptMeta, rd, pts, len, mid, hw)) continue;
                var idx = kept.Count; kept.Add(rd); keptMeta.Add((a, b, mid, hw));
                var k = CellKey((int)MathF.Floor(mid.x / 20f), (int)MathF.Floor(mid.y / 20f));
                if (!grid.TryGetValue(k, out var list)) { list = new List<int>(4); grid[k] = list; }
                list.Add(idx);
            }
            return kept.Count > 0 ? kept : roads;
        }

        private static bool IsRedundantSelfLoop(
            List<Vector2> pts, float len, float hw, Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            if (len < 35f) return true;
            if (len >= 62f) return false;
            var maxExt = 0f;
            for (var i = 1; i < pts.Count; i++) maxExt = MathF.Max(maxExt, Vector2.Distance(pts[0], pts[i]));
            return maxExt < 26f && !HasBuildingAlongPolyline(pts, 1, pts.Count - 1, hw, bGrid, 5.0f);
        }

        private static bool HasCoincidentKeptEdge(
            Dictionary<long, List<int>> grid, List<(Vector2 A, Vector2 B, Vector2 Mid, float Hw)> meta,
            RoadPolyline rd, List<Vector2> pts, float len, Vector2 mid, float hw)
        {
            var a = pts[0]; var b = pts[^1];
            var gx = (int)MathF.Floor(mid.x / 20f); var gz = (int)MathF.Floor(mid.y / 20f);
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
                if (grid.TryGetValue(CellKey(gx + ox, gz + oz), out var list))
                    for (var i = 0; i < list.Count; i++)
                    {
                        var m = meta[list[i]];
                        var same = ((a - m.A).sqrMagnitude < 4.84f && (b - m.B).sqrMagnitude < 4.84f)
                            || ((a - m.B).sqrMagnitude < 4.84f && (b - m.A).sqrMagnitude < 4.84f);
                        if (!same) continue;
                        var lim = MathF.Max(hw, m.Hw) + 2.5f;
                        if ((mid - m.Mid).sqrMagnitude < lim * lim) return true;
                        if (rd.roadClass == RoadClass.Local && len <= 45f && MaxDistToSegment(pts, m.A, m.B) <= 14.0f) return true;
                    }
            return false;
        }

        private static float MaxDistToSegment(List<Vector2> pts, Vector2 a, Vector2 b)
        {
            var best = 0f;
            for (var i = 1; i < pts.Count - 1; i++)
                best = MathF.Max(best, Vector2.Distance(pts[i], ProjectPointOnSegment(pts[i], a, b, out _)));
            return best;
        }

        private static List<RoadPolyline> DeduplicateShortVertices(List<RoadPolyline> roads, float minDistM)
        {
            var min2 = minDistM * minDistM;
            for (var i = 0; i < roads.Count; i++)
            {
                var src = roads[i].pointsXZ;
                if (src.Count <= 2) continue;
                var dst = new List<Vector2>(src.Count) { src[0] };
                for (var p = 1; p < src.Count - 1; p++)
                    if ((src[p] - dst[^1]).sqrMagnitude >= min2 && (src[^1] - src[p]).sqrMagnitude >= min2) dst.Add(src[p]);
                dst.Add(src[^1]); roads[i].pointsXZ = dst;
            }
            return roads;
        }

        private static List<RoadPolyline> SubdivideRoads(List<RoadPolyline> roads, float maxStepM)
        {
            for (var i = 0; i < roads.Count; i++)
            {
                var src = roads[i].pointsXZ; var dst = new List<Vector2>(src.Count * 2) { src[0] };
                for (var s = 1; s < src.Count; s++)
                {
                    var a = src[s - 1]; var b = src[s]; var dist = Vector2.Distance(a, b);
                    if (dist < MinSegmentLenM && s < src.Count - 1) continue;
                    var steps = Math.Max(1, (int)MathF.Ceiling(dist / maxStepM));
                    for (var k = 1; k <= steps; k++) dst.Add(Vector2.Lerp(a, b, (float)k / steps));
                }
                if (dst.Count >= 2) roads[i].pointsXZ = dst;
            }
            return roads;
        }

        private static void PushClearOfBuildings(List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            var bGrid = BuildBuildingGrid(buildings); var hubs = BuildWeldedHubMembers(roads, 1.4f);
            for (var pass = 0; pass < 10; pass++)
            {
                for (var r = 0; r < roads.Count; r++)
                {
                    var pts = roads[r].pointsXZ; var hw = MathF.Max(2.4f, roads[r].widthMeters * 0.5f);
                    for (var p = 0; p < pts.Count; p++) { var pt = pts[p]; if (TryNudgePointOut(bGrid, ref pt, hw)) pts[p] = pt; }
                    for (var p = 1; p < pts.Count; p++)
                        for (var q = 1; q <= 3; q++)
                        {
                            var frac = q * 0.25f; var sample = Vector2.Lerp(pts[p - 1], pts[p], frac); var nudged = sample;
                            if (!TryNudgePointOut(bGrid, ref nudged, hw)) continue;
                            var d = nudged - sample; pts[p - 1] += d * (1f - frac * 0.5f); pts[p] += d * (0.5f + frac * 0.5f);
                        }
                }
                SyncWeldedHubs(roads, hubs, bGrid);
            }
        }

        private static List<(List<(int R, int P)> Members, float MaxHalfW)> BuildWeldedHubMembers(
            List<RoadPolyline> roads, float weldM)
        {
            var clusters = BuildEndpointClusters(roads, weldM, out var sNode, out var eNode);
            var buckets = new List<(List<(int R, int P)> Members, float MaxHalfW)>(clusters.Count);
            for (var i = 0; i < clusters.Count; i++) buckets.Add((new List<(int, int)>(4), 2.4f));
            for (var i = 0; i < roads.Count; i++)
            {
                var hw = MathF.Max(2.4f, roads[i].widthMeters * 0.5f);
                var sa = buckets[sNode[i]]; sa.Members.Add((i, 0)); if (hw > sa.MaxHalfW) buckets[sNode[i]] = (sa.Members, hw);
                var sb = buckets[eNode[i]]; sb.Members.Add((i, roads[i].pointsXZ.Count - 1)); if (hw > sb.MaxHalfW) buckets[eNode[i]] = (sb.Members, hw);
            }
            var shared = new List<(List<(int, int)>, float)>(buckets.Count / 2);
            for (var i = 0; i < buckets.Count; i++) if (buckets[i].Members.Count >= 2) shared.Add(buckets[i]);
            return shared;
        }

        private static void SyncWeldedHubs(
            List<RoadPolyline> roads, List<(List<(int R, int P)> Members, float MaxHalfW)> hubs,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            for (var h = 0; h < hubs.Count; h++)
            {
                var mem = hubs[h].Members; var avg = Vector2.zero;
                for (var m = 0; m < mem.Count; m++) avg += roads[mem[m].R].pointsXZ[mem[m].P];
                avg /= mem.Count;
                TryNudgePointOut(bGrid, ref avg, hubs[h].MaxHalfW);
                for (var m = 0; m < mem.Count; m++) roads[mem[m].R].pointsXZ[mem[m].P] = avg;
            }
        }

        private static bool TryNudgePointOut(Dictionary<long, List<WorldSimBuildingMeta>> grid, ref Vector2 pt, float halfW)
        {
            var gx = (int)MathF.Floor(pt.x / 32f); var gz = (int)MathF.Floor(pt.y / 32f);
            var moved = false;
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
                if (grid.TryGetValue(CellKey(gx + ox, gz + oz), out var list))
                    for (var i = 0; i < list.Count; i++)
                    {
                        var b = list[i];
                        var dx = pt.x - b.X; var dz = pt.y - b.Z;
                        var cos = MathF.Cos(-b.YawRad); var sin = MathF.Sin(-b.YawRad);
                        var lx = dx * cos - dz * sin; var lz = dx * sin + dz * cos;
                        var penX = b.Width * 0.5f + halfW * 0.62f + 1.40f - MathF.Abs(lx);
                        var penZ = b.Depth * 0.5f + halfW * 0.62f + 1.40f - MathF.Abs(lz);
                        if (penX <= 0f || penZ <= 0f) continue;
                        if (penX < penZ) lx += lx >= 0f ? penX : -penX; else lz += lz >= 0f ? penZ : -penZ;
                        var rCos = MathF.Cos(b.YawRad); var rSin = MathF.Sin(b.YawRad);
                        pt = new Vector2(b.X + lx * rCos - lz * rSin, b.Z + lx * rSin + lz * rCos);
                        moved = true;
                    }
            return moved;
        }

        private static void SolveTerrainConformingGrades(List<RoadPolyline> roads, WorldTerrainSampler terrain)
        {
            var hubElev = new Dictionary<long, (float Sum, int Cnt)>(512);
            for (var r = 0; r < roads.Count; r++)
            {
                var pts = roads[r].pointsXZ; var prof = roads[r].profileY; prof.Clear();
                for (var p = 0; p < pts.Count; p++) prof.Add(terrain.Sample(pts[p].x, pts[p].y) + 0.08f);
                AccumHub(hubElev, pts[0], prof[0]); AccumHub(hubElev, pts[^1], prof[^1]);
            }
            for (var r = 0; r < roads.Count; r++)
            {
                var pts = roads[r].pointsXZ; var y = roads[r].profileY; var n = pts.Count;
                var ty = new float[n];
                for (var i = 0; i < n; i++) ty[i] = terrain.Sample(pts[i].x, pts[i].y);
                y[0] = GetHubY(hubElev, pts[0], ty[0] + 0.08f);
                y[n - 1] = GetHubY(hubElev, pts[n - 1], ty[n - 1] + 0.08f);
                for (var pass = 0; pass < 20; pass++)
                {
                    for (var i = 1; i < n - 1; i++)
                        y[i] = Math.Clamp(0.25f * y[i - 1] + 0.50f * y[i] + 0.25f * y[i + 1], ty[i] - 0.17f, ty[i] + 0.41f);
                    ClampGradesForwardBackward(pts, y, ty);
                }
                if (n >= 3)
                {
                    y[0] = ClampEndpointGrade(pts[0], pts[1], y[0], y[1], ty[0]);
                    y[n - 1] = ClampEndpointGrade(pts[n - 1], pts[n - 2], y[n - 1], y[n - 2], ty[n - 1]);
                }
            }
        }

        private static float ClampEndpointGrade(Vector2 ep, Vector2 adj, float yEp, float yAdj, float tyEp)
        {
            var lim = MathF.Max(0.05f, Vector2.Distance(ep, adj) * 0.18f);
            var lo = MathF.Max(tyEp - 0.18f, yAdj - lim);
            var hi = MathF.Min(tyEp + 0.43f, yAdj + lim);
            return lo <= hi ? Math.Clamp(yEp, lo, hi) : Math.Clamp(yEp, tyEp - 0.18f, tyEp + 0.43f);
        }

        private static void ClampGradesForwardBackward(List<Vector2> pts, List<float> y, float[] ty)
        {
            const float maxSlope = 0.175f;
            for (var i = 1; i < pts.Count; i++)
            {
                var maxDy = MathF.Max(0.02f, Vector2.Distance(pts[i - 1], pts[i]) * maxSlope);
                y[i] = Math.Clamp(Math.Clamp(y[i], y[i - 1] - maxDy, y[i - 1] + maxDy), ty[i] - 0.18f, ty[i] + 0.43f);
            }
            for (var i = pts.Count - 2; i >= 0; i--)
            {
                var maxDy = MathF.Max(0.02f, Vector2.Distance(pts[i], pts[i + 1]) * maxSlope);
                y[i] = Math.Clamp(Math.Clamp(y[i], y[i + 1] - maxDy, y[i + 1] + maxDy), ty[i] - 0.18f, ty[i] + 0.43f);
            }
        }
    }
}
