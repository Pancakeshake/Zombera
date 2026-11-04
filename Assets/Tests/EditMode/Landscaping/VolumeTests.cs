// Lattice-exact cut/fill: 3.814697265625 m2 per sample.
using NUnit.Framework;
using Zombera.Landscaping;

namespace Zombera.Tests.Landscaping
{
    public sealed class VolumeTests
    {
        [Test]
        public void TenByTenPatchLoweredOneMetre_IsAllCut()
        {
            var delta = new float[100];
            for (int i = 0; i < delta.Length; i++)
            {
                delta[i] = -1f;
            }

            VolumeResult result = VolumeMeter.Measure(delta);
            Assert.AreEqual(100f * LandscapeConstants.SampleArea, result.CutM3, 1e-3f);
            Assert.AreEqual(0f, result.FillM3, 0f);
            Assert.AreEqual(result.CutM3, result.MovedM3, 1e-4f);
        }

        [Test]
        public void FlattenSymmetricSlope_HasCutApproximatelyEqualToFill()
        {
            const int size = 33;
            var patch = new HeightPatch(0, 0, size, size);
            float centre = WorldSampleGrid.MetresFromSample(16);
            for (int z = 0; z < size; z++)
            {
                for (int x = 0; x < size; x++)
                {
                    patch.Metres[z * size + x] = 0.25f * (WorldSampleGrid.MetresFromSample(x) - centre);
                }
            }

            var weights = new float[size * size];
            var delta = new float[size * size];
            for (int i = 0; i < weights.Length; i++)
            {
                weights[i] = 1f;
            }

            Ops.ComputeDelta(LandscapeOp.Flatten, OpParams.Flatten(0f), patch, weights, delta);
            VolumeResult result = VolumeMeter.Measure(delta);
            Assert.Greater(result.CutM3, 0f);
            Assert.Greater(result.FillM3, 0f);
            float error = System.Math.Abs(result.CutM3 - result.FillM3) / result.CutM3;
            Assert.Less(error, 0.02f);
        }
    }
}
