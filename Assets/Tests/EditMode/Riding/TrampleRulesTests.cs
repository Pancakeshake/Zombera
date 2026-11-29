// TrampleRules: canter-plus gate, front-half footprint, speed-scaled damage and the 10% speed cost.
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class TrampleRulesTests
    {
        private readonly HorseTuning _tuning = HorseTuning.Default();

        [Test]
        public void CanTrample_GallopAndCanterAboveTheMinimum_IsTrue()
        {
            Assert.That(TrampleRules.CanTrample(HorseGait.Gallop, 13f, _tuning), Is.True);
            Assert.That(TrampleRules.CanTrample(HorseGait.Canter, 7.5f, _tuning), Is.True);
        }

        [Test]
        public void CanTrample_TrotAndShortCanter_IsFalse()
        {
            Assert.That(TrampleRules.CanTrample(HorseGait.Trot, 4f, _tuning), Is.False);
            Assert.That(TrampleRules.CanTrample(HorseGait.Canter, _tuning.TrampleMinimumSpeed - 0.01f,
                _tuning), Is.False);
            Assert.That(TrampleRules.CanTrample(HorseGait.Gallop, 13f, null), Is.False);
        }

        [Test]
        public void InFrontHalf_HitsAhead_AndRefusesBehind()
        {
            Assert.That(TrampleRules.InFrontHalf(0f, 0.8f, 0f, 0f, 0f, 0.45f, 1.1f, 0.3f), Is.True);
            Assert.That(TrampleRules.InFrontHalf(0f, -0.8f, 0f, 0f, 0f, 0.45f, 1.1f, 0.3f), Is.False);
        }

        [Test]
        public void InFrontHalf_UsesThePaddedHalfWidthAndLength()
        {
            Assert.That(TrampleRules.InFrontHalf(0.75f, 0.5f, 0f, 0f, 0f, 0.45f, 1.1f, 0.3f), Is.True);
            Assert.That(TrampleRules.InFrontHalf(0.76f, 0.5f, 0f, 0f, 0f, 0.45f, 1.1f, 0.3f), Is.False);
            Assert.That(TrampleRules.InFrontHalf(0f, 1.39f, 0f, 0f, 0f, 0.45f, 1.1f, 0.3f), Is.True);
            Assert.That(TrampleRules.InFrontHalf(0f, 1.41f, 0f, 0f, 0f, 0.45f, 1.1f, 0.3f), Is.False);
        }

        [Test]
        public void InFrontHalf_RotatesWithTheHorseYaw()
        {
            // Yaw 90 faces +X, so a point 0.8 m along +X is ahead and 0.8 m along +Z is to the right.
            Assert.That(TrampleRules.InFrontHalf(0.8f, 0f, 0f, 0f, 90f, 0.45f, 1.1f, 0.3f), Is.True);
            Assert.That(TrampleRules.InFrontHalf(0.8f, 0.3f, 0f, 0f, 90f, 0.45f, 1.1f, 0.3f), Is.True);
            Assert.That(TrampleRules.InFrontHalf(-0.8f, 0f, 0f, 0f, 90f, 0.45f, 1.1f, 0.3f), Is.False);
        }

        [Test]
        public void Damage_ScalesWithSpeed()
        {
            _tuning.TrampleDamagePerMps = 2f;

            Assert.That(TrampleRules.Damage(10f, _tuning), Is.EqualTo(20f).Within(1e-5f));
            Assert.That(TrampleRules.Damage(0f, _tuning), Is.EqualTo(0f));
            Assert.That(TrampleRules.Damage(10f, null), Is.EqualTo(0f));
        }

        [Test]
        public void SpeedAfterHit_LosesTenPercentPerHit()
        {
            _tuning.TrampleSpeedLossFraction = 0.1f;

            Assert.That(TrampleRules.SpeedAfterHit(10f, _tuning), Is.EqualTo(9f).Within(1e-5f));
            Assert.That(TrampleRules.SpeedAfterHit(9f, _tuning), Is.EqualTo(8.1f).Within(1e-5f));
            Assert.That(TrampleRules.SpeedAfterHit(0f, _tuning), Is.EqualTo(0f));
        }

        [Test]
        public void KnockbackSpeed_ScalesWithTheTuningFactor()
        {
            _tuning.TrampleKnockbackPerMps = 0.75f;

            Assert.That(TrampleRules.KnockbackSpeed(8f, _tuning), Is.EqualTo(6f).Within(1e-5f));
        }

        [Test]
        public void IsValidHit_RefusesFriendlyRiderDeadAndCooling()
        {
            Assert.That(TrampleRules.IsValidHit(true, false, false, false), Is.True);
            Assert.That(TrampleRules.IsValidHit(false, false, false, false), Is.False);
            Assert.That(TrampleRules.IsValidHit(true, true, false, false), Is.False);
            Assert.That(TrampleRules.IsValidHit(true, false, true, false), Is.False);
            Assert.That(TrampleRules.IsValidHit(true, false, false, true), Is.False);
        }

        // A capped frame at gallop moves about 3 m, more than the 1.4 m padded front half.
        [Test]
        public void InFrontHalfSwept_BodyCrossedDuringACappedFrame_IsHit()
        {
            Assert.That(TrampleRules.InFrontHalfSwept(0f, 1.6f, 0f, 0f, 0f, 3f, 0f, 0.45f, 1.1f, 0.3f), Is.True);
            Assert.That(TrampleRules.InFrontHalfSwept(1.6f, 0f, 0f, 0f, 3f, 0f, 90f, 0.45f, 1.1f, 0.3f), Is.True);
        }

        [Test]
        public void InFrontHalfSwept_BodyBehindStartOrBesideThePath_IsMissed()
        {
            Assert.That(TrampleRules.InFrontHalfSwept(0f, -0.1f, 0f, 0f, 0f, 3f, 0f, 0.45f, 1.1f, 0.3f), Is.False);
            Assert.That(TrampleRules.InFrontHalfSwept(0.76f, 1.6f, 0f, 0f, 0f, 3f, 0f, 0.45f, 1.1f, 0.3f), Is.False);
            Assert.That(TrampleRules.InFrontHalfSwept(0f, 4.41f, 0f, 0f, 0f, 3f, 0f, 0.45f, 1.1f, 0.3f), Is.False);
        }

        [Test]
        public void InFrontHalfSwept_ZeroMove_MatchesInFrontHalf()
        {
            float[] points = { 0f, 0.8f, 0f, -0.8f, 0.75f, 0.5f, 0.76f, 0.5f, 0f, 1.41f };
            for (var i = 0; i < points.Length; i += 2)
            {
                var still = TrampleRules.InFrontHalf(points[i], points[i + 1], 0f, 0f, 0f, 0.45f, 1.1f, 0.3f);
                var swept = TrampleRules.InFrontHalfSwept(points[i], points[i + 1], 0f, 0f, 0f, 0f, 0f, 0.45f, 1.1f, 0.3f);
                Assert.That(swept, Is.EqualTo(still), $"point {i / 2}");
            }
        }
    }
}
