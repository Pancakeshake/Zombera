// Cone, distance, posture, motion, stealth, light and cover terms of the sight model.
using NUnit.Framework;
using Zombera.Perception;

namespace Zombera.Tests.Perception
{
    [TestFixture]
    public sealed class SightModelTests
    {
        [Test]
        public void BehindTheObserverIsInvisibleBeyondProximity()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            ObserverSense observer = PerceptionTestKit.Observer(1, 0f, 0f, 0f, 15f);
            TargetExposure target = PerceptionTestKit.Target(2, 0f, -10f, PerceptionPosture.Upright, 2.5f, 1, 1f);

            Assert.That(SightModel.Visibility(in observer, in target, 1f, tuning), Is.EqualTo(0f));
        }

        [Test]
        public void ProximitySenseWorksBehindTheObserver()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            ObserverSense observer = PerceptionTestKit.Observer(1, 0f, 0f, 0f, 15f);
            TargetExposure target = PerceptionTestKit.Target(2, 0f, -1f, PerceptionPosture.Upright, 2.5f, 1, 1f);

            Assert.That(SightModel.Visibility(in observer, in target, 1f, tuning), Is.GreaterThan(0f));
        }

        [Test]
        public void BeyondSightRangeIsInvisible()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            ObserverSense observer = PerceptionTestKit.Observer(1, 0f, 0f, 0f, 15f);
            TargetExposure target = PerceptionTestKit.Target(2, 0f, 20f, PerceptionPosture.Upright, 2.5f, 1, 1f);

            Assert.That(SightModel.Visibility(in observer, in target, 1f, tuning), Is.EqualTo(0f));
        }

        [Test]
        public void BlockedTransmissionYieldsNoVisibility()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            ObserverSense observer = PerceptionTestKit.Observer(1, 0f, 0f, 0f, 15f);
            TargetExposure target = PerceptionTestKit.Target(2, 0f, 5f, PerceptionPosture.Upright, 2.5f, 1, 1f);

            Assert.That(SightModel.Visibility(in observer, in target, 0f, tuning), Is.EqualTo(0f));
            Assert.That(SightModel.Visibility(in observer, in target, 1f, tuning), Is.GreaterThan(0f));
        }

        [Test]
        public void PostureIsMonotonic()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            ObserverSense observer = PerceptionTestKit.Observer(1, 0f, 0f, 0f, 15f);
            float upright = VisibilityFor(observer, PerceptionPosture.Upright, 2.5f, tuning);
            float crouching = VisibilityFor(observer, PerceptionPosture.Crouching, 2.5f, tuning);
            float crawling = VisibilityFor(observer, PerceptionPosture.Crawling, 2.5f, tuning);

            Assert.That(upright, Is.GreaterThan(crouching));
            Assert.That(crouching, Is.GreaterThan(crawling));
            Assert.That(crawling, Is.GreaterThan(0f));
        }

        [Test]
        public void MotionIsMonotonic()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            ObserverSense observer = PerceptionTestKit.Observer(1, 0f, 0f, 0f, 15f);
            float still = VisibilityFor(observer, PerceptionPosture.Upright, 0f, tuning);
            float walk = VisibilityFor(observer, PerceptionPosture.Upright, 2.5f, tuning);
            float run = VisibilityFor(observer, PerceptionPosture.Upright, 5f, tuning);

            Assert.That(walk, Is.GreaterThan(still));
            Assert.That(run, Is.GreaterThan(walk));
        }

        [Test]
        public void StealthLowersVisibilityMonotonically()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            ObserverSense observer = PerceptionTestKit.Observer(1, 0f, 0f, 0f, 15f);
            float levelOne = VisibilityFor(observer, PerceptionPosture.Upright, 2.5f, 1, tuning);
            float levelFifty = VisibilityFor(observer, PerceptionPosture.Upright, 2.5f, 50, tuning);
            float levelHundred = VisibilityFor(observer, PerceptionPosture.Upright, 2.5f, 100, tuning);

            Assert.That(levelFifty, Is.LessThan(levelOne));
            Assert.That(levelHundred, Is.LessThan(levelFifty));
            Assert.That(levelHundred / levelOne, Is.EqualTo(tuning.StealthVisibilityAt100).Within(1e-3f));
        }

        [Test]
        public void PeripheralConeIsWeakerThanFocusedCone()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            ObserverSense observer = PerceptionTestKit.Observer(1, 0f, 0f, 0f, 15f);
            PVec2 peripheralPosition = PVec2.FromYawDegrees(70f) * 5f;
            TargetExposure focused = PerceptionTestKit.Target(2, 0f, 5f, PerceptionPosture.Upright, 2.5f, 1, 1f);
            TargetExposure peripheral = PerceptionTestKit.Target(3, peripheralPosition.X, peripheralPosition.Z, PerceptionPosture.Upright, 2.5f, 1, 1f);

            float focusedVisibility = SightModel.Visibility(in observer, in focused, 1f, tuning);
            float peripheralVisibility = SightModel.Visibility(in observer, in peripheral, 1f, tuning);

            Assert.That(peripheralVisibility, Is.GreaterThan(0f));
            Assert.That(peripheralVisibility, Is.LessThan(focusedVisibility));
        }

        [Test]
        public void ObserverPerceptionMultiplierScalesVisibility()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            ObserverSense observer = PerceptionTestKit.Observer(1, 0f, 0f, 0f, 15f);
            TargetExposure target = PerceptionTestKit.Target(2, 0f, 5f, PerceptionPosture.Upright, 2.5f, 1, 1f);
            float normal = SightModel.Visibility(in observer, in target, 1f, tuning);

            observer.PerceptionMultiplier = 0.5f;
            float damped = SightModel.Visibility(in observer, in target, 1f, tuning);

            Assert.That(damped, Is.EqualTo(normal * 0.5f).Within(1e-3f));
        }

        [Test]
        public void VisibilityBelowMinimumIsTreatedAsUnseen()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            ObserverSense observer = PerceptionTestKit.Observer(1, 0f, 0f, 0f, 15f);
            TargetExposure target = PerceptionTestKit.Target(2, 0f, 5f, PerceptionPosture.Upright, 2.5f, 1, 1f);

            // 0.001 transmission * 0.8889 distance * 0.15 light floor falls under MinEffectiveVisibility.
            Assert.That(SightModel.Visibility(in observer, in target, 0.001f, tuning), Is.EqualTo(0f));
        }

        [Test]
        public void DistanceFactorMatchesInverseSquareCurve()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();

            Assert.That(SightModel.DistanceFactor(1f, 15f, tuning), Is.EqualTo(1f));
            Assert.That(SightModel.DistanceFactor(10f, 15f, tuning), Is.EqualTo(1f - (10f / 15f) * (10f / 15f)).Within(1e-3f));
            Assert.That(SightModel.DistanceFactor(15f, 15f, tuning), Is.EqualTo(0f));
            Assert.That(SightModel.DistanceFactor(30f, 15f, tuning), Is.EqualTo(0f));
        }

        private static float VisibilityFor(ObserverSense observer, PerceptionPosture posture, float speed, PerceptionTuning tuning)
        {
            return VisibilityFor(observer, posture, speed, 1, tuning);
        }

        private static float VisibilityFor(ObserverSense observer, PerceptionPosture posture, float speed, int stealth, PerceptionTuning tuning)
        {
            TargetExposure target = PerceptionTestKit.Target(2, 0f, 5f, posture, speed, stealth, 1f);
            return SightModel.Visibility(in observer, in target, 1f, tuning);
        }
    }
}
