using System;
using NUnit.Framework;
using Zombera.Farming;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class FarmRulesMutationTests
    {
        private static CropDef Crop(int days)
        {
            return new CropDef("corn", "Sweet corn", "corn-seed", "corn-cob", days, 3, 1);
        }

        [Test]
        public void CropDefinition_ReplacesMissingTextWithEmptyStrings()
        {
            var crop = new CropDef(null, null, null, null, 2, 3, 1);

            Assert.That(crop.Id, Is.EqualTo(string.Empty));
            Assert.That(crop.DisplayName, Is.EqualTo(string.Empty));
            Assert.That(crop.SeedItemId, Is.EqualTo(string.Empty));
            Assert.That(crop.CropItemId, Is.EqualTo(string.Empty));
        }

        [Test]
        public void CropDefinition_KeepsTheDisplayName()
        {
            Assert.That(Crop(2).DisplayName, Is.EqualTo("Sweet corn"));
        }

        [Test]
        public void MissingCrop_HasNoStageProgressOrYield()
        {
            Assert.That(FarmRules.StageFor(12d, null), Is.EqualTo(CropStage.Empty));
            Assert.That(FarmRules.GrowthFraction(12d, null), Is.Zero);
            Assert.That(FarmRules.YieldFor(null, 5), Is.Zero);
        }

        [TestCase(0)]
        [TestCase(-1)]
        public void NonpositiveGrowthDuration_HasNoStageOrProgress(int days)
        {
            var crop = Crop(days);

            Assert.That(FarmRules.StageFor(12d, crop), Is.EqualTo(CropStage.Empty));
            Assert.That(FarmRules.GrowthFraction(12d, crop), Is.Zero);
        }

        [TestCase(-12d, 0d)]
        [TestCase(12d, 0.25d)]
        [TestCase(72d, 1d)]
        public void GrowthFraction_ClampsProgressForATwoDayCrop(double hours, double expected)
        {
            Assert.That(FarmRules.GrowthFraction(hours, Crop(2)), Is.EqualTo(expected));
        }

        [Test]
        public void GrowthFraction_PreservesSignedZeroAtTheLowerBoundary()
        {
            double negativeZero = BitConverter.Int64BitsToDouble(long.MinValue);
            double fraction = FarmRules.GrowthFraction(negativeZero, Crop(2));

            Assert.That(BitConverter.DoubleToInt64Bits(fraction), Is.EqualTo(long.MinValue));
        }
    }
}
