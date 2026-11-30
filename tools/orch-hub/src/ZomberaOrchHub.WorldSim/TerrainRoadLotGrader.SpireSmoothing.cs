// TerrainRoadLotGrader.SpireSmoothing.cs — Eliminates orphaned single-cell pyramid spires and
// sharp cut-bank cliffs at graded urban/lot boundaries while locking roadbeds, building pads,
// and leaving distant wilderness strictly untouched.

using System;
using System.Collections.Generic;
using System.Text.Json;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class TerrainRoadLotGrader
    {
        private const int SpireHaloCells = 6;
        private const float MaxTransitionSlope = 0.34f;
        private const float PeakCurvatureThreshM = 0.65f;

        private static void SmoothGradedBoundaryAndSpires(
            JsonElement root, float[] heights, float[] rawHeights, float[] roadWeight, float[] urbanWeight,
            int w, int h, float cell, float ox, float oz)
        {
            var n = w * h;
            var locked = BuildLockedRoadAndPadMask(root, roadWeight, w, h, cell, ox, oz);
            var haloDist = BuildGradedHaloDistance(heights, rawHeights, urbanWeight, w, h);

            var active = new List<int>(n / 8);
            var haloWeights = new List<float>(n / 8);
            for (var z = 1; z < h - 1; z++)
            {
                var row = z * w;
                for (var x = 1; x < w - 1; x++)
                {
                    var k = row + x;
                    var hd = haloDist[k];
                    if (hd < 0 || locked[k]) continue;
                    active.Add(k);
                    haloWeights.Add(ComputeHaloBlendWeight(hd));
                }
            }
            if (active.Count == 0) return;

            RelaxBoundaryCliffsAndSpires(heights, haloDist, active, haloWeights, w, cell, passes: 28);
        }

        private static bool[] BuildLockedRoadAndPadMask(
            JsonElement root, float[] roadWeight, int w, int h, float cell, float ox, float oz)
        {
            var locked = new bool[w * h];
            for (var i = 0; i < locked.Length; i++)
                if (roadWeight[i] >= 0.45f) locked[i] = true;

            if (!root.TryGetProperty("buildings", out var bldgs) || bldgs.ValueKind != JsonValueKind.Array)
                return locked;
            foreach (var b in bldgs.EnumerateArray())
            {
                if (!b.TryGetProperty("rect", out var r) || r.ValueKind != JsonValueKind.Array || r.GetArrayLength() < 4) continue;
                var rx = r[0].GetSingle(); var rz = r[1].GetSingle();
                var rw = r[2].GetSingle(); var rd = r[3].GetSingle();
                if (rw <= 0.1f || rd <= 0.1f) continue;
                LockPadDisk(locked, w, h, cell, ox, oz, rx + rw * 0.5f, rz + rd * 0.5f, MathF.Max(rw, rd) * 0.55f + 3.0f);
            }
            return locked;
        }

        private static void LockPadDisk(
            bool[] locked, int w, int h, float cell, float ox, float oz, float cx, float cz, float rad)
        {
            var gx0 = Math.Max(1, (int)MathF.Floor((cx - rad - ox) / cell));
            var gx1 = Math.Min(w - 2, (int)MathF.Ceiling((cx + rad - ox) / cell));
            var gz0 = Math.Max(1, (int)MathF.Floor((cz - rad - oz) / cell));
            var gz1 = Math.Min(h - 2, (int)MathF.Ceiling((cz + rad - oz) / cell));
            var r2 = rad * rad;
            for (var gz = gz0; gz <= gz1; gz++)
            {
                var dz = oz + (gz + 0.5f) * cell - cz;
                var row = gz * w;
                for (var gx = gx0; gx <= gx1; gx++)
                {
                    var dx = ox + (gx + 0.5f) * cell - cx;
                    if (dx * dx + dz * dz <= r2) locked[row + gx] = true;
                }
            }
        }

        private static sbyte[] BuildGradedHaloDistance(
            float[] heights, float[] rawHeights, float[] urbanWeight, int w, int h)
        {
            var n = w * h;
            var dist = new sbyte[n];
            Array.Fill(dist, (sbyte)-1);
            var queue = new Queue<int>(n / 10);

            for (var z = 1; z < h - 1; z++)
            {
                var row = z * w;
                for (var x = 1; x < w - 1; x++)
                {
                    var k = row + x;
                    if (urbanWeight[k] > 0.01f && MathF.Abs(heights[k] - rawHeights[k]) > 0.20f)
                    {
                        dist[k] = 0;
                        queue.Enqueue(k);
                    }
                }
            }

            while (queue.Count > 0)
            {
                var k = queue.Dequeue();
                var nd = (sbyte)(dist[k] + 1);
                if (nd > SpireHaloCells) continue;
                TryEnqueueHalo(dist, queue, k - 1, nd, w, h);
                TryEnqueueHalo(dist, queue, k + 1, nd, w, h);
                TryEnqueueHalo(dist, queue, k - w, nd, w, h);
                TryEnqueueHalo(dist, queue, k + w, nd, w, h);
            }
            return dist;
        }

        private static void TryEnqueueHalo(sbyte[] dist, Queue<int> queue, int nb, sbyte nd, int w, int h)
        {
            var x = nb % w; var z = nb / w;
            if (x <= 0 || x >= w - 1 || z <= 0 || z >= h - 1 || dist[nb] >= 0) return;
            dist[nb] = nd;
            queue.Enqueue(nb);
        }

        private static float ComputeHaloBlendWeight(sbyte hd)
        {
            if (hd <= 2) return 1.0f;
            var u = (hd - 2f) / (SpireHaloCells - 1f);
            return 0.5f * (1f + MathF.Cos(MathF.PI * Math.Clamp(u, 0f, 1f)));
        }

        private static void RelaxBoundaryCliffsAndSpires(
            float[] heights, sbyte[] haloDist, List<int> active, List<float> haloWeights, int w, float cell, int passes)
        {
            var maxStep = cell * MaxTransitionSlope;
            var tmp = new float[active.Count];
            for (var p = 0; p < passes; p++)
            {
                for (var i = 0; i < active.Count; i++)
                    tmp[i] = EvaluateSmoothHaloCell(heights, haloDist, active[i], haloWeights[i], w, maxStep);
                for (var i = 0; i < active.Count; i++)
                    heights[active[i]] = tmp[i];
            }
        }

        private static float EvaluateSmoothHaloCell(
            float[] heights, sbyte[] haloDist, int k, float baseW, int w, float maxStep)
        {
            var cur = heights[k];
            float hL = heights[k - 1], hR = heights[k + 1], hD = heights[k - w], hU = heights[k + w];
            var avg8 = (hL + hR + hD + hU
                + 0.5f * (heights[k - w - 1] + heights[k - w + 1] + heights[k + w - 1] + heights[k + w + 1])) / 6f;
            var minN = MathF.Min(MathF.Min(hL, hR), MathF.Min(hD, hU));
            var maxN = MathF.Max(MathF.Max(hL, hR), MathF.Max(hD, hU));
            var maxDiff = MathF.Max(MathF.Abs(cur - minN), MathF.Abs(maxN - cur));
            var lap = cur - avg8;

            var isSteep = maxDiff > maxStep;
            var isSharp = MathF.Abs(lap) > PeakCurvatureThreshM;
            if (!isSteep && !isSharp)
                return (haloDist[k] <= 2 && MathF.Abs(lap) > 0.28f) ? cur + (avg8 - cur) * 0.14f : cur;

            var effW = (lap > 1.25f || isSteep && haloDist[k] <= 3) ? MathF.Max(baseW, 0.85f) : baseW;
            var next = cur + (avg8 - cur) * (0.58f * effW);
            if (isSteep)
            {
                var lo = maxN - maxStep;
                var hi = minN + maxStep;
                var clamped = lo <= hi ? Math.Clamp(next, lo, hi) : 0.5f * (minN + maxN);
                next += (clamped - next) * (0.72f * effW);
            }
            return next;
        }
    }
}
