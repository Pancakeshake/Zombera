// TerrainRoadLotGrader.DownhillFill.cs — Downhill mountain road shoulder fill benching &
// roadbed sag recovery with building-pad and lower-road elevation protection.

using System;
using System.Collections.Generic;
using System.Text.Json;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class TerrainRoadLotGrader
    {
        private readonly record struct FillStation(
            float X, float Z, float Dnx, float Dnz, float RoadY, float DeckY, float SideDownY, float SlopeBlend);

        private static void ApplyDownhillFillSlopes(
            JsonElement root, float[] heights, float[] roadWeight, List<int> roadCoreActive,
            int w, int h, float cell, float ox, float oz)
        {
            // Smooth localized roadbed potholes before filling, run Pass 1 (roadbed sag recovery + fill),
            // lift any remaining concave roadbed potholes strictly upward, and finish with Pass 2
            // (downhill-only outer shoulder flush) so grass rises cleanly to the final smooth sidewalk!
            SmoothCoreFillTransitions(heights, roadWeight, roadCoreActive, w, cell, 4, upwardOnly: false);
            RunDownhillFillPass(root, heights, w, h, cell, ox, oz, downhillFlushOnly: false);
            SmoothCoreFillTransitions(heights, roadWeight, roadCoreActive, w, cell, 4, upwardOnly: true);
            RunDownhillFillPass(root, heights, w, h, cell, ox, oz, downhillFlushOnly: true);
        }

        private static void SmoothCoreFillTransitions(
            float[] heights, float[] roadWeight, List<int> roadCoreActive, int w, float cell, int passes, bool upwardOnly)
        {
            if (roadCoreActive.Count == 0) return;
            var tmp = new float[roadCoreActive.Count];
            var maxStep = cell * 0.112f;
            for (var p = 0; p < passes; p++)
            {
                for (var i = 0; i < roadCoreActive.Count; i++)
                {
                    var k = roadCoreActive[i];
                    tmp[i] = SmoothCoreCell(heights, roadWeight, k, w, maxStep, upwardOnly);
                }
                for (var i = 0; i < roadCoreActive.Count; i++) heights[roadCoreActive[i]] = tmp[i];
            }
        }

        private static float SmoothCoreCell(
            float[] heights, float[] roadWeight, int k, int w, float maxStep, bool upwardOnly)
        {
            float sum = 0f, wt = 0f, minN = float.PositiveInfinity, maxN = float.NegativeInfinity;
            AccumCoreNeighbor(heights, roadWeight, k - 1, 1f, true, ref sum, ref wt, ref minN, ref maxN);
            AccumCoreNeighbor(heights, roadWeight, k + 1, 1f, true, ref sum, ref wt, ref minN, ref maxN);
            AccumCoreNeighbor(heights, roadWeight, k - w, 1f, true, ref sum, ref wt, ref minN, ref maxN);
            AccumCoreNeighbor(heights, roadWeight, k + w, 1f, true, ref sum, ref wt, ref minN, ref maxN);
            AccumCoreNeighbor(heights, roadWeight, k - w - 1, 0.5f, false, ref sum, ref wt, ref minN, ref maxN);
            AccumCoreNeighbor(heights, roadWeight, k - w + 1, 0.5f, false, ref sum, ref wt, ref minN, ref maxN);
            AccumCoreNeighbor(heights, roadWeight, k + w - 1, 0.5f, false, ref sum, ref wt, ref minN, ref maxN);
            AccumCoreNeighbor(heights, roadWeight, k + w + 1, 0.5f, false, ref sum, ref wt, ref minN, ref maxN);
            if (wt < 2.5f) return heights[k];
            var avg = sum / wt;
            if (upwardOnly && avg <= heights[k]) return heights[k];
            var blend = upwardOnly ? 0.65f : 0.52f;
            var next = heights[k] + (avg - heights[k]) * blend;
            if (!float.IsFinite(minN)) return next;
            if (upwardOnly) return MathF.Min(next, minN + maxStep);
            var lo = maxN - maxStep;
            var hi = minN + maxStep;
            return lo <= hi ? Math.Clamp(next, lo, hi) : 0.5f * (minN + maxN);
        }

        private static void AccumCoreNeighbor(
            float[] heights, float[] roadWeight, int nb, float wFactor, bool isCardinal,
            ref float sum, ref float wt, ref float minN, ref float maxN)
        {
            if (roadWeight[nb] < 0.50f) return;
            var h = heights[nb];
            sum += h * wFactor;
            wt += wFactor;
            if (!isCardinal) return;
            if (h < minN) minN = h;
            if (h > maxN) maxN = h;
        }

        private static void RunDownhillFillPass(
            JsonElement root, float[] heights, int w, int h, float cell, float ox, float oz, bool downhillFlushOnly)
        {
            if (!root.TryGetProperty("roads", out var roads) || roads.ValueKind != JsonValueKind.Array) return;
            var n = w * h;
            var fillEnv = new float[n];
            var fillWt = new float[n];
            var minCapY = new float[n];
            Array.Fill(fillEnv, float.NegativeInfinity);
            Array.Fill(minCapY, float.PositiveInfinity);

            StampBuildingFillCaps(root, heights, minCapY, w, h, cell, ox, oz);
            var longRoadPts = BuildLongRoadPointHash(roads);

            var stations = new List<FillStation>(64);
            foreach (var rd in roads.EnumerateArray())
            {
                if (!rd.TryGetProperty("points", out var pts) || pts.ValueKind != JsonValueKind.Array) continue;
                var len = pts.GetArrayLength();
                if (len < 2) continue;
                var rw = rd.TryGetProperty("widthMeters", out var wEl) && wEl.ValueKind == JsonValueKind.Number
                    ? (float)wEl.GetDouble() : 7.5f;
                var isMajor = IsMajorRoad(rd);
                // Skip dangling raw local/town micro-stubs (< 16.5m) that RoadNetworkConditioner prunes,
                // while keeping short interior connectors attached at both ends to active roads.
                if (!isMajor && MeasureRoadLength(pts, len) < 16.5f && !IsConnectedAtBothEnds(pts, len, longRoadPts))
                    continue;

                var halfW = rw * 0.5f;
                var shoulderR = halfW + 2.4f;
                var coreR = MathF.Max(16f, halfW + 13.5f);
                var fillR = coreR + 38f;
                SampleRoadFillStations(pts, len, heights, w, h, cell, ox, oz, halfW, stations);
                SmoothFillStationsLongitudinal(stations);
                for (var s = 0; s < stations.Count; s++)
                    StampFillDisk(fillEnv, fillWt, minCapY, w, h, cell, ox, oz, stations[s], halfW, shoulderR, fillR, downhillFlushOnly);
            }

            for (var k = 0; k < n; k++)
            {
                if (fillWt[k] <= 0.005f) continue;
                var target = float.IsFinite(minCapY[k]) ? MathF.Min(fillEnv[k], minCapY[k]) : fillEnv[k];
                var excess = target - heights[k];
                if (excess <= 0.06f) continue;
                var ramp = Math.Clamp((excess - 0.06f) / 0.20f, 0f, 1f);
                ramp = ramp * ramp * (3f - 2f * ramp);
                heights[k] += excess * (0.96f * fillWt[k] * ramp);
            }
        }

        private static void StampBuildingFillCaps(
            JsonElement root, float[] heights, float[] minCapY, int w, int h, float cell, float ox, float oz)
        {
            if (!root.TryGetProperty("buildings", out var bldgs) || bldgs.ValueKind != JsonValueKind.Array) return;
            foreach (var b in bldgs.EnumerateArray())
            {
                if (!b.TryGetProperty("rect", out var r) || r.ValueKind != JsonValueKind.Array || r.GetArrayLength() < 4) continue;
                var rx = r[0].GetSingle(); var rz = r[1].GetSingle();
                var rw = r[2].GetSingle(); var rd = r[3].GetSingle();
                if (rw <= 0.1f || rd <= 0.1f) continue;
                var cx = rx + rw * 0.5f; var cz = rz + rd * 0.5f;
                var padY = Sample(heights, w, h, cell, ox, oz, cx, cz);
                var innerR = MathF.Max(rw, rd) * 0.55f + 3.2f;
                var outerR = innerR + 12.0f;
                var gx0 = Math.Max(1, (int)MathF.Floor((cx - outerR - ox) / cell));
                var gx1 = Math.Min(w - 2, (int)MathF.Ceiling((cx + outerR - ox) / cell));
                var gz0 = Math.Max(1, (int)MathF.Floor((cz - outerR - oz) / cell));
                var gz1 = Math.Min(h - 2, (int)MathF.Ceiling((cz + outerR - oz) / cell));
                for (var gz = gz0; gz <= gz1; gz++)
                {
                    var dz = oz + (gz + 0.5f) * cell - cz;
                    var row = gz * w;
                    for (var gx = gx0; gx <= gx1; gx++)
                    {
                        var d = Hypot(ox + (gx + 0.5f) * cell - cx, dz);
                        if (d >= outerR) continue;
                        var cap = padY + 0.12f + MathF.Max(0f, d - innerR) * 0.24f;
                        var k = row + gx;
                        if (cap < minCapY[k]) minCapY[k] = cap;
                    }
                }
            }
        }

        private static void SampleRoadFillStations(
            JsonElement pts, int len, float[] heights, int w, int h, float cell, float ox, float oz,
            float halfW, List<FillStation> stations)
        {
            stations.Clear();
            float px = 0f, pz = 0f; var hasPrev = false;
            var stepLen = MathF.Max(3.5f, cell * 0.45f);
            for (var i = 0; i < len; i++)
            {
                var p = pts[i];
                if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() < 3) continue;
                var x = p[0].GetSingle(); var z = p[2].GetSingle();
                if (!hasPrev) { px = x; pz = z; hasPrev = true; continue; }
                var dx = x - px; var dz = z - pz;
                var dist = Hypot(dx, dz);
                var nx = dist > 1e-4f ? -dz / dist : 0f;
                var nz = dist > 1e-4f ? dx / dist : 1f;
                var steps = Math.Max(1, (int)MathF.Ceiling(dist / stepLen));
                for (var s = 0; s <= steps; s++)
                {
                    if (s == 0 && stations.Count > 0) continue;
                    var t = (float)s / steps;
                    stations.Add(EvaluateFillStation(heights, w, h, cell, ox, oz, px + dx * t, pz + dz * t, nx, nz, halfW));
                }
                px = x; pz = z;
            }
        }

        private static FillStation EvaluateFillStation(
            float[] heights, int w, int h, float cell, float ox, float oz, float cx, float cz, float nx, float nz, float halfW)
        {
            var roadY = Sample(heights, w, h, cell, ox, oz, cx, cz);
            var sideOff = halfW + 1.75f;
            var rimA = Sample(heights, w, h, cell, ox, oz, cx - nx * sideOff, cz - nz * sideOff);
            var rimB = Sample(heights, w, h, cell, ox, oz, cx + nx * sideOff, cz + nz * sideOff);
            var downSign = rimA <= rimB ? -1f : 1f;
            var dnx = nx * downSign;
            var dnz = nz * downSign;

            // Match RoadMeshStreamBuilder.SampleCrossSection so the downhill fill bench meets the actual rendered sidewalk!
            var tyC = SampleSurfaceMax(heights, w, h, cell, ox, oz, cx, cz);
            var tyUp = SampleSurfaceMax(heights, w, h, cell, ox, oz, cx - dnx * halfW, cz - dnz * halfW);
            var tyDn = SampleSurfaceMax(heights, w, h, cell, ox, oz, cx + dnx * halfW, cz + dnz * halfW);
            var tySideDn = SampleSurfaceMax(heights, w, h, cell, ox, oz, cx + dnx * sideOff, cz + dnz * sideOff);

            var estDeck = MathF.Max(tyC, 0.5f * (tyUp + tyDn)) + 0.14f;
            var maxTilt = MathF.Max(2.2f, halfW) * 0.125f;
            var tilt = Math.Clamp((tyUp - tyDn) * 0.48f, -maxTilt, maxTilt);
            var estYUp = MathF.Max(estDeck + tilt, tyUp + 0.12f);
            var estYDn = MathF.Max(MathF.Max(estDeck - tilt, tyDn + 0.12f), estYUp - 2f * maxTilt);
            var estSideDn = MathF.Max(estYDn + 0.13f, tySideDn + 0.10f);

            var crossDiff = MathF.Max(0f, MathF.Max(rimA, rimB) - MathF.Min(rimA, rimB));
            var slopeBlend = Math.Clamp((crossDiff - 0.50f) / 0.85f, 0f, 1f);
            return new FillStation(cx, cz, dnx, dnz, roadY, MathF.Min(estDeck, roadY + 1.35f), MathF.Min(estSideDn, roadY + 1.50f), slopeBlend);
        }

        private static void SmoothFillStationsLongitudinal(List<FillStation> stations)
        {
            var n = stations.Count;
            if (n < 4) return;
            var deck = new float[n]; var side = new float[n];
            var loDeck = new float[n]; var loSide = new float[n];
            for (var i = 0; i < n; i++) { deck[i] = loDeck[i] = stations[i].DeckY; side[i] = loSide[i] = stations[i].SideDownY; }
            var nextD = new float[n]; var nextS = new float[n];
            const float maxLift = 0.28f;
            for (var pass = 0; pass < 10; pass++)
            {
                nextD[0] = deck[0]; nextD[n - 1] = deck[n - 1];
                nextS[0] = side[0]; nextS[n - 1] = side[n - 1];
                for (var i = 1; i < n - 1; i++)
                {
                    nextD[i] = Math.Clamp(0.25f * deck[i - 1] + 0.50f * deck[i] + 0.25f * deck[i + 1], loDeck[i], loDeck[i] + maxLift);
                    nextS[i] = Math.Clamp(0.25f * side[i - 1] + 0.50f * side[i] + 0.25f * side[i + 1], loSide[i], loSide[i] + maxLift);
                }
                Array.Copy(nextD, deck, n);
                Array.Copy(nextS, side, n);
            }
            for (var i = 0; i < n; i++) stations[i] = stations[i] with { DeckY = deck[i], SideDownY = side[i] };
        }

        private readonly record struct FillStampParams(
            FillStation St, float HalfW, float ShoulderR, float FillR, float CoreGuardR,
            float InnerShelfR, float ShelfR, float DeckGuardR, float Span, float BenchSlope, float BenchDrop, bool DownhillFlushOnly);

        private static void StampFillDisk(
            float[] fillEnv, float[] fillWt, float[] minCapY, int w, int h, float cell, float ox, float oz,
            FillStation st, float halfW, float shoulderR, float fillR, bool downhillFlushOnly)
        {
            var gx0 = Math.Max(1, (int)MathF.Floor((st.X - fillR - ox) / cell));
            var gx1 = Math.Min(w - 2, (int)MathF.Ceiling((st.X + fillR - ox) / cell));
            var gz0 = Math.Max(1, (int)MathF.Floor((st.Z - fillR - oz) / cell));
            var gz1 = Math.Min(h - 2, (int)MathF.Ceiling((st.Z + fillR - oz) / cell));
            var innerShelfR = shoulderR + MathF.Min(cell * (downhillFlushOnly ? 0.54f : 0.40f), downhillFlushOnly ? 8.1f : 6.0f);
            var shelfR = shoulderR + MathF.Min(cell * (downhillFlushOnly ? 0.90f : 0.78f), downhillFlushOnly ? 13.5f : 11.7f);
            var benchSlope = downhillFlushOnly ? 0.08f : 0.13f;
            var p = new FillStampParams(
                st, halfW, shoulderR, fillR, halfW * 0.65f, innerShelfR, shelfR,
                MathF.Max(shoulderR + cell * 1.15f, shoulderR + 14.0f), MathF.Max(1f, fillR - shelfR),
                benchSlope, (shelfR - innerShelfR) * benchSlope, downhillFlushOnly);

            for (var gz = gz0; gz <= gz1; gz++)
            {
                var dz = oz + (gz + 0.5f) * cell - st.Z;
                var row = gz * w;
                for (var gx = gx0; gx <= gx1; gx++)
                    ApplyFillStationToCell(fillEnv, fillWt, minCapY, row + gx, ox + (gx + 0.5f) * cell - st.X, dz, p);
            }
        }

        private static void ApplyFillStationToCell(
            float[] fillEnv, float[] fillWt, float[] minCapY, int k, float dx, float dz, FillStampParams p)
        {
            var d = Hypot(dx, dz);
            if (d >= p.FillR) return;
            var st = p.St;
            var sideProj = dx * st.Dnx + dz * st.Dnz;
            var sideW = Math.Clamp(sideProj / MathF.Max(1.8f, p.CoreGuardR), 0f, 1f);
            var refY = st.DeckY + (st.SideDownY - st.DeckY) * sideW;
            if (d <= p.DeckGuardR)
            {
                var guardBase = d <= p.CoreGuardR ? st.DeckY - 0.16f : refY - 0.04f;
                var capSlope = p.DownhillFlushOnly ? 0.24f : 0.15f;
                var cap = guardBase + MathF.Max(0f, d - p.ShoulderR) * capSlope;
                if (cap < minCapY[k]) minCapY[k] = cap;
            }
            if (p.DownhillFlushOnly && (sideProj < p.HalfW * 0.55f || d <= p.HalfW * 0.78f)) return;
            if (d <= p.CoreGuardR)
            {
                UpdateFillCell(fillEnv, fillWt, k, st.DeckY - 0.18f, 0.90f);
                return;
            }
            var shRef = MathF.Min(st.SideDownY - (p.DownhillFlushOnly ? 0.03f : 0.08f), st.DeckY + (p.DownhillFlushOnly ? 0.09f : 0.06f));
            var baseRef = p.DownhillFlushOnly ? shRef : MathF.Min(refY - 0.08f, st.DeckY + 0.06f);
            const float fillSlope = 1f / 2.60f;
            var target = d <= p.InnerShelfR ? baseRef
                : d <= p.ShelfR ? baseRef - (d - p.InnerShelfR) * p.BenchSlope
                : baseRef - p.BenchDrop - (d - p.ShelfR) * fillSlope;
            var wt = d <= p.ShelfR ? 1f : 0.5f * (1f + MathF.Cos(MathF.PI * (d - p.ShelfR) / p.Span));
            UpdateFillCell(fillEnv, fillWt, k, target, wt);
        }

        private static void UpdateFillCell(float[] fillEnv, float[] fillWt, int k, float target, float wt)
        {
            if (target > fillEnv[k]) fillEnv[k] = target;
            if (wt > fillWt[k]) fillWt[k] = wt;
        }

        private static bool IsMajorRoad(JsonElement rd) =>
            rd.TryGetProperty("roadClass", out var cEl) && cEl.ValueKind == JsonValueKind.String
            && (string.Equals(cEl.GetString(), "Highway", StringComparison.OrdinalIgnoreCase)
                || string.Equals(cEl.GetString(), "Arterial", StringComparison.OrdinalIgnoreCase));

        private static HashSet<long> BuildLongRoadPointHash(JsonElement roads)
        {
            var set = new HashSet<long>(4096);
            foreach (var rd in roads.EnumerateArray())
            {
                if (!rd.TryGetProperty("points", out var pts) || pts.ValueKind != JsonValueKind.Array) continue;
                var len = pts.GetArrayLength();
                if (len < 2) continue;
                if (!IsMajorRoad(rd) && MeasureRoadLength(pts, len) < 16.5f) continue;
                StampRoadPointsToHash(set, pts, len);
            }
            return set;
        }

        private static void StampRoadPointsToHash(HashSet<long> set, JsonElement pts, int len)
        {
            float px = 0f, pz = 0f;
            var hasPrev = false;
            for (var i = 0; i < len; i++)
            {
                var p = pts[i];
                if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() < 3) continue;
                var x = p[0].GetSingle(); var z = p[2].GetSingle();
                set.Add(RoadHashKey(x, z));
                if (hasPrev)
                {
                    var steps = Math.Max(1, (int)MathF.Ceiling(Hypot(x - px, z - pz) / 1.1f));
                    for (var s = 1; s < steps; s++)
                    {
                        var t = (float)s / steps;
                        set.Add(RoadHashKey(px + (x - px) * t, pz + (z - pz) * t));
                    }
                }
                px = x; pz = z; hasPrev = true;
            }
        }

        private static bool IsConnectedAtBothEnds(JsonElement pts, int len, HashSet<long> longRoadPts)
        {
            var p0 = pts[0]; var p1 = pts[len - 1];
            if (p0.ValueKind != JsonValueKind.Array || p0.GetArrayLength() < 3
                || p1.ValueKind != JsonValueKind.Array || p1.GetArrayLength() < 3)
                return false;
            return HasNearbyHashPoint(longRoadPts, p0[0].GetSingle(), p0[2].GetSingle())
                && HasNearbyHashPoint(longRoadPts, p1[0].GetSingle(), p1[2].GetSingle());
        }

        private static bool HasNearbyHashPoint(HashSet<long> set, float x, float z)
        {
            var gx = (int)MathF.Floor(x / 1.2f);
            var gz = (int)MathF.Floor(z / 1.2f);
            for (var dx = -1; dx <= 1; dx++)
                for (var dz = -1; dz <= 1; dz++)
                    if (set.Contains((((long)(gx + dx)) << 32) | (uint)(gz + dz))) return true;
            return false;
        }

        private static long RoadHashKey(float x, float z) =>
            (((long)(int)MathF.Floor(x / 1.2f)) << 32) | (uint)(int)MathF.Floor(z / 1.2f);

        private static float MeasureRoadLength(JsonElement pts, int len)
        {
            float sum = 0f, px = 0f, pz = 0f;
            var hasPrev = false;
            for (var i = 0; i < len; i++)
            {
                var p = pts[i];
                if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() < 3) continue;
                var x = p[0].GetSingle(); var z = p[2].GetSingle();
                if (hasPrev) sum += Hypot(x - px, z - pz);
                px = x; pz = z; hasPrev = true;
            }
            return sum;
        }

        private static float SampleSurfaceMax(float[] heights, int w, int h, float cell, float ox, float oz, float wx, float wz)
        {
            if (heights == null || heights.Length < w * h || w < 2 || h < 2) return 0f;
            var fx = Math.Clamp((wx - ox) / cell - 0.5f, 0f, w - 1.001f);
            var fz = Math.Clamp((wz - oz) / cell - 0.5f, 0f, h - 1.001f);
            var ix = (int)fx; var iz = (int)fz;
            var tx = fx - ix; var tz = fz - iz;
            var r0 = iz * w; var r1 = (iz + 1) * w;
            var a = heights[r0 + ix]; var b = heights[r0 + ix + 1];
            var c = heights[r1 + ix]; var d = heights[r1 + ix + 1];
            var bi = (a * (1f - tx) + b * tx) * (1f - tz) + (c * (1f - tx) + d * tx) * tz;
            var tri = (tx + tz <= 1f)
                ? a + (b - a) * tx + (c - a) * tz
                : d + (c - d) * (1f - tx) + (b - d) * (1f - tz);
            return MathF.Max(bi, tri);
        }
    }
}
