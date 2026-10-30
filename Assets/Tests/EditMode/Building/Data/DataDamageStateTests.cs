// Damage-state bands at 66/33/0 and the §7.4 perception transmission values.
using System;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public class DataDamageStateTests
    {
        [TestCase(1f, DamageState.Intact)]
        [TestCase(2f, DamageState.Intact)]
        [TestCase(0.66f, DamageState.Intact)]
        [TestCase(0.6599f, DamageState.Damaged)]
        [TestCase(0.5f, DamageState.Damaged)]
        [TestCase(0.33f, DamageState.Damaged)]
        [TestCase(0.3299f, DamageState.Critical)]
        [TestCase(0.01f, DamageState.Critical)]
        [TestCase(0.001f, DamageState.Critical)]
        [TestCase(0f, DamageState.Broken)]
        [TestCase(-0.5f, DamageState.Broken)]
        public void Classify_BoundariesAtSixtySixAndThirtyThree(float fraction, DamageState expected)
        {
            Assert.That(DamageStateThresholds.Classify(fraction), Is.EqualTo(expected));
        }

        [Test]
        public void ThresholdConstants_AreThePlanValues()
        {
            DataTestAssert.Near(0.66f, DamageStateThresholds.IntactMinFraction);
            DataTestAssert.Near(0.33f, DamageStateThresholds.DamagedMinFraction);
            DataTestAssert.Near(0f, DamageStateThresholds.BrokenFraction);
        }

        [TestCase(300f, DamageState.Intact)]
        [TestCase(198f, DamageState.Intact)]
        [TestCase(197.9f, DamageState.Damaged)]
        [TestCase(100f, DamageState.Damaged)]
        [TestCase(50f, DamageState.Critical)]
        [TestCase(0f, DamageState.Broken)]
        public void ClassifyFromHp_DividesByMaxHp(float hp, DamageState expected)
        {
            Assert.That(DamageStateThresholds.ClassifyFromHp(hp, 300f), Is.EqualTo(expected));
        }

        [Test]
        public void ClassifyFromHp_NonPositiveMax_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => DamageStateThresholds.ClassifyFromHp(10f, 0f));
        }

        [TestCase(DamageState.Intact, 0f, 0f)]
        [TestCase(DamageState.Damaged, 0.35f, 0.35f)]
        [TestCase(DamageState.Critical, 0.7f, 0.6f)]
        [TestCase(DamageState.Broken, 1f, 1f)]
        public void Transmission_MatchesThePlanTable(DamageState state, float sight, float sound)
        {
            DataTestAssert.Near(sight, DamageStateThresholds.SightTransmission01(state));
            DataTestAssert.Near(sound, DamageStateThresholds.SoundTransmission01(state));
        }

        [Test]
        public void Transmission_BrokenIsOpen_IntactIsClosed()
        {
            Assert.That(DamageStateThresholds.Transmission(DamageState.Broken).IsOpen, Is.True);
            Assert.That(DamageStateThresholds.Transmission(DamageState.Critical).IsOpen, Is.False);
            Assert.That(DamageStateThresholds.Transmission(DamageState.Intact).IsOpen, Is.False);

            var boarded = OccluderProfile.BoardedWindow;
            DataTestAssert.Near(0f, boarded.SightTransmission01);
            DataTestAssert.Near(0.7f, boarded.SoundTransmission01);
        }

        [Test]
        public void Transmission_UnknownState_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => DamageStateThresholds.SightTransmission01((DamageState)99));
        }
    }
}
