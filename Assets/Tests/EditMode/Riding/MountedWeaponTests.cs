// Mounted weapon tests: the gallop cone must read the mount's speed, and the arc is 110 degrees.
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class MountedWeaponTests
    {
        private const float BaseSpreadDegrees = 2f;

        private readonly RidingSkillEffects _effects = RidingSkillEffects.ForLevel(1);

        private float SpreadDegrees(float mountSpeed, float gallopTopSpeed)
        {
            return BaseSpreadDegrees *
                   MountedAccuracy.MountedSpreadMultiplier(mountSpeed, gallopTopSpeed, in _effects);
        }

        [Test]
        public void GallopingMount_WidensTheCone_MoreThanAHaltedMount()
        {
            var top = _effects.GallopTopSpeed;
            var halted = RideTestKit.Make(HorseGait.Halt, 0f);
            var gallop = RideTestKit.Make(HorseGait.Gallop, top);

            var haltedSpread = SpreadDegrees(halted.Speed, top);
            var gallopSpread = SpreadDegrees(gallop.Speed, top);

            // If the mount speed read zero (the disabled-agent trap), these two would be equal and this fails.
            Assert.That(gallopSpread, Is.GreaterThan(haltedSpread));
            Assert.That(gallopSpread, Is.EqualTo(BaseSpreadDegrees * _effects.GunSpreadMultiplierAtGallop).Within(1e-4f));
        }

        [Test]
        public void MountedSpread_FallsLinearlyWithMountSpeed()
        {
            var top = _effects.GallopTopSpeed;
            var half = SpreadDegrees(top * 0.5f, top);
            var expected = BaseSpreadDegrees * (1f + _effects.GunSpreadMultiplierAtGallop) * 0.5f;

            Assert.That(half, Is.EqualTo(expected).Within(1e-4f));
        }

        [Test]
        public void MountedSpread_AtHalt_IsTheStandingCone()
        {
            Assert.That(SpreadDegrees(0f, _effects.GallopTopSpeed), Is.EqualTo(BaseSpreadDegrees).Within(1e-5f));
        }

        [Test]
        public void MountedSpread_NonPositiveTopSpeed_IsTheStandingCone()
        {
            Assert.That(SpreadDegrees(12f, 0f), Is.EqualTo(BaseSpreadDegrees).Within(1e-5f));
        }

        [Test]
        public void FiringHalfArc_Is110Degrees()
        {
            Assert.That(MountedAccuracy.FiringHalfArcDegrees, Is.EqualTo(110f));
        }

        [Test]
        public void FiringArc_At110Degrees_IsInside_AndJustOutside_IsNot()
        {
            var edge = MountedAccuracy.FiringHalfArcDegrees;

            Assert.That(MountedAccuracy.IsWithinFiringArc(0f, edge, edge), Is.True);
            Assert.That(MountedAccuracy.IsWithinFiringArc(0f, -edge, edge), Is.True);
            Assert.That(MountedAccuracy.IsWithinFiringArc(0f, edge + 0.001f, edge), Is.False);
            Assert.That(MountedAccuracy.IsWithinFiringArc(0f, -edge - 0.001f, edge), Is.False);
        }

        [Test]
        public void FiringArc_At110Degrees_HandlesYawWrap()
        {
            var edge = MountedAccuracy.FiringHalfArcDegrees;

            Assert.That(MountedAccuracy.IsWithinFiringArc(355f, 355f + edge, edge), Is.True);
            Assert.That(MountedAccuracy.IsWithinFiringArc(5f, 5f - edge, edge), Is.True);
            Assert.That(MountedAccuracy.IsWithinFiringArc(355f, 355f + edge + 0.5f, edge), Is.False);
        }
    }
}
