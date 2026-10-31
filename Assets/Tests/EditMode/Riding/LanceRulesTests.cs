// LanceRules: couch begins at any speed, held pose, hit filters, tip offsets and knockback.
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class LanceRulesTests
    {
        private readonly HorseTuning _tuning = HorseTuning.Default();

        [Test]
        public void CanBeginCouch_AtAStandstill_IsTrue()
        {
            Assert.That(LanceRules.CanBeginCouch(true, true, true, _tuning), Is.True);
        }

        [Test]
        public void CanBeginCouch_AtAGallop_IsTrue()
        {
            Assert.That(LanceRules.CanBeginCouch(true, true, true, _tuning), Is.True,
                "speed must not gate the couch pose; it gates the tip sweep only");
        }

        [Test]
        public void CanBeginCouch_RequiresWeaponBlockAndReadyTimer()
        {
            Assert.That(LanceRules.CanBeginCouch(false, true, true, _tuning), Is.False);
            Assert.That(LanceRules.CanBeginCouch(true, false, true, _tuning), Is.False);
            Assert.That(LanceRules.CanBeginCouch(true, true, false, _tuning), Is.False);
            Assert.That(LanceRules.CanBeginCouch(true, true, true, null), Is.False);
        }

        [Test]
        public void CanBeginCouch_ReopensAtGallopAfterTheRecouchWindow()
        {
            var state = new LanceState();
            state.OnHit(_tuning);
            var gallop = _tuning.LanceReferenceSpeed;

            Assert.That(LanceRules.CanBeginCouch(true, true, state.IsCouchReady, _tuning), Is.False,
                "the re-couch window still closes the couch");
            Assert.That(LanceRules.CanStrike(false, gallop, _tuning), Is.False);

            state.Tick(_tuning.LanceRecouchSeconds);

            Assert.That(LanceRules.CanBeginCouch(true, true, state.IsCouchReady, _tuning), Is.True);
            Assert.That(LanceRules.CanStrike(true, gallop, _tuning), Is.True,
                "the rider can re-couch and strike again at the same gallop speed");
        }

        [Test]
        public void CanStrike_NeedsACouchAndTheMinimumSpeed()
        {
            Assert.That(LanceRules.CanStrike(true, _tuning.LanceMinimumSpeed, _tuning), Is.True);
            Assert.That(LanceRules.CanStrike(false, 13f, _tuning), Is.False);
            Assert.That(LanceRules.CanStrike(true, _tuning.LanceMinimumSpeed - 0.01f, _tuning), Is.False);
        }

        [Test]
        public void IsValidHit_RefusesDeadRiderFriendlyAndCooling()
        {
            Assert.That(LanceRules.IsValidHit(true, false, true, false), Is.True);
            Assert.That(LanceRules.IsValidHit(false, false, true, false), Is.False);
            Assert.That(LanceRules.IsValidHit(true, true, true, false), Is.False);
            Assert.That(LanceRules.IsValidHit(true, false, false, false), Is.False);
            Assert.That(LanceRules.IsValidHit(true, false, true, true), Is.False);
        }

        [Test]
        public void Tip_UsesTheSerializedRightAndForwardOffsets()
        {
            LanceRules.Tip(0f, 0f, 0f, LanceRules.DefaultTipRight, LanceRules.DefaultTipForward,
                out var x, out var z);

            Assert.That(x, Is.EqualTo(0.6f).Within(1e-5f));
            Assert.That(z, Is.EqualTo(3.2f).Within(1e-5f));
        }

        [Test]
        public void SweepHits_ForwardsTheSegmentTestAndClampsANegativeRadius()
        {
            Assert.That(LanceRules.SweepHits(0f, -1f, 0f, 1f, 0f, 0f, 0.1f), Is.True);
            Assert.That(LanceRules.SweepHits(0f, -1f, 0f, 1f, 2f, 0f, -1f), Is.False);
        }

        [Test]
        public void KnockbackSpeed_IsImpactSpeedTimesTheTuningFactor()
        {
            _tuning.LanceKnockbackPerMps = 1.5f;
            Assert.That(LanceRules.KnockbackSpeed(10f, _tuning), Is.EqualTo(15f).Within(1e-5f));
            Assert.That(LanceRules.KnockbackSpeed(0f, _tuning), Is.EqualTo(0f));
            Assert.That(LanceRules.KnockbackSpeed(10f, null), Is.EqualTo(0f));
        }
    }
}
