// VehicleFootprint tests: bounds to half extents, the left-hand-drive seat offset and minimum clamping.
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class VehicleFootprintTests
    {
        [Test]
        public void FromBounds_DerivesHalfExtentsAndSeatOffsets()
        {
            var footprint = VehicleFootprint.FromBounds(2f, 1.5f, 4f);

            Assert.That(footprint.HalfWidth, Is.EqualTo(1f).Within(1e-5f));
            Assert.That(footprint.HalfLength, Is.EqualTo(2f).Within(1e-5f));
            Assert.That(footprint.Height, Is.EqualTo(1.5f).Within(1e-5f));
            Assert.That(footprint.SeatForward, Is.EqualTo(0.2f).Within(1e-5f));
            Assert.That(footprint.SeatHeight, Is.EqualTo(0.525f).Within(1e-5f));
        }

        [Test]
        public void FromBounds_PlacesTheSeatOnTheLeftSide()
        {
            var footprint = VehicleFootprint.FromBounds(2f, 1.5f, 4f);

            Assert.That(footprint.SeatRight, Is.EqualTo(-0.44f).Within(1e-5f));
            Assert.That(footprint.SeatRight, Is.LessThan(0f));
        }

        [Test]
        public void FromBounds_ClampsEveryDimensionToHalfAMetre()
        {
            var footprint = VehicleFootprint.FromBounds(0.1f, 0.2f, 0.3f);

            Assert.That(footprint.HalfWidth, Is.EqualTo(0.25f).Within(1e-5f));
            Assert.That(footprint.HalfLength, Is.EqualTo(0.25f).Within(1e-5f));
            Assert.That(footprint.Height, Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(footprint.SeatForward, Is.EqualTo(0.025f).Within(1e-5f));
            Assert.That(footprint.SeatRight, Is.EqualTo(-0.11f).Within(1e-5f));
            Assert.That(footprint.SeatHeight, Is.EqualTo(0.175f).Within(1e-5f));
        }
    }
}
