// LanceModel and LanceState tests: speed gating, damage curve, tip offsets, sweep edges and re-couch.
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class LanceModelTests
    {
        private readonly HorseTuning _tuning = HorseTuning.Default();

        [Test]
        public void CanStrike_AtTheMinimumSpeed_IsTrue()
        {
            Assert.That(LanceModel.CanStrike(5f, _tuning), Is.True);
        }

        [Test]
        public void CanStrike_BelowTheMinimumSpeed_IsFalse()
        {
            Assert.That(LanceModel.CanStrike(4.999f, _tuning), Is.False);
            Assert.That(LanceModel.CanStrike(1.8f, _tuning), Is.False);
        }

        [Test]
        public void Damage_AtReferenceSpeed_IsBaseTimesStrengthTimesSkill()
        {
            var effects = RidingSkillEffects.ForLevel(100);

            var damage = LanceModel.Damage(100f, 13f, _tuning, 1f, in effects);

            Assert.That(damage, Is.EqualTo(125f).Within(1e-4f));
        }

        [Test]
        public void Damage_ScalesWithTheSpeedExponent()
        {
            var effects = RidingSkillEffects.ForLevel(1);

            var damage = LanceModel.Damage(100f, 26f, _tuning, 1f, in effects);

            Assert.That(damage, Is.EqualTo(100f * 2.828427f).Within(1e-3f));
        }

        [Test]
        public void Damage_ScalesWithStrength()
        {
            var effects = RidingSkillEffects.ForLevel(1);

            var damage = LanceModel.Damage(100f, 13f, _tuning, 2f, in effects);

            Assert.That(damage, Is.EqualTo(200f).Within(1e-4f));
        }

        [Test]
        public void Damage_ZeroSpeed_IsZero()
        {
            var effects = RidingSkillEffects.ForLevel(1);

            Assert.That(LanceModel.Damage(100f, 0f, _tuning, 1f, in effects), Is.EqualTo(0f));
            Assert.That(LanceModel.Damage(100f, -3f, _tuning, 1f, in effects), Is.EqualTo(0f));
        }

        [Test]
        public void SpeedAfterHit_DropsByTheTuningFraction()
        {
            var after = LanceModel.SpeedAfterHit(10f, _tuning);

            Assert.That(after, Is.EqualTo(8.5f).Within(1e-5f));
        }

        [Test]
        public void SpeedAfterHit_ClampsTheFractionAndZeroSpeed()
        {
            var tuning = HorseTuning.Default();
            tuning.LanceHitSpeedLossFraction = 2f;
            Assert.That(LanceModel.SpeedAfterHit(10f, tuning), Is.EqualTo(0f));

            tuning.LanceHitSpeedLossFraction = -1f;
            Assert.That(LanceModel.SpeedAfterHit(10f, tuning), Is.EqualTo(10f));

            Assert.That(LanceModel.SpeedAfterHit(0f, _tuning), Is.EqualTo(0f));
        }

        [Test]
        public void TipYawZero_OffsetsRightThenForward()
        {
            LanceModel.TipXZ(0f, 0f, 0f, 1f, 2f, out var x, out var z);

            Assert.That(x, Is.EqualTo(1f).Within(1e-5f));
            Assert.That(z, Is.EqualTo(2f).Within(1e-5f));
        }

        [Test]
        public void TipYawNinety_RotatesRightAndForward()
        {
            LanceModel.TipXZ(0f, 0f, 90f, 1f, 2f, out var x, out var z);

            Assert.That(x, Is.EqualTo(2f).Within(1e-5f));
            Assert.That(z, Is.EqualTo(-1f).Within(1e-5f));
        }

        [Test]
        public void TipYawOneHundredEighty_RotatesRightAndForward()
        {
            LanceModel.TipXZ(0f, 0f, 180f, 1f, 2f, out var x, out var z);

            Assert.That(x, Is.EqualTo(-1f).Within(1e-5f));
            Assert.That(z, Is.EqualTo(-2f).Within(1e-5f));
        }

        [Test]
        public void Sweep_CrossingTheTarget_Hits()
        {
            Assert.That(LanceModel.SweepHits(0f, -1f, 0f, 1f, 0f, 0f, 0.1f), Is.True);
        }

        [Test]
        public void Sweep_PassingBesideTheTarget_Misses()
        {
            Assert.That(LanceModel.SweepHits(0f, -1f, 0f, 1f, 1f, 0f, 0.4f), Is.False);
        }

        [Test]
        public void Sweep_ExactlyTangent_CountsAsAHit()
        {
            Assert.That(LanceModel.SweepHits(-1f, 1f, 1f, 1f, 0f, 0f, 1f), Is.True);
        }

        [Test]
        public void Sweep_ZeroLengthInsideRadius_Hits()
        {
            Assert.That(LanceModel.SweepHits(0f, 0f, 0f, 0f, 0.3f, 0f, 0.5f), Is.True);
        }

        [Test]
        public void Sweep_ZeroLengthOutsideRadius_Misses()
        {
            Assert.That(LanceModel.SweepHits(0f, 0f, 0f, 0f, 1f, 0f, 0.5f), Is.False);
        }

        [Test]
        public void Sweep_TargetBehindTheSegment_Misses()
        {
            Assert.That(LanceModel.SweepHits(0f, 0f, 0f, 1f, 0f, 3f, 0.5f), Is.False);
        }

        [Test]
        public void Sweep_ZeroRadius_OnlyHitsAnExactPoint()
        {
            Assert.That(LanceModel.SweepHits(0f, -1f, 0f, 1f, 0f, 0f, 0f), Is.True);
            Assert.That(LanceModel.SweepHits(0f, -1f, 0f, 1f, 0.001f, 0f, 0f), Is.False);
        }
    }

    public sealed class LanceStateTests
    {
        private readonly HorseTuning _tuning = HorseTuning.Default();

        [Test]
        public void NewState_IsCouchReady()
        {
            var state = new LanceState();

            Assert.That(state.IsCouchReady, Is.True);
        }

        [Test]
        public void OnHit_StartsTheRecouchTimer()
        {
            var state = new LanceState();

            state.OnHit(_tuning);

            Assert.That(state.IsCouchReady, Is.False);
            Assert.That(state.ReCouchRemaining, Is.EqualTo(1.5f));
        }

        [Test]
        public void Tick_CountsDownToReady()
        {
            var state = new LanceState();
            state.OnHit(_tuning);

            state.Tick(1f);
            Assert.That(state.IsCouchReady, Is.False);
            Assert.That(state.ReCouchRemaining, Is.EqualTo(0.5f).Within(1e-5f));

            state.Tick(0.5f);
            Assert.That(state.IsCouchReady, Is.True);
        }

        [Test]
        public void TickPastZero_ClampsAtZero()
        {
            var state = new LanceState();
            state.OnHit(_tuning);

            state.Tick(10f);

            Assert.That(state.ReCouchRemaining, Is.EqualTo(0f));
            Assert.That(state.IsCouchReady, Is.True);
        }

        [Test]
        public void TickNonPositive_IsIgnored()
        {
            var state = new LanceState();
            state.OnHit(_tuning);

            state.Tick(0f);
            state.Tick(-1f);

            Assert.That(state.ReCouchRemaining, Is.EqualTo(1.5f));
        }
    }
}
