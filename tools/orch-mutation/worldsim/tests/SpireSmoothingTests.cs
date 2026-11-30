using System;
using System.Text.Json;
using NUnit.Framework;
using ZomberaOrchHub.WorldSim;

namespace OrchMutation.WorldSim.Tests
{
    [TestFixture]
    public sealed class SpireSmoothingTests
    {
        private static JsonElement ParseJson(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }

        [Test]
        public void ComputeHaloBlendWeight_ExactCosineValues()
        {
            Assert.That(TerrainRoadLotGrader.MutationComputeHaloBlendWeight(0), Is.EqualTo(1.0f).Within(1e-5f));
            Assert.That(TerrainRoadLotGrader.MutationComputeHaloBlendWeight(2), Is.EqualTo(1.0f).Within(1e-5f));
            Assert.That(TerrainRoadLotGrader.MutationComputeHaloBlendWeight(3), Is.EqualTo(0.5f * (1f + MathF.Cos(MathF.PI * 0.2f))).Within(1e-4f));
            Assert.That(TerrainRoadLotGrader.MutationComputeHaloBlendWeight(4), Is.EqualTo(0.5f * (1f + MathF.Cos(MathF.PI * 0.4f))).Within(1e-4f));
            Assert.That(TerrainRoadLotGrader.MutationComputeHaloBlendWeight(6), Is.EqualTo(0.5f * (1f + MathF.Cos(MathF.PI * 0.8f))).Within(1e-4f));
            Assert.That(TerrainRoadLotGrader.MutationComputeHaloBlendWeight(7), Is.EqualTo(0f).Within(1e-5f));
        }

        [Test]
        public void BuildLockedRoadAndPadMask_ExactDiskRadiusOriginAndBorderClamp()
        {
            const int w = 16, h = 16;
            const float cell = 2f, ox = 10f, oz = 20f;
            var roadW = new float[w * h];
            roadW[3 * w + 3] = 0.449f;
            roadW[3 * w + 4] = 0.45f;

            // Asymmetric rect rw=8, rd=2 -> center=(ox+14, oz+11)=(24,31), rad = 8*0.55 + 3.0 = 7.4m
            // Also rect near corner (ox, oz) tests border clamp gx0>=1, gz0>=1; degenerate rw=0.1 & rd=0.1 skipped!
            var root = ParseJson(@"{""buildings"":[{""rect"":[20,30,8,2]},{""rect"":[10,20,0.1,4]},{""rect"":[10,20,4,0.1]},{""rect"":[38,48,6,6]},{""rect"":[1,2]}]}");
            var locked = TerrainRoadLotGrader.MutationBuildLockedRoadAndPadMask(root, roadW, w, h, cell, ox, oz);

            Assert.That(locked[3 * w + 3], Is.False);
            Assert.That(locked[3 * w + 4], Is.True);
            // Cell (7,5) center = (10+15, 20+11)=(25,31), dist=1.0 <= 7.4 -> locked!
            Assert.That(locked[5 * w + 7], Is.True);
            // Cell (10,5) center = (31,31), dist=7.0 <= 7.4 -> locked; cell (11,5) center=(33,31), dist=9.0 > 7.4 -> unlocked!
            Assert.That(locked[5 * w + 10], Is.True);
            Assert.That(locked[5 * w + 11], Is.False);
            // Border cells (x=0, x=w-1, z=0, z=h-1) stay unlocked even for corner building (38,48,6,6)!
            Assert.That(locked[0], Is.False);
            Assert.That(locked[(h - 1) * w + (w - 1)], Is.False);
            Assert.That(locked[(h - 2) * w + (w - 2)], Is.True);

            var noBldgs = ParseJson("{}");
            var lockedNoB = TerrainRoadLotGrader.MutationBuildLockedRoadAndPadMask(noBldgs, roadW, w, h, cell, ox, oz);
            Assert.That(lockedNoB[3 * w + 4], Is.True);
            Assert.That(lockedNoB[5 * w + 7], Is.False);
        }

