// Protect -> clamp vs BASELINE -> slope relaxation -> 1 mm quantise.
using System;
using NUnit.Framework;
using Zombera.Landscaping;

namespace Zombera.Tests.Landscaping
{
    public sealed class ConstraintTests
    {
        [Test]
        public void ProtectedSample_CommitsZero()
        {
            var baseline = new HeightPatch(0, 0, 9, 9);
            var current = new HeightPatch(0, 0, 9, 9);
            var proposed = new float[81];
            var weights = new float[81];
            for (int i = 0; i < proposed.Length; i++)
            {
                proposed[i] = 1f;
                weights[i] = 1f;
            }

            var mask = new ProtectionMask(0, 0, 9, 9);
            mask.StampAll();
            var committed = new float[81];
            ConstraintPipeline.Apply(baseline, current, proposed, weights, mask,
                                     ConstraintLimits.Default(), committed, out ConstraintStats stats);
            for (int i = 0; i < committed.Length; i++)
            {
                Assert.AreEqual(0f, committed[i], 0f);
            }

            Assert.Greater(stats.MaskedSamples, 0);
        }

        [Test]
        public void ClampIsAgainstBaseline_SoRepeatedOpsStopAtMaxDepth()
        {
            var baseline = new HeightPatch(0, 0, 3, 3);
            var current = new HeightPatch(0, 0, 3, 3);
            var proposed = new float[9];
            var weights = new float[9];
            var committed = new float[9];
            for (int i = 0; i < proposed.Length; i++)
            {
                proposed[i] = -1.5f;
                weights[i] = 1f;
            }

            var limits = new ConstraintLimits(2f, 2f);
            ConstraintPipeline.Apply(baseline, current, proposed, weights, null, limits, committed, out _);
            Assert.AreEqual(-1.5f, committed[0], 1e-6f);
            Add(current, committed);

            ConstraintPipeline.Apply(baseline, current, proposed, weights, null, limits, committed, out _);
            Assert.AreEqual(-0.5f, committed[0], 1e-6f);
            Add(current, committed);

            ConstraintPipeline.Apply(baseline, current, proposed, weights, null, limits, committed, out _);
            Assert.AreEqual(0f, committed[0], 0f);
            Add(current, committed);

            Assert.AreEqual(-2f, current.Metres[0], 1e-6f);
            Assert.AreEqual(-2000, Math.Round(current.Metres[0] * 1000.0), 0.0);
        }

        [Test]
        public void SlopeRelaxation_KeepsEveryFourNeighbourSlopeUnderFortyPointOneDegrees()
        {
            const int size = 9;
            var baseline = new HeightPatch(0, 0, size, size);
            var current = new HeightPatch(0, 0, size, size);
            var proposed = new float[size * size];
            var weights = new float[size * size];
            int centre = (size / 2) * size + size / 2;
            proposed[centre] = 3f;
            weights[centre] = 1f;
            var committed = new float[size * size];
            var limits = new ConstraintLimits(6f, 6f, 40f, 2);
            ConstraintPipeline.Apply(baseline, current, proposed, weights, null, limits, committed, out _);

            Assert.Less(committed[centre], 3f);
            Assert.Greater(committed[centre], 1f);

            double maxSlope = 0.0;
            for (int z = 0; z < size; z++)
            {
                for (int x = 0; x < size; x++)
                {
                    int i = z * size + x;
                    double h = baseline.Metres[i] + committed[i];
                    if (x + 1 < size)
                    {
                        maxSlope = Math.Max(maxSlope, SlopeDegrees(h, baseline.Metres[i + 1] + committed[i + 1]));
                    }

                    if (z + 1 < size)
                    {
                        maxSlope = Math.Max(maxSlope, SlopeDegrees(h, baseline.Metres[i + size] + committed[i + size]));
                    }
                }
            }

            Assert.LessOrEqual(maxSlope, 40.1);
        }

        [Test]
        public void CommittedDelta_IsAlwaysAnExactMillimetreMultiple()
        {
            var baseline = new HeightPatch(0, 0, 7, 7);
            var current = new HeightPatch(0, 0, 7, 7);
            var proposed = new float[49];
            var weights = new float[49];
            for (int i = 0; i < proposed.Length; i++)
            {
                proposed[i] = 0.3337f * ((i % 5) - 2);
                weights[i] = 1f;
            }

            var committed = new float[49];
            ConstraintPipeline.Apply(baseline, current, proposed, weights, null,
                                     ConstraintLimits.Default(), committed, out _);
            for (int i = 0; i < committed.Length; i++)
            {
                double millimetres = committed[i] * 1000.0;
                Assert.AreEqual(Math.Round(millimetres), millimetres, 0.01, "sample " + i);
            }
        }

        private static void Add(HeightPatch patch, float[] delta)
        {
            for (int i = 0; i < delta.Length; i++)
            {
                patch.Metres[i] += delta[i];
            }
        }

        private static double SlopeDegrees(double a, double b)
        {
            double gradient = Math.Abs(a - b) / LandscapeConstants.SamplePitch;
            return Math.Atan(gradient) * 180.0 / Math.PI;
        }
    }
}
