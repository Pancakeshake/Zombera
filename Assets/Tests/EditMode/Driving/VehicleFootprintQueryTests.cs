// VehicleFootprintQuery tests: oriented containment, padding and degenerate half extents.
using System;
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class VehicleFootprintQueryTests
    {
        [Test]
        public void InsideTheRectangle_IsContained()
        {
            Assert.That(Contains(0.5f, 1f, 0f), Is.True);
        }

        [Test]
        public void OutsideEveryAxis_IsNotContained()
        {
            Assert.That(Contains(3f, 0f, 0f), Is.False);
            Assert.That(Contains(0f, 4f, 0f), Is.False);
        }

        [Test]
        public void Padding_ExtendsBothHalfExtents()
        {
            Assert.That(Contains(1.2f, 0f, 0f), Is.False);
            Assert.That(Contains(1.2f, 0f, 0.3f), Is.True);
        }

        [Test]
        public void NegativePadding_CannotShrinkTheFootprint()
        {
            Assert.That(Contains(0f, 2f, -1f), Is.True);
        }

        [Test]
        public void RotatedRectangle_UsesForwardAndRightAxes()
        {
            var quarterTurn = MathF.PI * 0.5f;

            Assert.That(Contains(0f, 2f, 0f, quarterTurn), Is.False);
            Assert.That(Contains(2f, 0f, 0f, quarterTurn), Is.True);
        }

        [Test]
        public void BoundaryCountsAsInside()
        {
            Assert.That(Contains(1f, 2f, 0f), Is.True);
        }

        private static bool Contains(float pointX, float pointZ, float padding)
        {
            return Contains(pointX, pointZ, padding, 0f);
        }

        private static bool Contains(float pointX, float pointZ, float padding, float yaw)
        {
            return VehicleFootprintQuery.Contains(pointX, pointZ, 0f, 0f, yaw, 1f, 2f, padding);
        }
    }
}
