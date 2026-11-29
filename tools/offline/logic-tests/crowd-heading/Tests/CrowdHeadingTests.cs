using System;
using NUnit.Framework;

namespace Zombera.LogicTests.Traffic
{
    /// <summary>
    ///     Regression coverage for coupled crowd facing. The source capture's fifth sample value is
    ///     radians, but the producer used to rebuild yaw from displacement and zeroed it when stopped.
    /// </summary>
    public sealed class CrowdHeadingTests
    {
        [Test]
        public void CapturedHeadingIsKeptWhenVelocityIsZero()
        {
            Assert.That(CrowdHeading.Resolve(1.25f, 0f, 0f, 0f), Is.EqualTo(1.25f));
        }

        [Test]
        public void FourValueCaptureStillFallsBackToZeroAtZeroVelocity()
        {
            Assert.That(CrowdHeading.Resolve(float.NaN, 0f, 0f, 0f), Is.EqualTo(0f));
        }

        [Test]
        public void InterpolationCrossesThePositivePiSeamTheShortWay()
        {
            var yaw = CrowdHeading.Interpolate(MathF.PI - 0.1f, -MathF.PI + 0.1f, 0.5f);
            Assert.That(MathF.Abs(MathF.Abs(yaw) - MathF.PI), Is.LessThan(1e-4f));
        }

        [Test]
        public void InterpolationCrossesTheNegativePiSeamTheShortWay()
        {
            var yaw = CrowdHeading.Interpolate(-MathF.PI + 0.1f, MathF.PI - 0.1f, 0.5f);
            Assert.That(MathF.Abs(MathF.Abs(yaw) - MathF.PI), Is.LessThan(1e-4f));
        }
    }
}
