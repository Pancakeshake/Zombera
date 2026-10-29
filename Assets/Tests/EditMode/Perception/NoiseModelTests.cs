// Footstep radius, per-kind defaults and distance/occlusion falloff of heard noise.
using NUnit.Framework;
using Zombera.Perception;

namespace Zombera.Tests.Perception
{
    [TestFixture]
    public sealed class NoiseModelTests
    {
        [Test]
        public void ReceivedFallsWithDistance()
        {
            float near = NoiseModel.Received01(10f, 2f, 1f, 1f);
            float mid = NoiseModel.Received01(10f, 5f, 1f, 1f);
            float far = NoiseModel.Received01(10f, 8f, 1f, 1f);

            Assert.That(mid, Is.EqualTo(0.5f).Within(PerceptionTestKit.Epsilon));
            Assert.That(far, Is.EqualTo(0.2f).Within(PerceptionTestKit.Epsilon));
            Assert.That(near, Is.GreaterThan(mid));
            Assert.That(mid, Is.GreaterThan(far));
        }

        [Test]
        public void WallTransmissionShrinksTheAudibleRadius()
        {
            float open = NoiseModel.Received01(10f, 2f, 1f, 1f);
            float throughWall = NoiseModel.Received01(10f, 2f, 0.35f, 1f);
            float throughWallAtFiveMetres = NoiseModel.Received01(10f, 5f, 0.35f, 1f);

            Assert.That(throughWall, Is.LessThan(open));
            Assert.That(throughWallAtFiveMetres, Is.EqualTo(0f));
        }

        [Test]
        public void HearingMultiplierScalesTheAudibleRadius()
        {
            float normal = NoiseModel.Received01(10f, 5f, 1f, 1f);
            float deaf = NoiseModel.Received01(10f, 5f, 1f, 0.5f);

            Assert.That(deaf, Is.LessThan(normal));
            Assert.That(NoiseModel.Received01(10f, 5f, 1f, 0f), Is.EqualTo(0f));
        }

        [Test]
        public void StillTargetsMakeNoFootstepNoise()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();

            Assert.That(NoiseModel.FootstepRadius(PerceptionPosture.Upright, 0f, 1, tuning), Is.EqualTo(0f));
            Assert.That(NoiseModel.FootstepRadius(PerceptionPosture.Crouching, 0.1f, 1, tuning), Is.EqualTo(0f));
            Assert.That(NoiseModel.FootstepRadius(PerceptionPosture.Crawling, 0f, 1, tuning), Is.EqualTo(0f));
        }

        [Test]
        public void StealthHalvesTheFootstepRadiusAtLevelHundred()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            float levelOne = NoiseModel.FootstepRadius(PerceptionPosture.Upright, 4f, 1, tuning);
            float levelHundred = NoiseModel.FootstepRadius(PerceptionPosture.Upright, 4f, 100, tuning);

            Assert.That(levelOne, Is.EqualTo(7.6f).Within(1e-3f));
            Assert.That(levelHundred, Is.EqualTo(levelOne * tuning.StealthNoiseAt100).Within(1e-3f));
        }

        [Test]
        public void StanceControlsTheSlowSpeedFootstepRadius()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();

            Assert.That(NoiseModel.FootstepRadius(PerceptionPosture.Crawling, tuning.MotionStillSpeed, 1, tuning),
                Is.EqualTo(tuning.FootstepRadiusCrawl).Within(PerceptionTestKit.Epsilon));
            Assert.That(NoiseModel.FootstepRadius(PerceptionPosture.Crouching, tuning.MotionStillSpeed, 1, tuning),
                Is.EqualTo(tuning.FootstepRadiusCrouch).Within(PerceptionTestKit.Epsilon));
            Assert.That(NoiseModel.FootstepRadius(PerceptionPosture.Upright, tuning.MotionWalkSpeed, 1, tuning),
                Is.EqualTo(tuning.FootstepRadiusWalk).Within(PerceptionTestKit.Epsilon));
            Assert.That(NoiseModel.FootstepRadius(PerceptionPosture.Upright, tuning.MotionRunSpeed, 1, tuning),
                Is.EqualTo(tuning.FootstepRadiusRun).Within(PerceptionTestKit.Epsilon));
        }

        [Test]
        public void DefaultRadiiMatchTheTuningTable()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();

            Assert.That(NoiseModel.DefaultRadius(NoiseKind.Gunshot, tuning), Is.EqualTo(60f));
            Assert.That(NoiseModel.DefaultRadius(NoiseKind.Melee, tuning), Is.EqualTo(6f));
            Assert.That(NoiseModel.DefaultRadius(NoiseKind.Door, tuning), Is.EqualTo(6f));
            Assert.That(NoiseModel.DefaultRadius(NoiseKind.GlassBreak, tuning), Is.EqualTo(20f));
            Assert.That(NoiseModel.DefaultRadius(NoiseKind.Horn, tuning), Is.EqualTo(40f));
            Assert.That(NoiseModel.DefaultRadius(NoiseKind.Voice, tuning), Is.EqualTo(12f));
            Assert.That(NoiseModel.DefaultRadius(NoiseKind.Explosion, tuning), Is.EqualTo(80f));
            Assert.That(NoiseModel.DefaultRadius(NoiseKind.Generic, tuning), Is.EqualTo(8f));
        }

        [Test]
        public void ZeroEffectiveRadiusIsSilent()
        {
            Assert.That(NoiseModel.Received01(0f, 1f, 1f, 1f), Is.EqualTo(0f));
            Assert.That(NoiseModel.Received01(10f, 1f, 0f, 1f), Is.EqualTo(0f));
            Assert.That(NoiseModel.Received01(10f, 0f, 1f, 1f), Is.EqualTo(1f));
        }
    }
}
