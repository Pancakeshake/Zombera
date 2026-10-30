// Gun witness core: which WeaponHitEvent may become a witnessed Assault and which shot a GunDischarge.
using NUnit.Framework;
using Zombera.Perception;

namespace Zombera.Tests.Perception
{
    [TestFixture]
    public sealed class WeaponWitnessRulesTests
    {
        [Test]
        public void ReportsAFirstHitOnALivingUnit()
        {
            Assert.That(WeaponWitnessRules.ShouldReportHit(true, true, true, false), Is.True);
        }

        [Test]
        public void IgnoresAnEnvironmentHit()
        {
            Assert.That(WeaponWitnessRules.ShouldReportHit(false, true, true, false), Is.False);
        }

        [Test]
        public void IgnoresAShotFromOutsideThePlayersSide()
        {
            Assert.That(WeaponWitnessRules.ShouldReportHit(true, false, true, false), Is.False);
        }

        [Test]
        public void LeavesAKillingShotToTheDeathEvent()
        {
            Assert.That(WeaponWitnessRules.ShouldReportHit(true, true, false, false), Is.False);
        }

        [Test]
        public void SustainedFireFromOneShooterIsOneReportPerWindow()
        {
            Assert.That(WeaponWitnessRules.ShouldReportHit(true, true, true, true), Is.False);
            Assert.That(WeaponWitnessRules.HitReportWindowSeconds, Is.EqualTo(1f));
        }

        [Test]
        public void ConsidersAPlayerSideGunshotForDischarge()
        {
            Assert.That(WeaponWitnessRules.ShouldConsiderDischarge(true, false, false), Is.True);
        }

        [Test]
        public void NeverConsidersAnOutsideShooterForDischarge()
        {
            Assert.That(WeaponWitnessRules.ShouldConsiderDischarge(false, false, false), Is.False);
        }

        [Test]
        public void NeverConsidersABowForDischarge()
        {
            Assert.That(WeaponWitnessRules.ShouldConsiderDischarge(true, true, false), Is.False);
        }

        [Test]
        public void SustainedFireIsConsideredOncePerWindow()
        {
            Assert.That(WeaponWitnessRules.ShouldConsiderDischarge(true, false, true), Is.False);
            Assert.That(WeaponWitnessRules.DischargeReportWindowSeconds, Is.EqualTo(1f));
        }

        [Test]
        public void DischargeKeepsItsAgreedNumbers()
        {
            Assert.That((int)WitnessKind.GunDischarge, Is.EqualTo(11));
            Assert.That(WeaponWitnessRules.DischargeFightRadiusMeters, Is.EqualTo(30f));
        }
    }
}
