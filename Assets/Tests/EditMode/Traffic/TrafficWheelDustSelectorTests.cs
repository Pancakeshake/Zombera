using NUnit.Framework;
using UnityEngine;
using Zombera.World.Traffic;

namespace Zombera.Tests.Traffic
{
    /// <summary>
    ///     Pure wheel-dust rules: nearest-N selection, the speed gate, degenerate set sizes, the
    ///     release-once latch and the per-car acquire retry. No scene, prefab or VFX backend is needed.
    /// </summary>
    [TestFixture]
    public sealed class TrafficWheelDustSelectorTests
    {
        private const float MinimumSpeed = 0.5f;

        private static Vector3[] Positions()
        {
            return new[]
            {
                new Vector3(30f, 0f, 0f),
                new Vector3(5f, 0f, 0f),
                new Vector3(12f, 0f, 0f),
                new Vector3(4f, 0f, 20f)
            };
        }

        [Test]
        public void SelectNearestPicksTheClosestMovingCarsNearestFirst()
        {
            var positions = Positions();
            var speeds = new[] { 5f, 5f, 5f, 5f };
            var destination = new int[4];

            var count = TrafficWheelDustSelector.SelectNearest(positions, speeds, positions.Length,
                Vector3.zero, 2, MinimumSpeed, destination);

            Assert.That(count, Is.EqualTo(2));
            CollectionAssert.AreEqual(new[] { 1, 2 }, new[] { destination[0], destination[1] });
        }

        [Test]
        public void SelectNearestSkipsCarsAtOrBelowTheSpeedThreshold()
        {
            var positions = new[] { new Vector3(1f, 0f, 0f), new Vector3(2f, 0f, 0f), new Vector3(3f, 0f, 0f) };
            var speeds = new[] { 0.2f, MinimumSpeed, 0.6f };
            var destination = new int[3];

            var count = TrafficWheelDustSelector.SelectNearest(positions, speeds, positions.Length,
                Vector3.zero, 3, MinimumSpeed, destination);

            Assert.That(count, Is.EqualTo(1), "only the car strictly above the threshold is moving");
            Assert.That(destination[0], Is.EqualTo(2));
        }

        [Test]
        public void SelectNearestReturnsEveryCarWhenFewerThanNAreMoving()
        {
            var positions = new[] { new Vector3(10f, 0f, 0f), new Vector3(2f, 0f, 0f) };
            var speeds = new[] { 5f, 5f };
            var destination = new int[4];

            var count = TrafficWheelDustSelector.SelectNearest(positions, speeds, positions.Length,
                Vector3.zero, 4, MinimumSpeed, destination);

            Assert.That(count, Is.EqualTo(2));
            CollectionAssert.AreEqual(new[] { 1, 0 }, new[] { destination[0], destination[1] });
        }

        [Test]
        public void SelectNearestWithinDistanceNeverPicksACarBeyondTheLimit()
        {
            var positions = new[] { new Vector3(0f, 0f, 56f) };
            var speeds = new[] { 5f };
            var destination = new int[1];

            var count = TrafficWheelDustSelector.SelectNearestWithinDistance(positions, speeds,
                positions.Length, Vector3.zero, 1, MinimumSpeed, 55f, destination);

            Assert.That(count, Is.EqualTo(0), "the only moving car is 1 m past the cut");
        }

        [Test]
        public void SelectNearestWithinDistanceKeepsACarInsideTheLimit()
        {
            var positions = new[] { new Vector3(0f, 0f, 54f), new Vector3(0f, 0f, 56f) };
            var speeds = new[] { 5f, 5f };
            var destination = new int[2];

            var count = TrafficWheelDustSelector.SelectNearestWithinDistance(positions, speeds,
                positions.Length, Vector3.zero, 2, MinimumSpeed, 55f, destination);

            Assert.That(count, Is.EqualTo(1));
            Assert.That(destination[0], Is.EqualTo(0));
        }

        [Test]
        public void SelectNearestWithinDistanceIncludesTheBoundaryAndMeasuresHeight()
        {
            var positions = new[]
            {
                new Vector3(0f, 0f, 55f),
                new Vector3(40f, 50f, 0f)
            };
            var speeds = new[] { 5f, 5f };
            var destination = new int[2];

            var count = TrafficWheelDustSelector.SelectNearestWithinDistance(positions, speeds,
                positions.Length, Vector3.zero, 2, MinimumSpeed, 55f, destination);

            Assert.That(count, Is.EqualTo(1), "exactly 55 m is inside; 40 m across and 50 m up is 64 m");
            Assert.That(destination[0], Is.EqualTo(0));
        }

        [Test]
        public void ZeroCarsRequestedSelectsNone()
        {
            var positions = Positions();
            var speeds = new[] { 5f, 5f, 5f, 5f };
            var destination = new int[4];

            var count = TrafficWheelDustSelector.SelectNearest(positions, speeds, positions.Length,
                Vector3.zero, 0, MinimumSpeed, destination);

            Assert.That(count, Is.EqualTo(0));
        }

        [Test]
        public void ACarDroppedFromTheSetIsReleasedExactlyOnce()
        {
            var handles = new bool[3];
            var releaseCounts = new int[3];
            var frames = new[] { new[] { 0, 1 }, new[] { 1 }, new[] { 1 } };

            foreach (var frame in frames)
            {
                for (var car = 0; car < handles.Length; car++)
                    if (System.Array.IndexOf(frame, car) >= 0) handles[car] = true;

                for (var car = 0; car < handles.Length; car++)
                {
                    var selected = System.Array.IndexOf(frame, car) >= 0;
                    if (!TrafficWheelDustSelector.ShouldRelease(handles[car], selected)) continue;
                    handles[car] = false; // what ReleaseWheelDust does to the agent latch
                    releaseCounts[car]++;
                }
            }

            CollectionAssert.AreEqual(new[] { 1, 0, 0 }, releaseCounts,
                "only the car that left the set is released, and only on the frame it left");
        }

        [Test]
        public void AnUnlatchedCarPastItsRetryTimeMayAcquire()
        {
            Assert.That(TrafficWheelDustSelector.ShouldAttemptAcquire(false, 10f, 9.5f), Is.True);
        }

        [Test]
        public void AnUnlatchedCarBeforeItsRetryTimeDoesNotAcquire()
        {
            Assert.That(TrafficWheelDustSelector.ShouldAttemptAcquire(false, 10f, 10.5f), Is.False);
        }

        [Test]
        public void ALatchedCarNeverAcquiresAgain()
        {
            Assert.That(TrafficWheelDustSelector.ShouldAttemptAcquire(true, 100f, 0f), Is.False);
        }

        [Test]
        public void RateIsZeroAtStandstillOneAtTheFullRateSpeedAndClamped()
        {
            Assert.That(TrafficWheelDustSelector.RateForSpeed(0f, 13f), Is.EqualTo(0f));
            Assert.That(TrafficWheelDustSelector.RateForSpeed(6.5f, 13f), Is.EqualTo(0.5f));
            Assert.That(TrafficWheelDustSelector.RateForSpeed(20f, 13f), Is.EqualTo(1f));
        }
    }
}
