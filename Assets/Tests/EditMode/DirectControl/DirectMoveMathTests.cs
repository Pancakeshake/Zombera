using NUnit.Framework;
using UnityEngine;
using Zombera.Characters.DirectControl;

namespace Zombera.Tests.DirectControl
{
    public sealed class DirectMoveMathTests
    {
        private const float Tolerance = 0.0001f;

        private static void AssertVector(Vector3 expected, Vector3 actual)
        {
            Assert.That(actual.x, Is.EqualTo(expected.x).Within(Tolerance), "x");
            Assert.That(actual.y, Is.EqualTo(expected.y).Within(Tolerance), "y");
            Assert.That(actual.z, Is.EqualTo(expected.z).Within(Tolerance), "z");
        }

        [Test]
        public void CameraRelativeMove_NoInput_IsZero()
        {
            AssertVector(Vector3.zero, DirectMoveMath.CameraRelativeMove(Vector2.zero, Vector3.forward));
        }

        [Test]
        public void CameraRelativeMove_FacingWorldForward_UpMovesForward()
        {
            var move = DirectMoveMath.CameraRelativeMove(new Vector2(0f, 1f), new Vector3(0f, 0f, 1f));

            AssertVector(new Vector3(0f, 0f, 1f), move);
        }

        [Test]
        public void CameraRelativeMove_FacingWorldForward_RightMovesRight()
        {
            var move = DirectMoveMath.CameraRelativeMove(new Vector2(1f, 0f), new Vector3(0f, 0f, 1f));

            AssertVector(new Vector3(1f, 0f, 0f), move);
        }

        [Test]
        public void CameraRelativeMove_FacingPositiveX_MapsForwardAndRight()
        {
            var camera = new Vector3(1f, 0f, 0f);

            AssertVector(new Vector3(1f, 0f, 0f),
                DirectMoveMath.CameraRelativeMove(new Vector2(0f, 1f), camera));
            AssertVector(new Vector3(0f, 0f, -1f),
                DirectMoveMath.CameraRelativeMove(new Vector2(1f, 0f), camera));
        }

        [Test]
        public void CameraRelativeMove_FacingNegativeZ_UpMovesBack()
        {
            var move = DirectMoveMath.CameraRelativeMove(new Vector2(0f, 1f), new Vector3(0f, 0f, -1f));

            AssertVector(new Vector3(0f, 0f, -1f), move);
        }

        [Test]
        public void CameraRelativeMove_FacingNegativeX_MapsForwardAndRight()
        {
            var camera = new Vector3(-1f, 0f, 0f);

            AssertVector(new Vector3(-1f, 0f, 0f),
                DirectMoveMath.CameraRelativeMove(new Vector2(0f, 1f), camera));
            AssertVector(new Vector3(0f, 0f, 1f),
                DirectMoveMath.CameraRelativeMove(new Vector2(1f, 0f), camera));
        }

        [Test]
        public void CameraRelativeMove_DiagonalInput_IsClampedToUnitLength()
        {
            var move = DirectMoveMath.CameraRelativeMove(new Vector2(1f, 1f), Vector3.forward);

            Assert.That(move.magnitude, Is.EqualTo(1f).Within(Tolerance));
            Assert.That(move.x, Is.EqualTo(0.7071068f).Within(Tolerance));
            Assert.That(move.z, Is.EqualTo(0.7071068f).Within(Tolerance));
        }

        [Test]
        public void CameraRelativeMove_DegenerateCamera_FallsBackToWorldForward()
        {
            var move = DirectMoveMath.CameraRelativeMove(new Vector2(0f, 1f), Vector3.zero);

            AssertVector(new Vector3(0f, 0f, 1f), move);
        }

        [Test]
        public void CameraRelativeMove_VerticalOnlyCamera_UsesWorldForward()
        {
            var move = DirectMoveMath.CameraRelativeMove(new Vector2(0f, 1f), new Vector3(0f, 1f, 0f));

            AssertVector(new Vector3(0f, 0f, 1f), move);
        }

        [Test]
        public void CameraRelativeMove_UnnormalisedCameraForward_IsNormalised()
        {
            var move = DirectMoveMath.CameraRelativeMove(new Vector2(0f, 1f), new Vector3(0f, 0f, 10f));

            AssertVector(new Vector3(0f, 0f, 1f), move);
        }

        [Test]
        public void EaseVelocity_AcceleratesAtMostAccelerationTimesDeltaTime()
        {
            var eased = DirectMoveMath.EaseVelocity(Vector3.zero, new Vector3(10f, 0f, 0f), 5f, 1f);

            AssertVector(new Vector3(5f, 0f, 0f), eased);
        }

        [Test]
        public void EaseVelocity_SnapsToTargetWhenWithinStep()
        {
            var eased = DirectMoveMath.EaseVelocity(
                new Vector3(9f, 0f, 0f), new Vector3(10f, 0f, 0f), 5f, 1f);

            AssertVector(new Vector3(10f, 0f, 0f), eased);
        }

