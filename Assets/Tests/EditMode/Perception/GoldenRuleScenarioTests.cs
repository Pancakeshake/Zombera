// The golden rule scenario and the day/night focus acceptance timings, simulated through AwarenessTable.
using NUnit.Framework;
using Zombera.Perception;

namespace Zombera.Tests.Perception
{
    [TestFixture]
    public sealed class GoldenRuleScenarioTests
    {
        private const float Dt = 0.1f;
        private const int SixtySecondTicks = 600;

        [Test]
        public void CrouchedStillStealthOneAtNightFifteenMetresBehind_StaysUnawareForSixtySeconds()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            ObserverSense observer = PerceptionTestKit.Observer(1, 0f, 0f, 0f, 15f);
            float ambient = LightModel.AmbientAt(23f, false, tuning);
            TargetExposure target = PerceptionTestKit.Target(2, 0f, -15f, PerceptionPosture.Crouching, 0f, 1, ambient);
            var table = new AwarenessTable(4, tuning);

            for (int i = 0; i < SixtySecondTicks; i++)
            {
                float visibility = SightModel.Visibility(in observer, in target, 1f, tuning);
                table.ApplySight(observer.Id, target.Id, visibility, target.Position, Dt);
            }

            Assert.That(table.StateOf(observer.Id, target.Id), Is.EqualTo(AwarenessState.Unaware));
            Assert.That(table.MaxValueForTarget(target.Id), Is.EqualTo(0f));
        }

        [Test]
        public void CrouchedFootstepsAtNightFifteenMetresBehind_StillStayUnaware()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            ObserverSense observer = PerceptionTestKit.Observer(1, 0f, 0f, 0f, 15f);
            float ambient = LightModel.AmbientAt(23f, false, tuning);
            var table = new AwarenessTable(4, tuning);

            float nextFootstep = 0f;
            float loudestStep = 0f;
            for (int i = 0; i < SixtySecondTicks; i++)
            {
                float elapsed = i * Dt;
                float x = PerceptionTestKit.PingPong(elapsed * 1.1f, 2f) - 1f;
                TargetExposure target = PerceptionTestKit.Target(2, x, -14.9f, PerceptionPosture.Crouching, 1.1f, 1, ambient);

                float visibility = SightModel.Visibility(in observer, in target, 1f, tuning);
                table.ApplySight(observer.Id, target.Id, visibility, target.Position, Dt);

                if (elapsed < nextFootstep) continue;
                float radius = NoiseModel.FootstepRadius(PerceptionPosture.Crouching, 1.1f, 1, tuning);
                float received = NoiseModel.Received01(radius, PVec2.Distance(observer.Position, target.Position), 1f, 1f);
                table.ApplyNoise(observer.Id, target.Id, received, 1f, target.Position);
                if (radius > loudestStep) loudestStep = radius;
                nextFootstep += 0.5f;
            }

            Assert.That(loudestStep, Is.GreaterThan(0f));
            Assert.That(table.StateOf(observer.Id, 2), Is.EqualTo(AwarenessState.Unaware));
            Assert.That(table.MaxValueForTarget(2), Is.EqualTo(0f));
        }

        [Test]
        public void DayUprightWalkingInFocusTenMetresFromAFifteenMetreObserver_AlertsInUnderTwoSeconds()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            ObserverSense observer = PerceptionTestKit.Observer(1, 0f, 0f, 0f, 15f);
            TargetExposure target = PerceptionTestKit.Target(2, 0f, 10f, PerceptionPosture.Upright, tuning.MotionWalkSpeed, 1, 1f);
            var table = new AwarenessTable(4, tuning);
            Assert.That(SightModel.Visibility(in observer, in target, 1f, tuning), Is.GreaterThan(0f));

            float seconds = PerceptionTestKit.TimeToAlerted(table, in observer, in target, Dt, 10f, tuning);

            Assert.That(seconds, Is.LessThan(2f));
        }

        [Test]
        public void NightUprightWalkingInFocusTenMetresFromAFifteenMetreObserver_AlertsSlowerThanFiveSeconds()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            ObserverSense observer = PerceptionTestKit.Observer(1, 0f, 0f, 0f, 15f);
            float ambient = LightModel.AmbientAt(23f, false, tuning);
            TargetExposure target = PerceptionTestKit.Target(2, 0f, 10f, PerceptionPosture.Upright, tuning.MotionWalkSpeed, 1, ambient);
            var table = new AwarenessTable(4, tuning);

            float seconds = PerceptionTestKit.TimeToAlerted(table, in observer, in target, Dt, 30f, tuning);

            Assert.That(seconds, Is.GreaterThan(5f));
            Assert.That(float.IsPositiveInfinity(seconds), Is.False);
        }

        [Test]
        public void StationaryTargetIsSlowerToAlertThanAWalkingOne()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            ObserverSense observer = PerceptionTestKit.Observer(1, 0f, 0f, 0f, 15f);
            TargetExposure still = PerceptionTestKit.Target(2, 0f, 10f, PerceptionPosture.Upright, 0f, 1, 1f);
            TargetExposure walking = PerceptionTestKit.Target(3, 0f, 10f, PerceptionPosture.Upright, tuning.MotionWalkSpeed, 1, 1f);

            float stillSeconds = PerceptionTestKit.TimeToAlerted(new AwarenessTable(4, tuning), in observer, in still, Dt, 10f, tuning);
            float walkingSeconds = PerceptionTestKit.TimeToAlerted(new AwarenessTable(4, tuning), in observer, in walking, Dt, 10f, tuning);

            Assert.That(stillSeconds, Is.GreaterThan(walkingSeconds));
            Assert.That(stillSeconds, Is.EqualTo(2.7f).Within(0.2f));
        }
    }
}
