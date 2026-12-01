// RoadHairpinFilletPass.cs — Detects acute road hairpin bends at interior vertices (single-vertex folds and
// multi-edge U-turns that double back within ~28 m) and at endpoint joins (degree-2 and acute branch pairs of
// degree>=3 junctions), replacing pointed miter wedges with cubic-Bezier rounded U-curves so edges wrap cleanly.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public static partial class RoadHairpinFilletPass
    {
        private const float AcuteDotThreshold = -0.45f;
        private const float EndpointMergeTolM = 2.5f;
        private const int ArcSteps = 14; // even so index ArcSteps/2 is exact midpoint for deg-2 split
        private static float _maxCutM;

        // Geometric non-overlapping setback: at this cut the two legs' paved strips sit >= 3.1*hw apart, so an
        // acute fold can never fold its pavement onto itself. theta is half the opening angle between the legs.
        private static float AcuteSetback(float foldDot, float hw, float availLeg)
        {
            var theta = MathF.Acos(Math.Clamp(-foldDot, -1f, 1f)) * 0.5f;
            var minCut = hw * 1.55f / MathF.Max(0.14f, MathF.Sin(theta));
            var maxCut = MathF.Max(0f, MathF.Min(56.0f, availLeg * 0.45f));
            var cut = MathF.Min(maxCut, MathF.Max(minCut, hw * 2.8f));
            if (cut > _maxCutM) _maxCutM = cut;
            return cut;
        }

        private readonly record struct EndpointRef(int RoadIdx, bool AtEnd, Vector2 Pos, Vector2 OutDir);

        public static int Condition(LoadedWorldSimScene scene)
        {
            if (scene?.Polylines == null || scene.Polylines.Count == 0) return 0;
            _maxCutM = 0f;
            var joinFix = FilletAcuteJoins(scene);
            var stubFix = FilletShortBridgeHairpins(scene);
            var tipFix = 0;
            for (var i = 0; i < scene.Polylines.Count; i++)
                tipFix += FilletAcuteInteriorVertices(scene.Polylines[i], scene.Terrain);
            var total = joinFix + stubFix + tipFix;
            if (total > 0)
                GD.Print($"[ROAD_HAIRPIN] Filleted {joinFix} joins + {stubFix} stubs + {tipFix} tips " +
                         $"(maxCut {_maxCutM:F1} m) remainingAcute={CountAcuteBends(scene)}");
            return total;
        }

        // Fillets the single most acute fold-back branch pair in each endpoint cluster, covering both plain degree-2
        // joins and degree>=3 junctions where two incident branches double back onto each other.
        private static int FilletAcuteJoins(LoadedWorldSimScene scene)
        {
            var roads = scene.Polylines;
            var clusters = BuildEndpointClusters(roads);
            var fixedJoins = 0;

            foreach (var cluster in clusters)
            {
                if (cluster.Count < 2) continue;
                var bestDot = AcuteDotThreshold;
                int bi = -1, bj = -1;
                for (var x = 0; x < cluster.Count; x++)
                for (var y = x + 1; y < cluster.Count; y++)
                {
                    if (cluster[x].RoadIdx == cluster[y].RoadIdx) continue;
                    // Incoming along x is -x.OutDir; outgoing along y is +y.OutDir — fold-back => dot below threshold.
                    var dot = (-cluster[x].OutDir).Dot(cluster[y].OutDir);
                    if (dot < bestDot) { bestDot = dot; bi = x; bj = y; }
                }
                if (bi < 0) continue;
                var a = cluster[bi];
                var b = cluster[bj];
                if (TryFilletDeg2Pair(roads[a.RoadIdx], a.AtEnd, roads[b.RoadIdx], b.AtEnd, scene.Terrain))
                    fixedJoins++;
            }
            return fixedJoins;
        }

        private static List<List<EndpointRef>> BuildEndpointClusters(IReadOnlyList<Zombera.World.Roads.RoadPolyline> roads)
        {
            var clusters = new List<List<EndpointRef>>(roads.Count);
            var grid = new Dictionary<long, List<int>>(roads.Count * 2);
            const float cell = 3.0f;

            void AddEp(int rIdx, bool atEnd, Vector2 pos, Vector2 outDir)
            {
                if (outDir.LengthSquared() < 1e-4f) return;
                outDir = outDir.Normalized();
                var gx = (int)MathF.Floor(pos.X / cell);
                var gz = (int)MathF.Floor(pos.Y / cell);
                var best = FindCluster(clusters, grid, gx, gz, pos);
                if (best < 0)
                {
                    best = clusters.Count;
                    clusters.Add(new List<EndpointRef>(4));
                    var k = CellKey(gx, gz);
                    if (!grid.TryGetValue(k, out var b)) grid[k] = b = new List<int>(4);
                    b.Add(best);
                }
                clusters[best].Add(new EndpointRef(rIdx, atEnd, pos, outDir));
            }

            for (var i = 0; i < roads.Count; i++)
            {
                var pts = roads[i]?.pointsXZ;
                if (pts == null || pts.Count < 2) continue;
                var p0 = new Vector2(pts[0].x, pts[0].y);
                var pe = new Vector2(pts[^1].x, pts[^1].y);
                AddEp(i, false, p0, MacroOutDir(roads[i], false));
                AddEp(i, true, pe, MacroOutDir(roads[i], true));
            }
            return clusters;
        }

        private static int FindCluster(List<List<EndpointRef>> clusters, Dictionary<long, List<int>> grid, int gx, int gz, Vector2 pos)
        {
            var tol2 = EndpointMergeTolM * EndpointMergeTolM;
            var best = -1;
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
            {
                if (!grid.TryGetValue(CellKey(gx + ox, gz + oz), out var ids)) continue;
                for (var k = 0; k < ids.Count; k++)
                {
                    var d2 = clusters[ids[k]][0].Pos.DistanceSquaredTo(pos);
                    if (d2 < tol2) { tol2 = d2; best = ids[k]; }
                }
            }
            return best;
        }

        private static bool TryFilletDeg2Pair(
            Zombera.World.Roads.RoadPolyline roadA, bool aAtEnd,
            Zombera.World.Roads.RoadPolyline roadB, bool bAtEnd,
            WorldTerrainSampler terrain)
        {
            var ptsA = ExtractPoints(roadA, reverse: !aAtEnd, out var yA);
            var ptsB = ExtractPoints(roadB, reverse: bAtEnd, out var yB);
            if (ptsA.Count < 2 || ptsB.Count < 2) return false;

            var lenA = PolyLength(ptsA, out var cumA);
            var lenB = PolyLength(ptsB, out var cumB);
            var hw = MathF.Max(2.6f, MathF.Max(roadA.widthMeters, roadB.widthMeters) * 0.5f);
            var availLeg = MathF.Min(lenA, lenB);
            var prelim = MathF.Min(Math.Clamp(hw * 2.5f, 8.0f, 20.0f), availLeg * 0.42f);
            if (prelim < 4.0f) return false;

            // Measure the fold angle at a preliminary setback, then back the cut off to the exact geometric
            // non-overlap distance so a sharp hairpin can never fold its two paved strips into a pointed wedge.
            SampleAlong(ptsA, cumA, lenA - prelim, out var d0In);
            SampleAlong(ptsB, cumB, prelim, out var d0Out);
            var fold = d0In.Dot(d0Out);
            if (fold >= AcuteDotThreshold) return false;
            var cut = AcuteSetback(fold, hw, availLeg);
            if (cut < 4.0f) return false;

            var sIn = lenA - cut;
            var pIn = SampleAlong(ptsA, cumA, sIn, out var dirIn);
            var pOut = SampleAlong(ptsB, cumB, cut, out var dirOut);

            var corner = (ptsA[^1] + ptsB[0]) * 0.5f;
            var arc = BuildFilletArc(pIn, corner, pOut, dirIn, dirOut, hw, cut);
            var yIn = SampleY(ptsA, cumA, yA, sIn, terrain);
            var yOut = SampleY(ptsB, cumB, yB, cut, terrain);
            var half = ArcSteps / 2;

            var newA = TrimPrefix(ptsA, cumA, sIn, yA, out var newYA);
            for (var k = 0; k <= half; k++) AddArcSample(newA, newYA, arc[k], Mathf.Lerp(yIn, yOut, k / (float)ArcSteps), terrain, yA != null);
            var newB = new List<Vector2>(ptsB.Count + half + 1);
            var newYB = yB != null ? new List<float>(ptsB.Count + half + 1) : null;
            for (var k = half; k <= ArcSteps; k++) AddArcSample(newB, newYB, arc[k], Mathf.Lerp(yIn, yOut, k / (float)ArcSteps), terrain, yB != null);
            AppendSuffix(ptsB, cumB, cut, yB, newB, newYB);

            WriteBack(roadA, newA, newYA, reverse: !aAtEnd);
            WriteBack(roadB, newB, newYB, reverse: bAtEnd);
            return true;
        }

        private static int FilletAcuteInteriorVertices(Zombera.World.Roads.RoadPolyline road, WorldTerrainSampler terrain)
        {
            if (road?.pointsXZ == null || road.pointsXZ.Count < 3) return 0;
            var pts = ExtractPoints(road, reverse: false, out var ys);
            var hw = MathF.Max(2.6f, road.widthMeters * 0.5f);
            var totalFixed = 0;

            for (var pass = 0; pass < 2; pass++)
            {
                var passFixed = 0;
                var totalLen = PolyLength(pts, out var cum);
                if (totalLen < 10f) break;

                var dst = new List<Vector2>(pts.Count + 16) { pts[0] };
                var dstS = new List<float>(pts.Count + 16) { 0f };
                var dstY = ys != null ? new List<float>(pts.Count + 16) { ys[0] } : null;
                var lastArcEndS = 0f;

                for (var i = 1; i < pts.Count - 1; i++)
                {
                    if (cum[i] <= lastArcEndS + 0.25f) continue;
                    var dirIn = ChordDir(pts, i, -1);
                    var dirOut = ChordDir(pts, i, 1);
                    // Acute if the local chord folds back, OR a tight multi-edge U-turn folds back over <28 m
                    // (each single vertex looked gentle but the cumulative bend reverses direction).
                    if (dirIn.Dot(dirOut) >= AcuteDotThreshold && !IsCumulativeHairpin(pts, cum, i))
                    {
                        if (pts[i].DistanceSquaredTo(dst[^1]) > 0.04f)
                        {
                            dst.Add(pts[i]); dstS.Add(cum[i]);
                            dstY?.Add(ys[i]);
                        }
                        continue;
                    }

                    var availBack = cum[i] - MathF.Max(1.5f, lastArcEndS);
                    var availFwd = (totalLen - 1.5f) - cum[i];
                    var availLeg = MathF.Min(availBack, availFwd);
                    var fold = dirIn.Dot(dirOut);
                    var cut = fold < AcuteDotThreshold
                        ? AcuteSetback(fold, hw, availLeg)
                        : MathF.Min(Math.Clamp(hw * 2.5f, 8.0f, 20.0f), availLeg * 0.85f);
                    if (cut < 3.5f)
                    {
                        dst.Add(pts[i]); dstS.Add(cum[i]); dstY?.Add(ys[i]);
                        continue;
                    }

                    var sIn = cum[i] - cut;
                    var sOut = cum[i] + cut;
                    var pIn = SampleAlong(pts, cum, sIn, out var tanIn);
                    var pOut = SampleAlong(pts, cum, sOut, out var tanOut);
                    var arc = BuildFilletArc(pIn, pts[i], pOut, tanIn, tanOut, hw, cut);
                    var yIn = SampleY(pts, cum, ys, sIn, terrain);
                    var yOut = SampleY(pts, cum, ys, sOut, terrain);

                    while (dst.Count > 1 && dstS[^1] >= sIn - 0.15f)
                    {
                        dst.RemoveAt(dst.Count - 1);
                        dstS.RemoveAt(dstS.Count - 1);
                        dstY?.RemoveAt(dstY.Count - 1);
                    }
                    for (var k = 0; k <= ArcSteps; k++)
                    {
                        var t = k / (float)ArcSteps;
                        AddArcSample(dst, dstY, arc[k], Mathf.Lerp(yIn, yOut, t), terrain, dstY != null);
                        dstS.Add(Mathf.Lerp(sIn, sOut, t));
                    }
                    lastArcEndS = sOut;
                    passFixed++;
                }

                if (pts[^1].DistanceSquaredTo(dst[^1]) > 0.04f) { dst.Add(pts[^1]); dstY?.Add(ys[^1]); }
                else { dst[^1] = pts[^1]; if (dstY != null) dstY[^1] = ys[^1]; }

                pts = dst;
                ys = dstY;
                totalFixed += passFixed;
                if (passFixed == 0) break;
            }

            if (totalFixed > 0) WriteBack(road, pts, ys, reverse: false);
            return totalFixed;
        }

        // Diagnostic only: counts centreline vertices whose local chords still fold back (dot < -0.35).
        private static int CountAcuteBends(LoadedWorldSimScene scene)
        {
            var acute = 0;
            foreach (var road in scene.Polylines)
            {
                var p = road?.pointsXZ;
                if (p == null || p.Count < 3) continue;
                for (var i = 1; i < p.Count - 1; i++)
                {
                    var a = new Vector2(p[i].x - p[i - 1].x, p[i].y - p[i - 1].y);
                    var b = new Vector2(p[i + 1].x - p[i].x, p[i + 1].y - p[i].y);
                    if (a.LengthSquared() < 1e-4f || b.LengthSquared() < 1e-4f) continue;
                    if (a.Normalized().Dot(b.Normalized()) < -0.35f) acute++;
                }
            }
            return acute;
        }

        private static Vector2[] BuildFilletArc(
            Vector2 pIn, Vector2 corner, Vector2 pOut, Vector2 dirIn, Vector2 dirOut, float halfW, float cut)
        {
            // R26-C1: short tangent handles keep the U-turn belly OUTSIDE the sharp V-tip. The old cut*0.78 m
            // drove c1/c2 straight back through the corner and recreated the R25 pointed-wedge. Never use cut.
            var sepVec = pOut - pIn;
            var sep = sepVec.Length();
            var tanLen = Math.Clamp(sep * 0.65f, halfW * 1.55f, MathF.Max(halfW * 2.6f, sep * 0.85f));
            var c1 = pIn + dirIn * tanLen;
            var c2 = pOut - dirOut * tanLen;

            // Always flare the belly outward along the pIn->pOut chord so the U-turn is wider than sep and can
            // never pinch into a point, even when the legs are already well separated.
            var side = sep > 0.25f ? sepVec / sep : new Vector2(-dirIn.Y, dirIn.X);
            var flare = MathF.Max(0f, (halfW * 2.8f - sep) * 0.6f) + halfW * 0.35f;
            c1 -= side * flare;
            c2 += side * flare;

            var arc = new Vector2[ArcSteps + 1];
            for (var k = 0; k <= ArcSteps; k++)
            {
                var t = k / (float)ArcSteps;
                var u = 1f - t;
                arc[k] = u * u * u * pIn + 3f * u * u * t * c1 + 3f * u * t * t * c2 + t * t * t * pOut;
            }
            return arc;
        }

        // True when the centreline doubles back over a short span: the net direction into vertex i reverses
        // against the net direction out of it within ~28 m, even if no single vertex angle is acute.
        private static bool IsCumulativeHairpin(List<Vector2> pts, float[] cum, int i)
        {
            const float half = 14f;
            var lo = i;
            while (lo > 0 && cum[i] - cum[lo] < half) lo--;
            var hi = i;
            while (hi < pts.Count - 1 && cum[hi] - cum[i] < half) hi++;
            if (lo == i || hi == i) return false;
            var inDir = pts[i] - pts[lo];
            var outDir = pts[hi] - pts[i];
            if (inDir.LengthSquared() < 1e-4f || outDir.LengthSquared() < 1e-4f) return false;
            return inDir.Normalized().Dot(outDir.Normalized()) < -0.42f; // > ~115 deg cumulative turn
        }

        private static Vector2 ChordDir(List<Vector2> pts, int idx, int step)
        {
            var cur = idx;
            while (cur + step >= 0 && cur + step < pts.Count)
            {
                cur += step;
                var v = step < 0 ? pts[idx] - pts[cur] : pts[cur] - pts[idx];
                if (v.LengthSquared() >= 4.0f) return v.Normalized();
            }
            var fallback = step < 0 ? pts[idx] - pts[Math.Max(0, idx - 1)] : pts[Math.Min(pts.Count - 1, idx + 1)] - pts[idx];
            return fallback.LengthSquared() > 1e-4f ? fallback.Normalized() : Vector2.Right;
        }

        private static List<Vector2> ExtractPoints(Zombera.World.Roads.RoadPolyline road, bool reverse, out List<float> ys)
        {
            var src = road.pointsXZ;
            var n = src.Count;
            var pts = new List<Vector2>(n);
            var hasY = road.profileY != null && road.profileY.Count == n;
            ys = hasY ? new List<float>(n) : null;
            for (var i = 0; i < n; i++)
            {
                var idx = reverse ? n - 1 - i : i;
                pts.Add(new Vector2(src[idx].x, src[idx].y));
                if (hasY) ys.Add(road.profileY[idx]);
            }
            return pts;
        }

        private static void WriteBack(Zombera.World.Roads.RoadPolyline road, List<Vector2> pts, List<float> ys, bool reverse)
        {
            if (pts.Count < 2 || road.pointsXZ.Count == 0) return;
            var template = road.pointsXZ[0];
            road.pointsXZ.Clear();
            var writeY = ys != null && ys.Count == pts.Count && road.profileY != null;
            if (writeY) road.profileY.Clear();
            for (var i = 0; i < pts.Count; i++)
            {
                var idx = reverse ? pts.Count - 1 - i : i;
                var v = template;
                v.x = pts[idx].X;
                v.y = pts[idx].Y;
                road.pointsXZ.Add(v);
                if (writeY) road.profileY.Add(ys[idx]);
            }
        }

        private static float PolyLength(List<Vector2> pts, out float[] cum)
        {
            cum = new float[pts.Count];
            for (var i = 1; i < pts.Count; i++) cum[i] = cum[i - 1] + pts[i - 1].DistanceTo(pts[i]);
            return cum[^1];
        }

        private static Vector2 SampleAlong(List<Vector2> pts, float[] cum, float s, out Vector2 tangent)
        {
            s = Math.Clamp(s, 0f, cum[^1]);
            for (var i = 1; i < pts.Count; i++)
            {
                if (s > cum[i] && i < pts.Count - 1) continue;
                var seg = MathF.Max(1e-4f, cum[i] - cum[i - 1]);
                var t = Math.Clamp((s - cum[i - 1]) / seg, 0f, 1f);
                var d = pts[i] - pts[i - 1];
                tangent = d.LengthSquared() > 1e-4f ? d.Normalized() : Vector2.Right;
                return pts[i - 1].Lerp(pts[i], t);
            }
            tangent = Vector2.Right;
            return pts[^1];
        }

        private static float SampleY(List<Vector2> pts, float[] cum, List<float> ys, float s, WorldTerrainSampler terrain)
        {
            if (ys != null && ys.Count == pts.Count)
            {
                for (var i = 1; i < pts.Count; i++)
                {
                    if (s > cum[i] && i < pts.Count - 1) continue;
                    var seg = MathF.Max(1e-4f, cum[i] - cum[i - 1]);
                    return Mathf.Lerp(ys[i - 1], ys[i], Math.Clamp((s - cum[i - 1]) / seg, 0f, 1f));
                }
                return ys[^1];
            }
            var p = SampleAlong(pts, cum, s, out _);
            return terrain?.Sample(p.X, p.Y) ?? 0f;
        }

        private static List<Vector2> TrimPrefix(List<Vector2> pts, float[] cum, float maxS, List<float> ys, out List<float> outY)
        {
            var res = new List<Vector2>(pts.Count);
            outY = ys != null ? new List<float>(pts.Count) : null;
            for (var i = 0; i < pts.Count && cum[i] < maxS - 0.15f; i++)
            {
                res.Add(pts[i]);
                outY?.Add(ys[i]);
            }
            return res;
        }

        private static void AppendSuffix(List<Vector2> pts, float[] cum, float minS, List<float> ys, List<Vector2> dst, List<float> dstY)
        {
            for (var i = 0; i < pts.Count; i++)
            {
                if (cum[i] <= minS + 0.15f) continue;
                dst.Add(pts[i]);
                dstY?.Add(ys[i]);
            }
            if (dst.Count < 2) { dst.Add(pts[^1]); dstY?.Add(ys[^1]); }
        }

        private static void AddArcSample(List<Vector2> dst, List<float> dstY, Vector2 pt, float interpY, WorldTerrainSampler terrain, bool hasY)
        {
            if (dst.Count > 0 && dst[^1].DistanceSquaredTo(pt) < 0.04f) return;
            dst.Add(pt);
            if (!hasY) return;
            var gy = terrain != null ? terrain.Sample(pt.X, pt.Y) : interpY;
            dstY.Add(Mathf.Lerp(interpY, gy, 0.35f));
        }

        private static long CellKey(int gx, int gz) => ((long)gx << 32) ^ (uint)gz;
    }
}