        [Test]
        public void BuildGradedHaloDistance_BorderClampsAll4EdgesAndExactThresholds()
        {
            const int w = 18, h = 18;
            var raw = new float[w * h];
            var cur = new float[w * h];
            var urban = new float[w * h];

            // Seed near (1,1) and (w-2, h-2) to exercise all 4 border rejects in TryEnqueueHalo!
            urban[1 * w + 1] = 0.02f;
            cur[1 * w + 1] = -0.25f; // negative delta > 0.20
            urban[(h - 2) * w + (w - 2)] = 0.5f;
            cur[(h - 2) * w + (w - 2)] = 0.5f;

            // Threshold non-seeds at (9,9): urban=0.01 (not >0.01), and (9,11): diff=0.20 (not >0.20)
            urban[9 * w + 9] = 0.01f; cur[9 * w + 9] = 5f;
            urban[11 * w + 9] = 0.5f; cur[11 * w + 9] = 0.20f;

            var dist = TerrainRoadLotGrader.MutationBuildGradedHaloDistance(cur, raw, urban, w, h);
            Assert.That(dist[1 * w + 1], Is.EqualTo(0));
            Assert.That(dist[1 * w + 0], Is.EqualTo(-1)); // x == 0 rejected
            Assert.That(dist[0 * w + 1], Is.EqualTo(-1)); // z == 0 rejected
            Assert.That(dist[(h - 2) * w + (w - 1)], Is.EqualTo(-1)); // x == w-1 rejected
            Assert.That(dist[(h - 1) * w + (w - 2)], Is.EqualTo(-1)); // z == h-1 rejected
            Assert.That(dist[1 * w + 7], Is.EqualTo(6));
            Assert.That(dist[1 * w + 8], Is.EqualTo(-1)); // > 6
            Assert.That(dist[9 * w + 9], Is.EqualTo(-1));
            Assert.That(dist[11 * w + 9], Is.EqualTo(-1));
        }

        [Test]
        public void EvaluateSmoothHaloCell_Exact8NeighborWeightsBoostBranchesAndSteepClamp()
        {
            const int w = 5;
            var halo = new sbyte[w * w];
            var h = new float[w * w];
            var k = 2 * w + 2;

            // Distinct cardinal & diagonal neighbors to kill EVERY neighbor index & 0.5/6.0 weight mutation!
            Array.Fill(h, 10f);
            h[k - 1] = 9.8f;      // hL
            h[k + 1] = 10.2f;     // hR
            h[k - w] = 9.9f;      // hD
            h[k + w] = 10.3f;     // hU
            h[k - w - 1] = 9.4f;
            h[k - w + 1] = 10.6f;
            h[k + w - 1] = 9.2f;
            h[k + w + 1] = 11.6f;
            var avg8 = (9.8f + 10.2f + 9.9f + 10.3f + 0.5f * (9.4f + 10.6f + 9.2f + 11.6f)) / 6f;

            // 1. Calm (|lap| <= 0.28) -> unchanged
            h[k] = avg8 + 0.20f;
            halo[k] = 1;
            Assert.That(TerrainRoadLotGrader.MutationEvaluateSmoothHaloCell(h, halo, k, 0.5f, w, 1.5f), Is.EqualTo(h[k]).Within(1e-5f));

            // 2. Mild curvature (0.28 < |lap| <= 0.65) at hd=2 -> cur + (avg8-cur)*0.14; at hd=3 -> unchanged!
            h[k] = avg8 + 0.40f;
            halo[k] = 2;
            Assert.That(TerrainRoadLotGrader.MutationEvaluateSmoothHaloCell(h, halo, k, 0.5f, w, 1.5f),
                Is.EqualTo(h[k] + (avg8 - h[k]) * 0.14f).Within(1e-4f));
            halo[k] = 3;
            Assert.That(TerrainRoadLotGrader.MutationEvaluateSmoothHaloCell(h, halo, k, 0.5f, w, 1.5f),
                Is.EqualTo(h[k]).Within(1e-5f));

            // 3. Sharp non-steep (0.65 < lap <= 1.25) at hd=5 -> effW = baseW (0.30)
            h[k] = avg8 + 0.90f;
            halo[k] = 5;
            Assert.That(TerrainRoadLotGrader.MutationEvaluateSmoothHaloCell(h, halo, k, 0.30f, w, 2.0f),
                Is.EqualTo(h[k] + (avg8 - h[k]) * (0.58f * 0.30f)).Within(1e-4f));

            // 4. High spire (lap > 1.25) at hd=5, not steep -> effW boosted to Max(0.30, 0.85) = 0.85!
            h[k] = avg8 + 1.50f;
            Assert.That(TerrainRoadLotGrader.MutationEvaluateSmoothHaloCell(h, halo, k, 0.30f, w, 3.0f),
                Is.EqualTo(h[k] + (avg8 - h[k]) * (0.58f * 0.85f)).Within(1e-4f));

            // 5. Steep at hd=3 -> boosted 0.85 vs hd=4 -> stays baseW=0.30, with normal lo<=hi clamp
            h[k] = avg8 + 0.90f; // maxDiff = h[k] - 9.8 > 0.60
            halo[k] = 3;
            var steep3 = TerrainRoadLotGrader.MutationEvaluateSmoothHaloCell(h, halo, k, 0.30f, w, 0.60f);
            halo[k] = 4;
            var steep4 = TerrainRoadLotGrader.MutationEvaluateSmoothHaloCell(h, halo, k, 0.30f, w, 0.60f);
            Assert.That(steep3, Is.LessThan(steep4 - 0.25f));

            // 6. Saddle (lo > hi) -> midpoint 0.5*(minN+maxN)
            Array.Fill(h, 10f);
            h[k - 1] = 6f; h[k + 1] = 14f; h[k] = 10.1f; halo[k] = 2;
            Assert.That(TerrainRoadLotGrader.MutationEvaluateSmoothHaloCell(h, halo, k, 1.0f, w, 0.5f), Is.EqualTo(10.0f).Within(0.05f));
        }

