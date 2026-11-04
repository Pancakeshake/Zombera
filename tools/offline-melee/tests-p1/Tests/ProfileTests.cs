using NUnit.Framework;
using Zombera.Combat;

namespace Zombera.OfflineMelee.P1.Tests
{
    [TestFixture]
    public sealed class ProfileTests
    {
        [Test]
        public void SingleHitKeepsTheLegacyHitAtSeconds()
        {
            var profile = new CombatSwingProfile(2f, 0.25f, CombatAttackStyle.Jab);

            Assert.That(profile.HitCount, Is.EqualTo(1));
            Assert.That(profile.HitFractionAt(0), Is.EqualTo(0.25f));
            Assert.That(profile.HitAtSeconds, Is.EqualTo(0.5f));
            Assert.That(profile.HitAtSecondsFor(0), Is.EqualTo(0.5f));
        }

        [Test]
        public void ComboCarriesThreeOrderedHitsAtTheirOwnTimes()
        {
            var profile = new CombatSwingProfile(68f, CombatAttackStyle.Combo,
                new[] { 9f / 68f, 26f / 68f, 45f / 68f });

            Assert.That(profile.HitCount, Is.EqualTo(3));
            Assert.That(profile.HitAtSecondsFor(0), Is.EqualTo(9.0).Within(1e-4));
            Assert.That(profile.HitAtSecondsFor(1), Is.EqualTo(26.0).Within(1e-4));
            Assert.That(profile.HitAtSecondsFor(2), Is.EqualTo(45.0).Within(1e-4));
            Assert.That(profile.HitAtSeconds, Is.EqualTo(9.0).Within(1e-4), "HitAtSeconds is still hit 1");
        }

        [Test]
        public void MalformedListKeepsOnlyTheIncreasingPrefix()
        {
            var profile = new CombatSwingProfile(1f, CombatAttackStyle.Combo, new[] { 0.2f, 0.1f, 0.4f });

            Assert.That(profile.HitCount, Is.EqualTo(2));
            Assert.That(profile.HitFractionAt(0), Is.EqualTo(0.2f));
            Assert.That(profile.HitFractionAt(1), Is.EqualTo(0.4f));
        }

        [Test]
        public void OutOfRangeAndNegativeIndicesReturnZero()
        {
            var profile = new CombatSwingProfile(1f, 0.5f, CombatAttackStyle.Jab);

            Assert.That(profile.HitFractionAt(-1), Is.EqualTo(0f));
            Assert.That(profile.HitFractionAt(1), Is.EqualTo(0f));
            Assert.That(profile.HitAtSecondsFor(-1), Is.EqualTo(0f));
            Assert.That(profile.HitAtSecondsFor(4), Is.EqualTo(0f));
        }

        [Test]
        public void AtMostFourHitsAreStored()
        {
            var profile = new CombatSwingProfile(1f, CombatAttackStyle.Combo,
                new[] { 0.1f, 0.2f, 0.3f, 0.4f, 0.5f });

            Assert.That(profile.HitCount, Is.EqualTo(CombatSwingProfile.MaxHitCount));
            Assert.That(profile.HitFractionAt(3), Is.EqualTo(0.4f));
        }

        [Test]
        public void SwingSecondsAndFractionsAreClamped()
        {
            var profile = new CombatSwingProfile(0f, -5f, CombatAttackStyle.Unknown);

            Assert.That(profile.SwingSeconds, Is.EqualTo(0.01f));
            Assert.That(profile.HitFractionAt(0), Is.EqualTo(0f));
            Assert.That(profile.HitAtSeconds, Is.EqualTo(0f));
        }

        [Test]
        public void EmptyListFallsBackToTheLegacyFraction()
        {
            var profile = new CombatSwingProfile(2f, CombatAttackStyle.Jab, new float[0]);

            Assert.That(profile.HitCount, Is.EqualTo(1));
            Assert.That(profile.HitFractionAt(0), Is.EqualTo(0.45f));
            Assert.That(profile.HitAtSeconds, Is.EqualTo(0.9f).Within(1e-4));
        }
    }
}
