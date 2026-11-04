// The needs master switch and the tap-versus-stored water choice, tested without Unity.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Needs;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class NeedsSwitchAndTapTests
    {
        [SetUp]
        public void SetUp()
        {
            NeedsSwitch.ResetForTests();
        }

        [TearDown]
        public void TearDown()
        {
            NeedsSwitch.ResetForTests();
        }

        [Test]
        public void NeedsLandOff()
        {
            Assert.That(NeedsSwitch.DefaultEnabled, Is.False);
            Assert.That(NeedsSwitch.Enabled, Is.False);
        }

        [Test]
        public void AdvanceIsGatedByTheSwitchAndPositiveHours()
        {
            Assert.That(NeedsSwitch.ShouldAdvance(1.0), Is.False);

            NeedsSwitch.Enabled = true;
            Assert.That(NeedsSwitch.ShouldAdvance(1.0), Is.True);
            Assert.That(NeedsSwitch.ShouldAdvance(0.0), Is.False);
            Assert.That(NeedsSwitch.ShouldAdvance(-1.0), Is.False);
        }

        [Test]
        public void ResetForTestsRestoresOff()
        {
            NeedsSwitch.Enabled = true;
            NeedsSwitch.ResetForTests();
            Assert.That(NeedsSwitch.Enabled, Is.False);
        }

        [Test]
        public void CleanStoredWaterWinsOverATap()
        {
            Assert.That(WaterDrinkRules.Choose(true, true, true), Is.EqualTo(WaterDrinkSource.StoredClean));
        }

        [Test]
        public void TapOutranksDirtyStoredWater()
        {
            Assert.That(WaterDrinkRules.Choose(false, true, true), Is.EqualTo(WaterDrinkSource.Tap));
        }

        [Test]
        public void DirtyWaterIsUsedWhenNoTapIsInReach()
        {
            Assert.That(WaterDrinkRules.Choose(false, true, false), Is.EqualTo(WaterDrinkSource.StoredDirty));
        }

        [Test]
        public void NothingIsDrunkWhenThereIsNoWater()
        {
            Assert.That(WaterDrinkRules.Choose(false, false, false), Is.EqualTo(WaterDrinkSource.None));
        }

        [Test]
        public void TapLitresReachFullAndCapAtTwo()
        {
            Assert.That(WaterDrinkRules.TapLitres(90f, 10f), Is.EqualTo(1f).Within(0.0001f));
            Assert.That(WaterDrinkRules.TapLitres(75f, 10f), Is.EqualTo(2f).Within(0.0001f));
            Assert.That(WaterDrinkRules.TapLitres(10f, 10f), Is.EqualTo(2f).Within(0.0001f));
            Assert.That(WaterDrinkRules.TapLitres(100f, 10f), Is.Zero);
        }

        [Test]
        public void TapLitresRejectInvalidTuning()
        {
            Assert.That(WaterDrinkRules.TapLitres(50f, 0f), Is.Zero);
            Assert.That(WaterDrinkRules.TapLitres(50f, -10f), Is.Zero);
            Assert.That(WaterDrinkRules.TapLitres(float.NaN, 10f), Is.Zero);
            Assert.That(WaterDrinkRules.TapLitres(50f, float.NaN), Is.Zero);
        }

        [Test]
        public void CleanStorageWaterBeatsDirtyBagWater()
        {
            var candidates = new List<FoodCandidate>
            {
                new FoodCandidate { ItemId = "dirty", WaterL = 1f, Dirty = true, InBag = true },
                new FoodCandidate { ItemId = "clean", WaterL = 0.5f, Dirty = false, InBag = false }
            };

            Assert.That(AutoEatRules.PickWater(candidates, 10f), Is.EqualTo(1));
        }

        [Test]
        public void BagWaterStillWinsWithinTheSameCleanClass()
        {
            var candidates = new List<FoodCandidate>
            {
                new FoodCandidate { ItemId = "clean_store", WaterL = 5f, InBag = false },
                new FoodCandidate { ItemId = "clean_bag", WaterL = 0.5f, InBag = true }
            };

            Assert.That(AutoEatRules.PickWater(candidates, 10f), Is.EqualTo(1));
        }
    }
}
