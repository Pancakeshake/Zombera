// ApplyImpact tests: head-on restitution, glancing tangential speed and moving-away no-ops.
using System;
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class ApplyImpactTests
    {
        [Test]
        public void HeadOnIntoWall_ReturnsTwentyAndLeavesRestitutionBounce()
        {
            var state = new VehicleState { ForwardSpeed = 20f };

            var impact = VehicleKinematics.ApplyImpact(ref state, 0f, -1f, 0.1f);

            Assert.That(impact, Is.EqualTo(20f).Within(1e-5f));
            Assert.That(state.ForwardSpeed, Is.EqualTo(-2f).Within(1e-5f));
            Assert.That(MathF.Abs(state.LateralSpeed), Is.LessThan(1e-5f));
            Assert.That(state.X, Is.EqualTo(0f));
            Assert.That(state.Z, Is.EqualTo(0f));
        }

        [Test]
        public void GlancingHit_KeepsTheTangentialSpeed()
        {
            var state = new VehicleState { ForwardSpeed = 10f, LateralSpeed = 10f };

            var impact = VehicleKinematics.ApplyImpact(ref state, 0f, -1f, 0.1f);

            Assert.That(impact, Is.EqualTo(10f).Within(1e-5f));
            Assert.That(state.ForwardSpeed, Is.EqualTo(-1f).Within(1e-5f));
            Assert.That(state.LateralSpeed, Is.EqualTo(10f).Within(1e-5f));
        }

        [Test]
        public void MovingAwayFromTheNormal_ReturnsZeroAndChangesNothing()
        {
            var state = new VehicleState { ForwardSpeed = -5f, Yaw = 0.3f };
            var beforeForward = state.ForwardSpeed;
            var beforeLateral = state.LateralSpeed;
            var beforeX = state.X;
            var beforeZ = state.Z;

            var impact = VehicleKinematics.ApplyImpact(ref state, 0f, -1f, 0.1f);

            Assert.That(impact, Is.EqualTo(0f));
            Assert.That(state.ForwardSpeed, Is.EqualTo(beforeForward));
            Assert.That(state.LateralSpeed, Is.EqualTo(beforeLateral));
            Assert.That(state.X, Is.EqualTo(beforeX));
            Assert.That(state.Z, Is.EqualTo(beforeZ));
        }
    }
}
