// RidingSkillEffects tests: clamp at the curve ends and interpolate every value on the shared curve.
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class RidingSkillEffectsTests
    {
        [Test]
        public void LevelOne_IsTheUntrainedEndOfEveryCurve()
        {
            var effects = RidingSkillEffects.ForLevel(1);

            Assert.That(effects.GallopTopSpeed, Is.EqualTo(10.5f).Within(1e-5f));
            Assert.That(effects.StaminaDrainMultiplier, Is.EqualTo(1f).Within(1e-5f));
            Assert.That(effects.GallopTurnRateDegrees, Is.EqualTo(70f).Within(1e-5f));
            Assert.That(effects.MountSeconds, Is.EqualTo(1.2f).Within(1e-5f));
            Assert.That(effects.ThrownChanceAtGallop, Is.EqualTo(0.40f).Within(1e-5f));
            Assert.That(effects.GunSpreadMultiplierAtGallop, Is.EqualTo(3.2f).Within(1e-5f));
            Assert.That(effects.BowHitMultiplierAtGallop, Is.EqualTo(0.55f).Within(1e-5f));
            Assert.That(effects.LanceDamageMultiplier, Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void GallopSpeedScale_ScalesOnlyTheGallopTopSpeed()
        {
            var effects = RidingSkillEffects.ForLevel(100).WithGallopSpeedScale(0.85f);

            Assert.That(effects.GallopTopSpeed, Is.EqualTo(13.5f * 0.85f).Within(1e-4f));
            Assert.That(effects.GallopTurnRateDegrees, Is.EqualTo(120f).Within(1e-5f));
            Assert.That(effects.MountSeconds, Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(effects.LanceDamageMultiplier, Is.EqualTo(1.25f).Within(1e-5f));
        }

        [Test]
        public void LevelOneHundred_IsTheMasteredEndOfEveryCurve()
        {
            var effects = RidingSkillEffects.ForLevel(100);

            Assert.That(effects.GallopTopSpeed, Is.EqualTo(13.5f).Within(1e-5f));
            Assert.That(effects.StaminaDrainMultiplier, Is.EqualTo(0.6f).Within(1e-5f));
            Assert.That(effects.GallopTurnRateDegrees, Is.EqualTo(120f).Within(1e-5f));
            Assert.That(effects.MountSeconds, Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(effects.ThrownChanceAtGallop, Is.EqualTo(0.05f).Within(1e-5f));
            Assert.That(effects.GunSpreadMultiplierAtGallop, Is.EqualTo(1.6f).Within(1e-5f));
            Assert.That(effects.BowHitMultiplierAtGallop, Is.EqualTo(0.90f).Within(1e-5f));
            Assert.That(effects.LanceDamageMultiplier, Is.EqualTo(1.25f).Within(1e-5f));
        }

        [Test]
        public void LevelFifty_UsesTheSharedEasedCurveForEveryValue()
        {
            var eased = SkillProgressionCurve.Eased(50);
            var effects = RidingSkillEffects.ForLevel(50);

            Assert.That(effects.GallopTopSpeed, Is.EqualTo(Lerp(10.5f, 13.5f, eased)).Within(1e-5f));
            Assert.That(effects.StaminaDrainMultiplier, Is.EqualTo(Lerp(1f, 0.6f, eased)).Within(1e-5f));
            Assert.That(effects.GallopTurnRateDegrees, Is.EqualTo(Lerp(70f, 120f, eased)).Within(1e-5f));
            Assert.That(effects.MountSeconds, Is.EqualTo(Lerp(1.2f, 0.5f, eased)).Within(1e-5f));
            Assert.That(effects.ThrownChanceAtGallop, Is.EqualTo(Lerp(0.40f, 0.05f, eased)).Within(1e-5f));
            Assert.That(effects.GunSpreadMultiplierAtGallop, Is.EqualTo(Lerp(3.2f, 1.6f, eased)).Within(1e-5f));
            Assert.That(effects.BowHitMultiplierAtGallop, Is.EqualTo(Lerp(0.55f, 0.90f, eased)).Within(1e-5f));
            Assert.That(effects.LanceDamageMultiplier, Is.EqualTo(Lerp(1f, 1.25f, eased)).Within(1e-5f));
        }

        [Test]
        public void BelowLevelOne_ClampsToTheUntrainedEnd()
        {
            var lowest = RidingSkillEffects.ForLevel(1);
            var clamped = RidingSkillEffects.ForLevel(0);

            Assert.That(clamped.GallopTopSpeed, Is.EqualTo(lowest.GallopTopSpeed));
            Assert.That(clamped.ThrownChanceAtGallop, Is.EqualTo(lowest.ThrownChanceAtGallop));
        }

        [Test]
        public void AboveLevelOneHundred_ClampsToTheMasteredEnd()
        {
            var highest = RidingSkillEffects.ForLevel(100);
            var clamped = RidingSkillEffects.ForLevel(250);

            Assert.That(clamped.GallopTopSpeed, Is.EqualTo(highest.GallopTopSpeed));
            Assert.That(clamped.LanceDamageMultiplier, Is.EqualTo(highest.LanceDamageMultiplier));
        }

        private static float Lerp(float from, float to, float t)
        {
            return from + ((to - from) * t);
        }
    }
}
