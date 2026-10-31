// MountedAccuracy tests: clamped speed ratio, linear gun/bow falloff and wrap-safe firing arcs.
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class MountedAccuracyTests
    {
        private readonly RidingSkillEffects _effects = RidingSkillEffects.ForLevel(1);

        [Test]
        public void SpeedRatio_ClampsToZeroAndOne()
        {
            Assert.That(MountedAccuracy.SpeedRatio(-4f, 10f), Is.EqualTo(0f));
            Assert.That(MountedAccuracy.SpeedRatio(0f, 10f), Is.EqualTo(0f));
            Assert.That(MountedAccuracy.SpeedRatio(5f, 10f), Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(MountedAccuracy.SpeedRatio(10f, 10f), Is.EqualTo(1f));
            Assert.That(MountedAccuracy.SpeedRatio(20f, 10f), Is.EqualTo(1f));
        }

        [Test]
        public void SpeedRatio_NonPositiveTopSpeed_IsZero()
        {
            Assert.That(MountedAccuracy.SpeedRatio(5f, 0f), Is.EqualTo(0f));
            Assert.That(MountedAccuracy.SpeedRatio(5f, -10f), Is.EqualTo(0f));
        }

        [Test]
        public void GunSpread_AtRest_IsOne()
        {
            Assert.That(MountedAccuracy.GunSpreadMultiplier(0f, in _effects), Is.EqualTo(1f));
        }

        [Test]
        public void GunSpread_AtGallop_UsesTheSkillValue()
        {
            Assert.That(
                MountedAccuracy.GunSpreadMultiplier(1f, in _effects),
                Is.EqualTo(_effects.GunSpreadMultiplierAtGallop).Within(1e-5f));
        }

        [Test]
        public void GunSpread_Midway_IsLinear()
        {
            var expected = (1f + _effects.GunSpreadMultiplierAtGallop) * 0.5f;

            Assert.That(
                MountedAccuracy.GunSpreadMultiplier(0.5f, in _effects),
                Is.EqualTo(expected).Within(1e-5f));
        }

        [Test]
        public void BowHit_AtRest_IsOne()
        {
            Assert.That(MountedAccuracy.BowHitMultiplier(0f, in _effects), Is.EqualTo(1f));
        }

        [Test]
        public void BowHit_AtGallop_UsesTheSkillValue()
        {
            Assert.That(
                MountedAccuracy.BowHitMultiplier(1f, in _effects),
                Is.EqualTo(_effects.BowHitMultiplierAtGallop).Within(1e-5f));
        }

        [Test]
        public void BowHit_Midway_IsLinear()
        {
            var expected = (1f + _effects.BowHitMultiplierAtGallop) * 0.5f;

            Assert.That(
                MountedAccuracy.BowHitMultiplier(0.5f, in _effects),
                Is.EqualTo(expected).Within(1e-5f));
        }

        [Test]
        public void Arc_ExactEdge_IsInside()
        {
            Assert.That(MountedAccuracy.IsWithinFiringArc(0f, 20f, 20f), Is.True);
            Assert.That(MountedAccuracy.IsWithinFiringArc(0f, -20f, 20f), Is.True);
        }

        [Test]
        public void Arc_JustOutsideTheEdge_IsOutside()
        {
            Assert.That(MountedAccuracy.IsWithinFiringArc(0f, 20.001f, 20f), Is.False);
            Assert.That(MountedAccuracy.IsWithinFiringArc(0f, -20.001f, 20f), Is.False);
        }

        [Test]
        public void Arc_HandlesWrapAcrossZero()
        {
            Assert.That(MountedAccuracy.IsWithinFiringArc(350f, 10f, 20f), Is.True);
            Assert.That(MountedAccuracy.IsWithinFiringArc(10f, 350f, 20f), Is.True);
        }

        [Test]
        public void Arc_JustOutsideTheWrappedEdge_IsOutside()
        {
            Assert.That(MountedAccuracy.IsWithinFiringArc(349.9f, 10f, 20f), Is.False);
            Assert.That(MountedAccuracy.IsWithinFiringArc(10.1f, 350f, 20f), Is.False);
        }

        [Test]
        public void Arc_OppositeAim_IsInsideAHalfTurnArc()
        {
            Assert.That(MountedAccuracy.IsWithinFiringArc(0f, 180f, 180f), Is.True);
            Assert.That(MountedAccuracy.IsWithinFiringArc(0f, 180f, 179f), Is.False);
        }

        [Test]
        public void Arc_NegativeHalfArc_IsNeverInside()
        {
            Assert.That(MountedAccuracy.IsWithinFiringArc(0f, 0f, -1f), Is.False);
        }
    }
}
