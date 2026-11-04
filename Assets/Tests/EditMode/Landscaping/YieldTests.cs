// Material rule and fractional-unit carry.
using NUnit.Framework;
using Zombera.Landscaping;

namespace Zombera.Tests.Landscaping
{
    public sealed class YieldTests
    {
        [Test]
        public void OneCubicMetreOfSoil_IsTenDirt()
        {
            var accumulator = new YieldAccumulator();
            accumulator.Add(1f, YieldModel.Resolve(SurfaceFamily.Soil, 0f, 100f));
            Assert.AreEqual(10, accumulator.DirtUnits);
            Assert.AreEqual(0, accumulator.StoneUnits);
            Assert.AreEqual(0, accumulator.ClayUnits);
        }

        [Test]
        public void ThreePartialAdds_CarryRemainderAndLoseNothing()
        {
            var accumulator = new YieldAccumulator();
            MaterialSplit split = YieldModel.Resolve(SurfaceFamily.Soil, 0f, 100f);
            for (int i = 0; i < 3; i++)
            {
                accumulator.Add(0.35f, split);
            }

            Assert.AreEqual(10, accumulator.DirtUnits);
        }

        [Test]
        public void DeepSoil_IsHalfStone()
        {
            MaterialSplit split = YieldModel.Resolve(SurfaceFamily.Soil, 2.5f, 100f);
            Assert.AreEqual(0.5f, split.StoneFraction, 1e-6f);
            Assert.AreEqual(MaterialKind.Dirt, split.SoftMaterial);

            var accumulator = new YieldAccumulator();
            accumulator.Add(1f, split);
            Assert.AreEqual(5, accumulator.DirtUnits);
            Assert.AreEqual(5, accumulator.StoneUnits);
        }

        [Test]
        public void NearWater_ClayReplacesDirt()
        {
            MaterialSplit split = YieldModel.Resolve(SurfaceFamily.Soil, 0f, 20f);
            Assert.AreEqual(MaterialKind.Clay, split.SoftMaterial);
            var accumulator = new YieldAccumulator();
            accumulator.Add(1f, split);
            Assert.AreEqual(10, accumulator.ClayUnits);
            Assert.AreEqual(0, accumulator.DirtUnits);
        }

        [Test]
        public void Raise_NeedsTenDirtUnitsPerCubicMetre()
        {
            Assert.AreEqual(600, YieldModel.RaiseDirtUnits(60f));
            Assert.AreEqual(10, YieldModel.RaiseDirtUnits(1f));
            Assert.AreEqual(0, YieldModel.RaiseDirtUnits(0f));
        }
    }
}
