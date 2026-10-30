// VehicleCandidatePicker tests: oriented-rectangle distance, reach cutoff, ties and empty input.
using System;
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class VehicleCandidatePickerTests
    {
        [Test]
        public void InsideTheRectangle_IsZeroDistance()
        {
            var index = Pick(0.5f, 1f, 0f, 0f, 0f, 100f, out var distance);

            Assert.That(index, Is.EqualTo(0));
            Assert.That(distance, Is.EqualTo(0f));
        }

        [Test]
        public void OutsideTheRectangle_MeasuresToTheNearestEdge()
        {
            var index = Pick(3f, 0f, 0f, 0f, 0f, 100f, out var distance);

            Assert.That(index, Is.EqualTo(0));
            Assert.That(distance, Is.EqualTo(2f).Within(1e-5f));
        }

        [Test]
        public void BeyondReach_ReturnsMinusOne()
        {
            var index = Pick(3f, 0f, 0f, 0f, 0f, 1.9f, out var distance);

            Assert.That(index, Is.EqualTo(-1));
            Assert.That(distance, Is.EqualTo(float.PositiveInfinity));
        }

        [Test]
        public void RotatedRectangle_UsesTheCarAxes()
        {
            var index = Pick(0f, 3f, 0f, 0f, MathF.PI * 0.5f, 100f, out var distance);

            Assert.That(index, Is.EqualTo(0));
            Assert.That(distance, Is.EqualTo(2f).Within(1e-5f));
        }

        [Test]
        public void SeveralCars_ReturnsTheNearestIndex()
        {
            var index = VehicleCandidatePicker.PickNearest(
                0f,
                1f,
                new[] { 10f, 0f, 0f },
                new[] { 0f, 0f, 20f },
                new[] { 0f, 0f, 0f },
                new[] { 1f, 1f, 1f },
                new[] { 2f, 2f, 2f },
                3,
                100f,
                out var distance);

            Assert.That(index, Is.EqualTo(1));
            Assert.That(distance, Is.EqualTo(0f));
        }

        [Test]
        public void EqualDistances_ReturnTheLowerIndex()
        {
            var index = VehicleCandidatePicker.PickNearest(
                0f,
                0f,
                new[] { 5f, -5f },
                new[] { 0f, 0f },
                new[] { 0f, 0f },
                new[] { 1f, 1f },
                new[] { 2f, 2f },
                2,
                100f,
                out var distance);

            Assert.That(index, Is.EqualTo(0));
            Assert.That(distance, Is.EqualTo(4f).Within(1e-5f));
        }

        [Test]
        public void ZeroCount_ReturnsMinusOne()
        {
            var index = VehicleCandidatePicker.PickNearest(
                0f,
                0f,
                new[] { 0f },
                new[] { 0f },
                new[] { 0f },
                new[] { 1f },
                new[] { 2f },
                0,
                100f,
                out var distance);

            Assert.That(index, Is.EqualTo(-1));
            Assert.That(distance, Is.EqualTo(float.PositiveInfinity));
        }

        private static int Pick(
            float actorX,
            float actorZ,
            float carX,
            float carZ,
            float yaw,
            float reach,
            out float distance)
        {
            return VehicleCandidatePicker.PickNearest(
                actorX,
                actorZ,
                new[] { carX },
                new[] { carZ },
                new[] { yaw },
                new[] { 1f },
                new[] { 2f },
                1,
                reach,
                out distance);
        }
    }
}
