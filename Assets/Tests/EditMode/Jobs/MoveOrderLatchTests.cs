// Move-order latch timing. Pure state, so these run in the offline JobsCore project and in Unity.
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class MoveOrderLatchTests
    {
        [Test]
        public void BeginMakesTheLatchActive()
        {
            var latch = new MoveOrderLatch();

            latch.Begin(10f);

            Assert.IsTrue(latch.IsActive);
        }

        [Test]
        public void SurvivesAStationaryBlipOfPointTwoSeconds()
        {
            var latch = new MoveOrderLatch();
            latch.Begin(0f);

            latch.Tick(0.2f, false);

            Assert.IsTrue(latch.IsActive, "a fresh order can read as stopped before the agent starts");
        }

        [Test]
        public void EndsAfterOneSecondStationary()
        {
            var latch = new MoveOrderLatch();
            latch.Begin(0f);

            latch.Tick(MoveOrderLatch.StationarySeconds - 0.001f, false);
            Assert.IsTrue(latch.IsActive);

            latch.Tick(MoveOrderLatch.StationarySeconds, false);
            Assert.IsFalse(latch.IsActive);
        }

        [Test]
        public void MovingResetsTheStationaryTimer()
        {
            var latch = new MoveOrderLatch();
            latch.Begin(0f);
            latch.Tick(0.8f, false);

            latch.Tick(0.9f, true);
            latch.Tick(1.5f, false);
            Assert.IsTrue(latch.IsActive, "0.6 s since the last moving frame is not a full second");

            latch.Tick(1.9f, false);
            Assert.IsFalse(latch.IsActive);
        }

        [Test]
        public void StationaryMomentThenMovingAgainStaysActive()
        {
            var latch = new MoveOrderLatch();
            latch.Begin(0f);

            latch.Tick(0.95f, false);
            latch.Tick(0.99f, true);

            Assert.IsTrue(latch.IsActive);
            latch.Tick(1.5f, false);
            Assert.IsTrue(latch.IsActive, "the timer restarted at 0.99 s");
            latch.Tick(1.99f, false);
            Assert.IsFalse(latch.IsActive);
        }

        [Test]
        public void CancelEndsTheLatchAtOnce()
        {
            var latch = new MoveOrderLatch();
            latch.Begin(0f);

            latch.Cancel();

            Assert.IsFalse(latch.IsActive);
            latch.Tick(10f, false);
            Assert.IsFalse(latch.IsActive, "an inactive latch must not revive itself");
        }

        [Test]
        public void BeginAgainRestartsTheTimer()
        {
            var latch = new MoveOrderLatch();
            latch.Begin(0f);
            latch.Tick(5f, false);
            Assert.IsFalse(latch.IsActive);

            latch.Begin(10f);

            Assert.IsTrue(latch.IsActive);
            latch.Tick(10.9f, false);
            Assert.IsTrue(latch.IsActive, "the new order's own second has not elapsed");
        }
    }
}
