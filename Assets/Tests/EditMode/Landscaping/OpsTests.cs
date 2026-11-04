// Raise/lower sign, flatten-to-auto-mean, and smooth variance/slope behaviour.
using System;
using NUnit.Framework;
using Zombera.Landscaping;

namespace Zombera.Tests.Landscaping
{
    public sealed class OpsTests
    {
        [Test]
        public void RaiseAndLower_HaveOppositeSigns()
        {
            var patch = new HeightPatch(0, 0, 9, 9);
            var weights = new float[81];
            var delta = new float[81];
            for (int i = 0; i < weights.Length; i++)
            {
                weights[i] = 1f;
            }

            Ops.ComputeDelta(LandscapeOp.Raise, OpParams.Raise(1.5f), patch, weights, delta);
            Assert.AreEqual(1.5f, delta[40], 1e-6f);

            Ops.ComputeDelta(LandscapeOp.Lower, OpParams.Lower(1.5f), patch, weights, delta);
            Assert.AreEqual(-1.5f, delta[40], 1e-6f);
        }

        [Test]
        public void FlattenAuto_LeavesTheCoreFlatAtTheAutoMean()
        {
            const int size = 33;
            var patch = new HeightPatch(0, 0, size, size);
            for (int z = 0; z < size; z++)
            {
                for (int x = 0; x < size; x++)
                {
                    patch.Metres[z * size + x] = 0.25f * WorldSampleGrid.MetresFromSample(x);
                }
            }

            var brush = BrushShape.Circle(WorldSampleGrid.MetresFromSample(16),
                                          WorldSampleGrid.MetresFromSample(16), 20f, 4f);
            var weights = new float[size * size];
            brush.FillWeights(patch, weights);

            // Independent core mean, so the expectation is not just the production helper.
            double coreSum = 0.0;
            int expectedCoreCount = 0;
            for (int i = 0; i < weights.Length; i++)
            {
                if (weights[i] >= 0.999f)
                {
                    coreSum += patch.Metres[i];
                    expectedCoreCount++;
                }
            }

            float expected = (float)(coreSum / expectedCoreCount);
            var delta = new float[size * size];
            Ops.ComputeDelta(LandscapeOp.Flatten, OpParams.FlattenAuto(), patch, weights, delta);
            for (int i = 0; i < delta.Length; i++)
            {
                patch.Metres[i] += delta[i];
            }

            int coreCount = 0;
            for (int i = 0; i < weights.Length; i++)
            {
                if (weights[i] >= Ops.CoreWeightThreshold)
                {
                    coreCount++;
                    Assert.AreEqual(expected, patch.Metres[i], 0.001f);
                }
            }

            Assert.Greater(coreCount, 20);
        }

        [Test]
        public void Smooth_ReducesVarianceAndNeverIncreasesMaxSlope()
        {
            const int size = 41;
            var patch = new HeightPatch(0, 0, size, size);
            for (int z = 0; z < size; z++)
            {
                float wz = WorldSampleGrid.MetresFromSample(z);
                for (int x = 0; x < size; x++)
                {
                    float wx = WorldSampleGrid.MetresFromSample(x);
                    double wave = Math.Sin(wx * 0.7) * Math.Cos(wz * 0.5) * 3.0;
                    double jitter = ((x * 37 + z * 17) % 11) * 0.15;
                    patch.Metres[z * size + x] = (float)(wave + jitter);
                }
            }

            var weights = new float[size * size];
            for (int i = 0; i < weights.Length; i++)
            {
                weights[i] = 1f;
            }

            double varianceBefore = Variance(patch.Metres);
            double slopeBefore = MaxSlope(patch);
            var delta = new float[size * size];
            Ops.ComputeDelta(LandscapeOp.Smooth, OpParams.Smooth(1f), patch, weights, delta);
            for (int i = 0; i < delta.Length; i++)
            {
                patch.Metres[i] += delta[i];
            }

            Assert.Less(Variance(patch.Metres), varianceBefore * 0.9);
            Assert.LessOrEqual(MaxSlope(patch), slopeBefore + 1e-4);
        }

        private static double Variance(float[] values)
        {
            double sum = 0.0;
            for (int i = 0; i < values.Length; i++)
            {
                sum += values[i];
            }

            double mean = sum / values.Length;
            double variance = 0.0;
            for (int i = 0; i < values.Length; i++)
            {
                double d = values[i] - mean;
                variance += d * d;
            }

            return variance / values.Length;
        }

        private static double MaxSlope(HeightPatch patch)
        {
            int width = patch.Width;
            int height = patch.Height;
            double max = 0.0;
            for (int z = 0; z < height; z++)
            {
                for (int x = 0; x < width; x++)
                {
                    int i = z * width + x;
                    if (x + 1 < width)
                    {
                        max = Math.Max(max, Math.Abs(patch.Metres[i] - patch.Metres[i + 1]));
                    }

                    if (z + 1 < height)
                    {
                        max = Math.Max(max, Math.Abs(patch.Metres[i] - patch.Metres[i + width]));
                    }
                }
            }

            return max;
        }
    }
}
