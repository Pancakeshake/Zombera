// RoadNetworkConditioner.Hairpins.cs — Sharp degree-2 overshoot hairpin elimination
// and shared macro-topology geometry helpers (road-class priority, polyline sampling, distances).

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadNetworkConditioner
    {
        private const float HairpinCosMin = 0.21f; // interior angle < ~78 deg

        private static List<RoadPolyline> SmoothAcuteHairpinElbows(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 3) return roads;
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var bGrid = BuildBuildingGrid(buildings);
            var removed = new bool[roads.Count];
            var any = false;

            for (var n = 0; n < clusters.Count; n++)
            {
                var es = inc[n];
                if (es == null || es.Count != 2) continue;
                var e0 = es[0]; var e1 = es[1];
                if (removed[e0.RoadIdx] || removed[e1.RoadIdx] || e0.RoadIdx == e1.RoadIdx) continue;
                if (roads[e0.RoadIdx].roadClass != RoadClass.Local || roads[e1.RoadIdx].roadClass != RoadClass.Local) continue;
                if (Vector2.Dot(e0.OutDir, e1.OutDir) < HairpinCosMin) continue;

                var longE = e0.Length >= e1.Length ? e0 : e1;
                var shortE = e0.Length >= e1.Length ? e1 : e0;
                if (TryRewriteOvershootHairpin(roads, clusters[n].Pos, clusters[shortE.OtherNode].Pos, longE, shortE, bGrid))
                {
                    removed[shortE.RoadIdx] = true;
                    any = true;
                }
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }

        private static bool TryRewriteOvershootHairpin(
            List<RoadPolyline> roads, Vector2 apexPos, Vector2 juncPos, AdjEdge longE, AdjEdge shortE,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            if (shortE.Length > 52.0f || longE.Length < 42.0f) return false;
            if (HasInteriorBuilding(roads[shortE.RoadIdx], bGrid, 8.0f, 10.0f)) return false;

            var toJunc = juncPos - apexPos;
            if (toJunc.magnitude < 6.0f) return false;
            var projAlongLong = Vector2.Dot(toJunc, longE.OutDir);
            if (projAlongLong < 2.0f) return false;

            var longRd = roads[longE.RoadIdx];
            var maxTrim = MathF.Min(56.0f, longE.Length * 0.45f);
            if (maxTrim < 14.0f) return false;
            var trimDist = Math.Clamp(projAlongLong + 24.0f, MathF.Min(22.0f, maxTrim), maxTrim);

            var ordered = new List<Vector2>(longRd.pointsXZ);
            if (!longE.AtEnd) ordered.Reverse();
            var keepEndDist = MathF.Max(10.0f, TotalLength(ordered) - trimDist);
            var trimmed = TruncatePolylineFromStart(ordered, keepEndDist, out var startTan);
            if (trimmed.Count < 2) return false;

            var pStart = trimmed[^1];
            var chord = juncPos - pStart;
            var chordLen = chord.magnitude;
            if (chordLen < 8.0f) return false;
            var ctrl = pStart + startTan * Math.Clamp(Vector2.Dot(chord, startTan) * 0.88f, chordLen * 0.35f, chordLen * 0.80f);
            var hw = MathF.Max(2.4f, longRd.widthMeters * 0.5f);

            const int arcSteps = 7;
            var arc = new List<Vector2>(arcSteps);
            for (var s = 1; s <= arcSteps; s++)
            {
                var t = (float)s / arcSteps; var inv = 1f - t;
                var pt = inv * inv * pStart + 2f * inv * t * ctrl + t * t * juncPos;
                if (s < arcSteps && HasBuildingNearPoint(pt, hw, bGrid, 2.5f)) return false;
                arc.Add(pt);
            }

            trimmed.AddRange(arc);
            if (!longE.AtEnd) trimmed.Reverse();
            longRd.pointsXZ = trimmed;
            return true;
        }

        private static List<Vector2> TruncatePolylineFromStart(List<Vector2> pts, float targetLen, out Vector2 endTan)
        {
            var res = new List<Vector2>(pts.Count) { pts[0] };
            var acc = 0f;
            endTan = (pts[1] - pts[0]).normalized;
            for (var i = 1; i < pts.Count; i++)
            {
                var seg = pts[i] - pts[i - 1];
                var step = seg.magnitude;
                if (step > 1e-4f) endTan = seg / step;
                if (acc + step >= targetLen)
                {
                    var t = step > 1e-4f ? Math.Clamp((targetLen - acc) / step, 0f, 1f) : 0f;
                    var cut = Vector2.Lerp(pts[i - 1], pts[i], t);
                    if ((cut - res[^1]).sqrMagnitude > 0.04f) res.Add(cut);
                    return res;
                }
                res.Add(pts[i]);
                acc += step;
            }
            return res;
        }

        private static int RoadClassRank(RoadClass cls) => cls switch
        {
            RoadClass.Highway => 3,
            RoadClass.Arterial => 2,
            _ => 1
        };

        private static bool IsEqualOrStrongerEdge(RoadPolyline a, RoadPolyline b) =>
            RoadClassRank(a.roadClass) >= RoadClassRank(b.roadClass) && a.widthMeters >= b.widthMeters - 0.5f;

        private static bool IsPreferredOver(RoadPolyline a, float lenA, RoadPolyline b, float lenB)
        {
            var rDiff = RoadClassRank(a.roadClass) - RoadClassRank(b.roadClass);
            if (rDiff != 0) return rDiff > 0;
            if (MathF.Abs(a.widthMeters - b.widthMeters) > 0.45f) return a.widthMeters > b.widthMeters;
            return MathF.Abs(lenA - lenB) > 2f ? lenA < lenB : a.id < b.id;
        }

        private static bool HasInteriorBuilding(
            RoadPolyline rd, Dictionary<long, List<WorldSimBuildingMeta>> bGrid, float endSkipM, float marginM)
        {
            if (bGrid.Count == 0 || rd.pointsXZ == null || rd.pointsXZ.Count < 2) return false;
            var pts = rd.pointsXZ;
            var total = TotalLength(pts);
            var hw = MathF.Max(2.4f, rd.widthMeters * 0.5f);
            var skip = MathF.Min(endSkipM, total * 0.30f);
            var acc = 0f;
            for (var i = 0; i < pts.Count; i++)
            {
                if (i > 0) acc += Vector2.Distance(pts[i - 1], pts[i]);
                if (acc >= skip && total - acc >= skip && HasBuildingNearPoint(pts[i], hw, bGrid, marginM))
                    return true;
            }
            return HasBuildingNearPoint(SamplePolylineAtFrac(pts, 0.5f), hw, bGrid, marginM);
        }

        private static float MaxSampleDistToPath(List<Vector2> testPts, List<Vector2> pathA, List<Vector2> pathB)
        {
            var maxD = 0f;
            for (var k = 1; k <= 3; k++)
            {
                var p = SamplePolylineAtFrac(testPts, k * 0.25f);
                var d = DistPointToPolyline(p, pathA);
                if (pathB != null) d = MathF.Min(d, DistPointToPolyline(p, pathB));
                if (d > maxD) maxD = d;
            }
            return maxD;
        }

        private static Vector2 SamplePolylineAtFrac(List<Vector2> pts, float frac)
        {
            var target = TotalLength(pts) * Math.Clamp(frac, 0f, 1f);
            var acc = 0f;
            for (var i = 1; i < pts.Count; i++)
            {
                var step = Vector2.Distance(pts[i - 1], pts[i]);
                if (acc + step >= target)
                    return Vector2.Lerp(pts[i - 1], pts[i], step > 1e-4f ? (target - acc) / step : 0f);
                acc += step;
            }
            return pts[^1];
        }

        private static float DistPointToPolyline(Vector2 p, List<Vector2> pts)
        {
            var best2 = float.MaxValue;
            for (var i = 1; i < pts.Count; i++)
            {
                var ab = pts[i] - pts[i - 1]; var l2 = ab.sqrMagnitude;
                var t = l2 > 1e-5f ? Math.Clamp(Vector2.Dot(p - pts[i - 1], ab) / l2, 0f, 1f) : 0f;
                var d2 = (p - (pts[i - 1] + ab * t)).sqrMagnitude;
                if (d2 < best2) best2 = d2;
            }
            return MathF.Sqrt(best2);
        }

        private static bool HasBuildingWithinRadius(
            Vector2 p, float radiusM, Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            if (bGrid.Count == 0) return false;
            var gx = (int)MathF.Floor(p.x / 32f); var gz = (int)MathF.Floor(p.y / 32f);
            var span = Math.Max(1, (int)MathF.Ceiling((radiusM + 14f) / 32f));
            for (var ox = -span; ox <= span; ox++)
            for (var oz = -span; oz <= span; oz++)
            {
                if (!bGrid.TryGetValue(CellKey(gx + ox, gz + oz), out var list)) continue;
                for (var k = 0; k < list.Count; k++)
                {
                    var b = list[k];
                    var lim = radiusM + MathF.Max(b.Width, b.Depth) * 0.5f;
                    var dx = p.x - b.X; var dz = p.y - b.Z;
                    if (dx * dx + dz * dz <= lim * lim) return true;
                }
            }
            return false;
        }

        private static List<RoadPolyline> FilterRemoved(List<RoadPolyline> roads, bool[] removed)
        {
            var kept = new List<RoadPolyline>(roads.Count);
            for (var i = 0; i < roads.Count; i++) if (!removed[i]) kept.Add(roads[i]);
            return kept;
        }
    }
}
