// VehicleExitPlanner tests: driver door first, then passenger, then behind, rotated by yaw.
using System;
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class VehicleExitPlannerTests
    {
        private static readonly VehicleFootprint Footprint = VehicleFootprint.FromBounds(2f, 1.5f, 4f);
        private const float Clearance = 0.9f;

        [Test]
        public void Plan_YawZero_OrdersDriverPassengerThenRear()
        {
            var points = new float[6];

            var count = VehicleExitPlanner.Plan(10f, 20f, 0f, in Footprint, Clearance, points);

            Assert.That(count, Is.EqualTo(3));
            AssertPoint(points, 0, 8.1f, 20.2f);
            AssertPoint(points, 1, 11.9f, 20.2f);
            AssertPoint(points, 2, 10f, 17.1f);
        }

        [Test]
        public void Plan_QuarterTurn_RotatesTheCandidatesWithTheCar()
        {
            var points = new float[6];

            var count = VehicleExitPlanner.Plan(10f, 20f, MathF.PI * 0.5f, in Footprint, Clearance, points);

            Assert.That(count, Is.EqualTo(3));
            AssertPoint(points, 0, 10.2f, 21.9f);
            AssertPoint(points, 1, 10.2f, 18.1f);
            AssertPoint(points, 2, 7.1f, 20f);
        }

        [Test]
        public void DriverDoor_ReturnsTheFirstCandidate()
        {
            var points = new float[6];
            VehicleExitPlanner.Plan(10f, 20f, 0f, in Footprint, Clearance, points);

            VehicleExitPlanner.DriverDoor(10f, 20f, 0f, in Footprint, Clearance, out var x, out var z);

            Assert.That(x, Is.EqualTo(points[0]).Within(1e-5f));
            Assert.That(z, Is.EqualTo(points[1]).Within(1e-5f));
        }

        [Test]
        public void Plan_ShortSpan_WritesOnlyCompletePairs()
        {
            var points = new float[4];

            var count = VehicleExitPlanner.Plan(0f, 0f, 0f, in Footprint, Clearance, points);

            Assert.That(count, Is.EqualTo(2));
            AssertPoint(points, 1, 1.9f, 0.2f);
        }

        private static void AssertPoint(float[] points, int index, float expectedX, float expectedZ)
        {
            Assert.That(points[index * 2], Is.EqualTo(expectedX).Within(1e-4f));
            Assert.That(points[(index * 2) + 1], Is.EqualTo(expectedZ).Within(1e-4f));
        }
    }
}