        [Test]
        public void SmoothGradedBoundaryAndSpires_ErasesSpireLocksRoadPadWildernessAndHandlesEmptyActive()
        {
            const int w = 24, h = 24;
            const float cell = 2f;
            var raw = new float[w * h];
            var cur = new float[w * h];
            var roadW = new float[w * h];
            var urbanW = new float[w * h];
            Array.Fill(raw, 10f);
            Array.Fill(cur, 10f);

            // Empty active early exit (nothing graded)
            TerrainRoadLotGrader.MutationSmoothGradedBoundaryAndSpires(ParseJson("{}"), cur, raw, roadW, urbanW, w, h, cell, 0f, 0f);
            Assert.That(cur[10 * w + 10], Is.EqualTo(10f));

            for (var z = 8; z <= 12; z++)
            {
                roadW[z * w + 8] = 1.0f;
                cur[z * w + 8] = 11.5f;
                urbanW[z * w + 8] = 1.0f;
                urbanW[z * w + 10] = 0.8f;
            }
            var spireIdx = 10 * w + 10; cur[spireIdx] = 15.0f;
            var padIdx = 10 * w + 6; cur[padIdx] = 12.2f;
            var wildIdx = 22 * w + 22; cur[wildIdx] = 19.0f; raw[wildIdx] = 19.0f;

            var root = ParseJson(@"{""buildings"":[{""rect"":[10,18,4,4]}]}");
            TerrainRoadLotGrader.MutationSmoothGradedBoundaryAndSpires(root, cur, raw, roadW, urbanW, w, h, cell, 0f, 0f);

            Assert.That(cur[spireIdx], Is.LessThan(11.6f));
            Assert.That(cur[10 * w + 8], Is.EqualTo(11.5f).Within(1e-5f));
            Assert.That(cur[padIdx], Is.EqualTo(12.2f).Within(1e-5f));
            Assert.That(cur[wildIdx], Is.EqualTo(19.0f).Within(1e-5f));
        }
    }
}
