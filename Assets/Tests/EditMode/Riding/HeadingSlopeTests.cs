// HeadingSlope tests: flat, uphill, downhill, sidehill, scale-invariance and a degenerate normal.
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class HeadingSlopeTests
    {
        private const float DegreesToRadians = 0.017453292f;

        [Test]
        public void FlatGround_IsZeroForEveryHeading()
        {
            Assert.That(HeadingSlope.Degrees(0f, 1f, 0f, 0f), Is.EqualTo(0f).Within(1e-4f));
            Assert.That(HeadingSlope.Degrees(0f, 1f, 0f, 90f), Is.EqualTo(0f).Within(1e-4f));
            Assert.That(HeadingSlope.Degrees(0f, 1f, 0f, 217f), Is.EqualTo(0f).Within(1e-4f));
        }

        [Test]
        public void Uphill_IsTheSlopeAlongTheHeading()
        {
            // A 30-degree slope rising toward -X; heading -X is yaw 270.
            var normalY = (float)System.Math.Cos(30f * DegreesToRadians);
            var normalX = (float)System.Math.Sin(30f * DegreesToRadians);

            Assert.That(HeadingSlope.Degrees(normalX, normalY, 0f, 270f), Is.EqualTo(30f).Within(1e-3f));
        }

        [Test]
        public void Downhill_IsTheSameAbsoluteAngle()
        {
            var normalY = (float)System.Math.Cos(30f * DegreesToRadians);
            var normalX = (float)System.Math.Sin(30f * DegreesToRadians);

            Assert.That(HeadingSlope.Degrees(normalX, normalY, 0f, 90f), Is.EqualTo(30f).Within(1e-3f));
        }

        [Test]
        public void Sidehill_AlongTheContour_IsZero()
        {
            // The same 30-degree slope, walked along +Z or -Z, is flat underfoot.
            var normalY = (float)System.Math.Cos(30f * DegreesToRadians);
            var normalX = (float)System.Math.Sin(30f * DegreesToRadians);

            Assert.That(HeadingSlope.Degrees(normalX, normalY, 0f, 0f), Is.EqualTo(0f).Within(1e-3f));
            Assert.That(HeadingSlope.Degrees(normalX, normalY, 0f, 180f), Is.EqualTo(0f).Within(1e-3f));
        }

        [Test]
        public void Sidehill_IsLessThanTheSteepestSlope()
        {
            var normalY = (float)System.Math.Cos(30f * DegreesToRadians);
            var normalX = (float)System.Math.Sin(30f * DegreesToRadians);
            var halfTurn = HeadingSlope.Degrees(normalX, normalY, 0f, 247.5f);

            Assert.That(halfTurn, Is.GreaterThan(0f).And.LessThan(30f));
        }

        [Test]
        public void UnnormalizedNormal_ReadsTheSameAngle()
        {
            var normalY = (float)System.Math.Cos(40f * DegreesToRadians);
            var normalX = (float)System.Math.Sin(40f * DegreesToRadians);

            var unit = HeadingSlope.Degrees(normalX, normalY, 0f, 270f);
            var scaled = HeadingSlope.Degrees(normalX * 7f, normalY * 7f, 0f, 270f);

            Assert.That(scaled, Is.EqualTo(unit).Within(1e-4f));
        }

        [Test]
        public void DegenerateNormal_ReadsZero()
        {
            Assert.That(HeadingSlope.Degrees(0f, 0f, 0f, 37f), Is.EqualTo(0f));
            Assert.That(HeadingSlope.Degrees(0f, 0f, 0f, 0f), Is.EqualTo(0f));
        }
    }
}
