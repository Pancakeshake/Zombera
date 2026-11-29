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

        [Test]
        public void Swept_BodyBetweenTwoPoses_IsHitAtAnySpeed()
        {
            // 40 m/s at the 8-step cap (0.16 s) moves 6.4 m: the body at z=3 is outside both 2 m poses.
            Assert.That(Contains(0f, 3f, 0f), Is.False);
            Assert.That(VehicleFootprintQuery.Contains(0f, 3f, 0f, 6.4f, 0f, 1f, 2f, 0f), Is.False);
            Assert.That(Swept(0f, 3f, 0f, 6.4f), Is.True);
            Assert.That(Swept(0f, 3f, 0f, 400f), Is.True);
        }

        [Test]
        public void Swept_BodyBesideOrBeyondThePath_IsMissed()
        {
            Assert.That(Swept(1.5f, 3f, 0f, 6.4f), Is.False, "beside the lane");
            Assert.That(Swept(0f, 8.5f, 0f, 6.4f), Is.False, "past the end pose");
            Assert.That(Swept(0f, -2.5f, 0f, 6.4f), Is.False, "behind the start pose");
        }

        [Test]
        public void Swept_ZeroMove_MatchesContains()
        {
            for (var x = -3f; x <= 3f; x += 0.25f)
            {
                for (var z = -3f; z <= 3f; z += 0.25f)
                {
                    var swept = VehicleFootprintQuery.SweptContains(x, z, 0.5f, -0.5f, 0.5f, -0.5f, 0.7f, 1f, 2f, 0.2f);
                    var still = VehicleFootprintQuery.Contains(x, z, 0.5f, -0.5f, 0.7f, 1f, 2f, 0.2f);
                    Assert.That(swept, Is.EqualTo(still), $"({x}, {z})");
                }
            }
        }

        [Test]
        public void Swept_DiagonalMoveAtQuarterTurn_UsesTheCarAxes()
        {
            // Facing +X, the car slides 10 m along +X: a body at x=5 on the centreline is crossed, one 1.5 m to the side is not.
            var quarterTurn = MathF.PI * 0.5f;
            Assert.That(VehicleFootprintQuery.SweptContains(5f, 0f, 0f, 0f, 10f, 0f, quarterTurn, 1f, 2f, 0f), Is.True);
            Assert.That(VehicleFootprintQuery.SweptContains(5f, 1.5f, 0f, 0f, 10f, 0f, quarterTurn, 1f, 2f, 0f), Is.False);
        }

        private static bool Swept(float pointX, float pointZ, float fromZ, float toZ)
        {
            return VehicleFootprintQuery.SweptContains(pointX, pointZ, 0f, fromZ, 0f, toZ, 0f, 1f, 2f, 0f);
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