        [Test]
        public void EaseVelocity_ZeroDeltaTime_KeepsCurrent()
        {
            var current = new Vector3(1f, 2f, 3f);

            AssertVector(current, DirectMoveMath.EaseVelocity(current, Vector3.zero, 30f, 0f));
        }

        [Test]
        public void EaseVelocity_ZeroAcceleration_KeepsCurrent()
        {
            var current = new Vector3(1f, 0f, 0f);

            AssertVector(current, DirectMoveMath.EaseVelocity(current, new Vector3(5f, 0f, 0f), 0f, 1f));
        }

        [Test]
        public void EaseVelocity_NegativeAcceleration_KeepsCurrent()
        {
            var current = new Vector3(1f, 0f, 0f);

            AssertVector(current, DirectMoveMath.EaseVelocity(current, new Vector3(5f, 0f, 0f), -4f, 1f));
        }

        [Test]
        public void ClassifyDodge_StraightForward_IsForward()
        {
            Assert.That(
                DirectMoveMath.ClassifyDodge(new Vector3(0f, 0f, 1f), new Vector3(0f, 0f, 1f)),
                Is.EqualTo(DodgeDirection.Forward));
        }

        [Test]
        public void ClassifyDodge_StraightBack_IsBack()
        {
            Assert.That(
                DirectMoveMath.ClassifyDodge(new Vector3(0f, 0f, -1f), new Vector3(0f, 0f, 1f)),
                Is.EqualTo(DodgeDirection.Back));
        }

        [Test]
        public void ClassifyDodge_StraightLeft_IsLeft()
        {
            Assert.That(
                DirectMoveMath.ClassifyDodge(new Vector3(-1f, 0f, 0f), new Vector3(0f, 0f, 1f)),
                Is.EqualTo(DodgeDirection.Left));
        }

        [Test]
        public void ClassifyDodge_StraightRight_IsRight()
        {
            Assert.That(
                DirectMoveMath.ClassifyDodge(new Vector3(1f, 0f, 0f), new Vector3(0f, 0f, 1f)),
                Is.EqualTo(DodgeDirection.Right));
        }

        [Test]
        public void ClassifyDodge_ExactlyFortyFiveDegrees_IsForward()
        {
            var diagonal = new Vector3(1f, 0f, 1f).normalized;

            Assert.That(DirectMoveMath.ClassifyDodge(diagonal, new Vector3(0f, 0f, 1f)),
                Is.EqualTo(DodgeDirection.Forward));
        }

        [Test]
        public void ClassifyDodge_JustPastFortyFiveDegrees_IsRight()
        {
            var diagonal = new Vector3(2f, 0f, 1f).normalized;

            Assert.That(DirectMoveMath.ClassifyDodge(diagonal, new Vector3(0f, 0f, 1f)),
                Is.EqualTo(DodgeDirection.Right));
        }

        [Test]
        public void ClassifyDodge_ExactlyOneHundredAndThirtyFiveDegrees_IsBack()
        {
            var diagonal = new Vector3(1f, 0f, -1f).normalized;

            Assert.That(DirectMoveMath.ClassifyDodge(diagonal, new Vector3(0f, 0f, 1f)),
                Is.EqualTo(DodgeDirection.Back));
        }

        [Test]
        public void ClassifyDodge_ZeroDirection_FallsBackToBack()
        {
            Assert.That(
                DirectMoveMath.ClassifyDodge(Vector3.zero, new Vector3(0f, 0f, 1f)),
                Is.EqualTo(DodgeDirection.Back));
        }

        [Test]
        public void ClassifyDodge_DegenerateUnitForward_UsesWorldForward()
        {
            Assert.That(
                DirectMoveMath.ClassifyDodge(new Vector3(0f, 0f, 1f), Vector3.up),
                Is.EqualTo(DodgeDirection.Forward));
        }

        [Test]
        public void ResolveDodgeDirection_UsesMoveInputWhenPresent()
        {
            var resolved = DirectMoveMath.ResolveDodgeDirection(
                new Vector3(0f, 0f, 2f), new Vector3(1f, 0f, 0f));

            AssertVector(new Vector3(0f, 0f, 1f), resolved);
        }

        [Test]
        public void ResolveDodgeDirection_NoMoveInput_DodgesOppositeAim()
        {
            var resolved = DirectMoveMath.ResolveDodgeDirection(Vector3.zero, new Vector3(1f, 0f, 0f));

            AssertVector(new Vector3(-1f, 0f, 0f), resolved);
        }

        [Test]
        public void ResolveDodgeDirection_NoMoveAndNoAim_ReturnsWorldBack()
        {
            AssertVector(Vector3.back, DirectMoveMath.ResolveDodgeDirection(Vector3.zero, Vector3.zero));
        }

        [Test]
        public void ResolveDodgeDirection_FlattensVerticalInput()
        {
            var resolved = DirectMoveMath.ResolveDodgeDirection(
                new Vector3(0f, 5f, 0f), new Vector3(0f, 0f, 1f));

            AssertVector(new Vector3(0f, 0f, -1f), resolved);
        }
    }
}
