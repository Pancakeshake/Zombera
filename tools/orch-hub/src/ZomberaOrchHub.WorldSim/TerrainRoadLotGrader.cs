// TerrainRoadLotGrader.cs — Pure C# cut-and-fill civil-engineering terrain grader for road corridors
// and building lot pads. Runs identically in WorldScenePacker (WebGL ZWT1/ZWB2/ZWR2) and
// WorldSimSceneLoader (C# RoadAuditEngine / RoadMeshStreamBuilder / NavMesh / AI) so every layer
// shares the exact same smooth <= 15% urban street grades and terraced building pads.

using System;
using System.Text.Json;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class TerrainRoadLotGrader
    {
        public static bool GradeFromSceneJson(
            JsonElement root, float[] heights, int w, int h, float cell, float ox, float oz)
        {
            if (heights == null || heights.Length < w * h || w < 32 || h < 32 || cell <= 0.1f) return false;
            var rawHeights = (float[])heights.Clone();

            var roadWeight = new float[w * h];
            var urbanWeight = new float[w * h];
            StampRoadCorridors(root, roadWeight, urbanWeight, w, h, cell, ox, oz);
            StampBuildingPads(root, urbanWeight, w, h, cell, ox, oz);

            // Collect active urban & road cell indices once so sweeps run in ~24ms instead of scanning wilderness
            var roadActive = new System.Collections.Generic.List<int>(w * h / 12);
            var roadCoreActive = new System.Collections.Generic.List<int>(w * h / 16);
            var marginActive = new System.Collections.Generic.List<int>(w * h / 10);
            for (var z = 1; z < h - 1; z++)
            {
                var row = z * w;
                for (var x = 1; x < w - 1; x++)
                {
                    var idx = row + x;
                    if (roadWeight[idx] >= 0.14f)
                    {
                        roadActive.Add(idx);
                        if (roadWeight[idx] >= 0.72f) roadCoreActive.Add(idx);
                    }
                    else if (urbanWeight[idx] > 0.005f) marginActive.Add(idx);
                }
            }

            // Pass 1: Mass-conserving 2D pairwise edge-slope projection strictly on road corridors!
            // Keeps steep off-road hillside lots from pulling roadbeds out of grade (<= 10.6%)!
            EnforceMaxSlopePairwise(heights, roadWeight, roadActive, w, cell, 0.106f, 185);

            // Pass 2: Smooth cut-and-fill hillside embankment transitions outside road core
            RelaxCorridors(heights, urbanWeight, marginActive, w, cell * 0.16f, 34);

            // Pass 3: Gentle level terracing directly beneath building footprints (attenuated near graded roads!)
            TerraceBuildings(root, heights, roadWeight, w, h, cell, ox, oz);

            // Pass 4: Final road-corridor polish + core-only pairwise enforcement so curbs flow cleanly
            // without carving vertical cut-steps into far hillsides!
            EnforceMaxSlopePairwise(heights, roadWeight, roadActive, w, cell, 0.110f, 44);
            RelaxCorridors(heights, roadWeight, roadActive, w, cell * 0.116f, 8);
            EnforceMaxSlopePairwise(heights, roadWeight, roadCoreActive, w, cell, 0.112f, 14, minNeighborWt: 0.50f);

            // Pass 4b: Swell steep downhill road shoulders up into realistic 1:2.6 earth-fill slopes
            ApplyDownhillFillSlopes(root, heights, roadWeight, roadCoreActive, w, h, cell, ox, oz);

            // Pass 5: Fair downhill shoulder margin smoothly into natural hillside after final road grading
            RelaxCorridors(heights, urbanWeight, marginActive, w, cell * 0.165f, 20);

            // Pass 6: Smooth orphaned cut-bank spires & steep boundary cliffs while locking roads, pads, and wilderness
            SmoothGradedBoundaryAndSpires(root, heights, rawHeights, roadWeight, urbanWeight, w, h, cell, ox, oz);
            return true;
        }

        private static void EnforceMaxSlopePairwise(
            float[] heights, float[] roadWeight, System.Collections.Generic.List<int> roadActive,
            int w, float cell, float maxSlope, int sweeps, float minNeighborWt = 0.01f)
        {
            if (roadActive.Count == 0) return;
            var maxCard = cell * maxSlope;
            var maxDiag = cell * 1.4142135f * maxSlope;

            void ProjectEdge(int a, int b, float lim)
            {
                if (roadWeight[b] < minNeighborWt) return;
                var diff = heights[a] - heights[b];
                if (diff > lim)
                {
                    var d = 0.48f * (diff - lim);
                    heights[a] -= d;
                    heights[b] += d;
                }
                else if (diff < -lim)
                {
                    var d = 0.48f * (-diff - lim);
                    heights[a] += d;
                    heights[b] -= d;
                }
            }

            for (var s = 0; s < sweeps; s++)
            {
                var rev = (s & 1) == 1;
                var start = rev ? roadActive.Count - 1 : 0;
                var end = rev ? -1 : roadActive.Count;
                var step = rev ? -1 : 1;
                for (var i = start; i != end; i += step)
                {
                    var k = roadActive[i];
                    ProjectEdge(k, k + 1, maxCard);
                    ProjectEdge(k, k - 1, maxCard);
                    ProjectEdge(k, k + w, maxCard);
                    ProjectEdge(k, k - w, maxCard);
                    ProjectEdge(k, k + w + 1, maxDiag);
                    ProjectEdge(k, k + w - 1, maxDiag);
                }
            }
        }

        private static void RelaxCorridors(
            float[] heights, float[] weight, System.Collections.Generic.List<int> active, int w, float maxCellStep, int iterations)
        {
            if (active.Count == 0) return;
            var tmp = new float[active.Count];
            for (var iter = 0; iter < iterations; iter++)
            {
                for (var a = 0; a < active.Count; a++)
                {
                    var k = active[a];
                    var wt = weight[k];
                    var avg = (heights[k - 1] + heights[k + 1] + heights[k - w] + heights[k + w]
                        + 0.5f * (heights[k - w - 1] + heights[k - w + 1] + heights[k + w - 1] + heights[k + w + 1])) / 6f;
                    var next = heights[k] + (avg - heights[k]) * (0.64f * wt);

                    if (wt >= 0.30f)
                    {
                        var minN = MathF.Min(MathF.Min(heights[k - 1], heights[k + 1]), MathF.Min(heights[k - w], heights[k + w]));
                        var maxN = MathF.Max(MathF.Max(heights[k - 1], heights[k + 1]), MathF.Max(heights[k - w], heights[k + w]));
                        var lo = maxN - maxCellStep;
                        var hi = minN + maxCellStep;
                        next = lo <= hi ? Math.Clamp(next, lo, hi) : 0.5f * (minN + maxN);
                    }
                    tmp[a] = next;
                }
                for (var a = 0; a < active.Count; a++) heights[active[a]] = tmp[a];
            }
        }

        public static float Sample(float[] heights, int w, int h, float cell, float ox, float oz, float wx, float wz)
        {
            if (heights == null || heights.Length < w * h || w < 2 || h < 2) return 0f;
            var fx = Math.Clamp((wx - ox) / cell - 0.5f, 0f, w - 1.001f);
            var fz = Math.Clamp((wz - oz) / cell - 0.5f, 0f, h - 1.001f);
            var ix = (int)fx; var iz = (int)fz;
            var tx = fx - ix; var tz = fz - iz;
            var r0 = iz * w; var r1 = (iz + 1) * w;
            var a = heights[r0 + ix]; var b = heights[r0 + ix + 1];
            var c = heights[r1 + ix]; var d = heights[r1 + ix + 1];
            return (a * (1f - tx) + b * tx) * (1f - tz) + (c * (1f - tx) + d * tx) * tz;
        }

        private static float Hypot(float a, float b) => MathF.Sqrt(a * a + b * b);

        private static void StampRoadCorridors(
            JsonElement root, float[] roadWeight, float[] urbanWeight, int w, int h, float cell, float ox, float oz)
        {
            if (!root.TryGetProperty("roads", out var roads) || roads.ValueKind != JsonValueKind.Array) return;
            foreach (var rd in roads.EnumerateArray())
            {
                if (!rd.TryGetProperty("points", out var pts) || pts.ValueKind != JsonValueKind.Array) continue;
                var len = pts.GetArrayLength();
                if (len < 2) continue;
                var rw = rd.TryGetProperty("widthMeters", out var wEl) && wEl.ValueKind == JsonValueKind.Number
                    ? (float)wEl.GetDouble() : 7.5f;
                var coreR = MathF.Max(16f, rw * 0.5f + 13.5f);
                var outerR = coreR + 30f;

                float px = 0, pz = 0; bool hasPrev = false;
                for (var i = 0; i < len; i++)
                {
                    var p = pts[i];
                    if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() < 3) continue;
                    var x = p[0].GetSingle(); var z = p[2].GetSingle();
                    if (!hasPrev)
                    {
                        StampDiskDual(roadWeight, urbanWeight, w, h, cell, ox, oz, x, z, coreR, outerR);
                        px = x; pz = z; hasPrev = true; continue;
                    }
                    var dist = Hypot(x - px, z - pz);
                    var steps = Math.Max(1, (int)MathF.Ceiling(dist / (cell * 0.65f)));
                    for (var s = 1; s <= steps; s++)
                    {
                        var t = (float)s / steps;
                        StampDiskDual(roadWeight, urbanWeight, w, h, cell, ox, oz, px + (x - px) * t, pz + (z - pz) * t, coreR, outerR);
                    }
                    px = x; pz = z;
                }
            }
        }

        private static void StampBuildingPads(
            JsonElement root, float[] weight, int w, int h, float cell, float ox, float oz)
        {
            if (!root.TryGetProperty("buildings", out var bldgs) || bldgs.ValueKind != JsonValueKind.Array) return;
            foreach (var b in bldgs.EnumerateArray())
            {
                if (!b.TryGetProperty("rect", out var r) || r.ValueKind != JsonValueKind.Array || r.GetArrayLength() < 4) continue;
                var rx = r[0].GetSingle(); var rz = r[1].GetSingle();
                var rw = r[2].GetSingle(); var rd = r[3].GetSingle();
                if (rw <= 0.1f || rd <= 0.1f) continue;
                var coreR = MathF.Max(rw, rd) * 0.55f + 10f;
                StampDisk(weight, w, h, cell, ox, oz, rx + rw * 0.5f, rz + rd * 0.5f, coreR, coreR + 22f);
            }
        }

        private static void TerraceBuildings(
            JsonElement root, float[] heights, float[] roadWeight, int w, int h, float cell, float ox, float oz)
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
                var innerR = MathF.Max(rw, rd) * 0.55f + 2.5f;
                var outerR = innerR + 9.0f;

                var gx0 = Math.Max(1, (int)MathF.Floor((cx - outerR - ox) / cell));
                var gx1 = Math.Min(w - 2, (int)MathF.Ceiling((cx + outerR - ox) / cell));
                var gz0 = Math.Max(1, (int)MathF.Floor((cz - outerR - oz) / cell));
                var gz1 = Math.Min(h - 2, (int)MathF.Ceiling((cz + outerR - oz) / cell));
                for (var gz = gz0; gz <= gz1; gz++)
                {
                    var wz = oz + (gz + 0.5f) * cell;
                    for (var gx = gx0; gx <= gx1; gx++)
                    {
                        var wx = ox + (gx + 0.5f) * cell;
                        var d = Hypot(wx - cx, wz - cz);
                        if (d >= outerR) continue;
                        var k = gz * w + gx;
                        var roadGuard = 1f - roadWeight[k] * 0.90f;
                        if (roadGuard <= 0.05f) continue;
                        var blend = (d <= innerR ? 0.65f : 0.65f * 0.5f * (1f + MathF.Cos(MathF.PI * (d - innerR) / (outerR - innerR)))) * roadGuard;
                        heights[k] += (padY - heights[k]) * blend;
                    }
                }
            }
        }

        private static void StampDiskDual(
            float[] roadWeight, float[] urbanWeight, int w, int h, float cell, float ox, float oz, float cx, float cz, float coreR, float outerR)
        {
            var gx0 = Math.Max(1, (int)MathF.Floor((cx - outerR - ox) / cell));
            var gx1 = Math.Min(w - 2, (int)MathF.Ceiling((cx + outerR - ox) / cell));
            var gz0 = Math.Max(1, (int)MathF.Floor((cz - outerR - oz) / cell));
            var gz1 = Math.Min(h - 2, (int)MathF.Ceiling((cz + outerR - oz) / cell));
            var span = MathF.Max(1f, outerR - coreR);

            for (var gz = gz0; gz <= gz1; gz++)
            {
                var wz = oz + (gz + 0.5f) * cell;
                var dz = wz - cz;
                var row = gz * w;
                for (var gx = gx0; gx <= gx1; gx++)
                {
                    var wx = ox + (gx + 0.5f) * cell;
                    var d = Hypot(wx - cx, dz);
                    if (d >= outerR) continue;
                    var wt = d <= coreR ? 1f : 0.5f * (1f + MathF.Cos(MathF.PI * (d - coreR) / span));
                    var k = row + gx;
                    if (wt > roadWeight[k]) roadWeight[k] = wt;
                    if (wt > urbanWeight[k]) urbanWeight[k] = wt;
                }
            }
        }

        private static void StampDisk(
            float[] weight, int w, int h, float cell, float ox, float oz, float cx, float cz, float coreR, float outerR)
        {
            var gx0 = Math.Max(1, (int)MathF.Floor((cx - outerR - ox) / cell));
            var gx1 = Math.Min(w - 2, (int)MathF.Ceiling((cx + outerR - ox) / cell));
            var gz0 = Math.Max(1, (int)MathF.Floor((cz - outerR - oz) / cell));
            var gz1 = Math.Min(h - 2, (int)MathF.Ceiling((cz + outerR - oz) / cell));
            var span = MathF.Max(1f, outerR - coreR);

            for (var gz = gz0; gz <= gz1; gz++)
            {
                var wz = oz + (gz + 0.5f) * cell;
                var dz = wz - cz;
                var row = gz * w;
                for (var gx = gx0; gx <= gx1; gx++)
                {
                    var wx = ox + (gx + 0.5f) * cell;
                    var d = Hypot(wx - cx, dz);
                    if (d >= outerR) continue;
                    var wt = d <= coreR ? 1f : 0.5f * (1f + MathF.Cos(MathF.PI * (d - coreR) / span));
                    if (wt > weight[row + gx]) weight[row + gx] = wt;
                }
            }
        }
    }
}
