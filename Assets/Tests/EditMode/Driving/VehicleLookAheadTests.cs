// VehicleLookAhead tests: velocity lead capped at the max distance and smoothing-factor bounds.
using System;
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class VehicleLookAheadTests
    {
        [Test]
        public void Anchor_ClampsTheLeadToMaxDistance()
        {
            VehicleLookAhead.Anchor(10f, 20f, 3f, 4f, 1f, 2f, out var x, out var z);

            Assert.That(x, Is.EqualTo(11.2f).Within(1e-4f));
            Assert.That(z, Is.EqualTo(21.6f).Within(1e-4f));
        }

        [Test]
        public void Anchor_BelowTheCap_KeepsTheFullVelocityLead()
        {
            VehicleLookAhead.Anchor(10f, 20f, 3f, 4f, 0.5f, 10f, out var x, out var z);

            Assert.That(x, Is.EqualTo(11.5f).Within(1e-4f));
            Assert.That(z, Is.EqualTo(22f).Within(1e-4f));
        }

        [Test]
        public void Anchor_ZeroDistance_ReturnsTheCarPosition()
        {
            VehicleLookAhead.Anchor(1f, 2f, 30f, -30f, 1f, 0f, out var x, out var z);

            Assert.That(x, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(z, Is.EqualTo(2f).Within(1e-4f));
        }

        [Test]
        public void SmoothFactor_NonPositiveTimeConstant_Snaps()
        {
            Assert.That(VehicleLookAhead.SmoothFactor(0.02f, 0f), Is.EqualTo(1f));
            Assert.That(VehicleLookAhead.SmoothFactor(0.02f, -1f), Is.EqualTo(1f));
        }

        [Test]
        public void SmoothFactor_OneTimeConstant_IsOneMinusInverseE()
        {
            var factor = VehicleLookAhead.SmoothFactor(0.25f, 0.25f);

            Assert.That(factor, Is.EqualTo(1f - MathF.Exp(-1f)).Within(1e-5f));
        }

        [Test]
        public void SmoothFactor_StaysWithinBounds()
        {
            Assert.That(VehicleLookAhead.SmoothFactor(0f, 0.2f), Is.EqualTo(0f));

            var settled = VehicleLookAhead.SmoothFactor(100f, 0.2f);

            Assert.That(settled, Is.InRange(0f, 1f));
            Assert.That(settled, Is.GreaterThan(0.999f));
        }
    }
}
