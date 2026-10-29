using NUnit.Framework;
using UnityEngine;
using Zombera.Characters.DirectControl;

namespace Zombera.Tests.DirectControl
{
    public sealed class DirectFacingMathTests
    {
        private const float Tolerance = 0.01f;

        private static Vector3 ForwardFromYawPitch(float yawDegrees, float pitchDegrees)
        {
            var yaw = yawDegrees * Mathf.Deg2Rad;
            var pitch = pitchDegrees * Mathf.Deg2Rad;
            return new Vector3(
                Mathf.Sin(yaw) * Mathf.Cos(pitch),
                Mathf.Sin(pitch),
                Mathf.Cos(yaw) * Mathf.Cos(pitch));
        }

        private static Vector3 FlatFromYaw(float yawDegrees)
        {
            var yaw = yawDegrees * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw));
        }

        [TestCase(0f, -30f)]
        [TestCase(90f, -30f)]
        [TestCase(180f, -30f)]
        [TestCase(-135f, -30f)]
        [TestCase(0f, 60f)]
        [TestCase(90f, 60f)]
        [TestCase(180f, 60f)]
        [TestCase(-135f, 60f)]
        public void TryFlattenCameraForward_PitchedCamera_YawMatchesCameraYaw(float yaw, float pitch)
        {
            var forward = ForwardFromYawPitch(yaw, pitch);

            var succeeded = DirectFacingMath.TryFlattenCameraForward(forward, Vector3.up, out var flat);

            Assert.That(succeeded, Is.True, "flattened");
            Assert.That(flat.y, Is.EqualTo(0f).Within(0.0001f), "y");
            Assert.That(Mathf.DeltaAngle(yaw, DirectFacingMath.YawDegrees(flat)),
                Is.EqualTo(0f).Within(Tolerance), "yaw");
        }

        [Test]
        public void TryFlattenCameraForward_StraightDown_UsesCameraUp()
        {
            var succeeded = DirectFacingMath.TryFlattenCameraForward(
                Vector3.down, new Vector3(0f, 0f, 1f), out var flat);

            Assert.That(succeeded, Is.True);
            Assert.That(flat.x, Is.EqualTo(0f).Within(0.0001f));
            Assert.That(flat.z, Is.EqualTo(1f).Within(0.0001f));
        }

        [Test]
        public void TryFlattenCameraForward_BothVertical_ReturnsFalse()
        {
            var succeeded = DirectFacingMath.TryFlattenCameraForward(Vector3.down, Vector3.up, out var flat);

            Assert.That(succeeded, Is.False);
            Assert.That(flat, Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void StepYaw_MovesAtMostSpeedTimesDeltaTime()
        {
            var stepped = DirectFacingMath.StepYaw(0f, 90f, 100f, 0.5f);

            Assert.That(stepped, Is.EqualTo(50f).Within(0.0001f));
        }

        [Test]
        public void StepYaw_ArrivesExactly()
        {
            var stepped = DirectFacingMath.StepYaw(179f, 180f, 100f, 1f);

            Assert.That(stepped, Is.EqualTo(180f).Within(0.0001f));
        }

        [Test]
        public void StepYaw_CrossesHalfTurnTheShortWay()
        {
            var stepped = DirectFacingMath.StepYaw(170f, -170f, 20f, 1f);

            Assert.That(Mathf.DeltaAngle(170f, stepped), Is.EqualTo(20f).Within(0.001f), "short way");
            Assert.That(stepped, Is.EqualTo(190f).Within(0.001f), "not -340");
        }

        [Test]
        public void StepYaw_ZeroDeltaTime_KeepsCurrent()
        {
            var stepped = DirectFacingMath.StepYaw(37f, 180f, 540f, 0f);

            Assert.That(stepped, Is.EqualTo(37f).Within(0.0001f));
        }

        [Test]
        public void StepYaw_NegativeSpeed_KeepsCurrent()
        {
            var stepped = DirectFacingMath.StepYaw(37f, 180f, -540f, 1f);

            Assert.That(stepped, Is.EqualTo(37f).Within(0.0001f));
        }

        [Test]
        public void StepYaw_SixtyFpsOrbitThenHold_TurnsSmoothlyWithoutOvershoot()
        {
            const float dt = 1f / 60f;
            const float turnSpeed = 540f;
            const float maxStepPerFrame = turnSpeed * dt;

            var orbitFrames = Mathf.RoundToInt(0.5f / dt);
            var unitYaw = 0f;
            var largestStep = 0f;
            var overshot = false;

            for (var frame = 1; frame <= orbitFrames; frame++)
            {
                var cameraYaw = 180f * frame / orbitFrames;
                var targetYaw = DirectFacingMath.YawDegrees(FlatFromYaw(cameraYaw));
                var nextYaw = DirectFacingMath.StepYaw(unitYaw, targetYaw, turnSpeed, dt);

                largestStep = Mathf.Max(largestStep, Mathf.Abs(Mathf.DeltaAngle(unitYaw, nextYaw)));
                if (Mathf.DeltaAngle(targetYaw, nextYaw) > 0.001f) overshot = true;
                unitYaw = nextYaw;
            }

            Assert.That(overshot, Is.False, "overshoot");
            Assert.That(largestStep, Is.LessThanOrEqualTo(maxStepPerFrame + 0.001f), "degrees per frame");

            var holdFrames = Mathf.RoundToInt(0.6f / dt);
            for (var frame = 0; frame < holdFrames; frame++)
            {
                var targetYaw = DirectFacingMath.YawDegrees(FlatFromYaw(180f));
                unitYaw = DirectFacingMath.StepYaw(unitYaw, targetYaw, turnSpeed, dt);
            }

            Assert.That(Mathf.Abs(Mathf.DeltaAngle(unitYaw, 180f)), Is.LessThanOrEqualTo(0.5f));
        }

        [Test]
        public void ChooseSource_FirearmAimingWithCursor_IsCursorAim()
        {
            Assert.That(
                DirectFacingMath.ChooseSource(true, true, true, true, true),
                Is.EqualTo(DirectFacingSource.CursorAim));
        }

        [Test]
        public void ChooseSource_BlockHeldWithCursor_IsCursorAim()
        {
            Assert.That(
                DirectFacingMath.ChooseSource(false, true, true, true, true),
                Is.EqualTo(DirectFacingSource.CursorAim));
        }

        [Test]
        public void ChooseSource_FirearmWithoutCursor_FallsThroughToCamera()
        {
            Assert.That(
                DirectFacingMath.ChooseSource(true, false, false, false, true),
                Is.EqualTo(DirectFacingSource.CameraForward));
        }

        [Test]
        public void ChooseSource_HeldCombatTargetOutranksCamera_IsCombatTarget()
        {
            Assert.That(
                DirectFacingMath.ChooseSource(false, false, true, true, true),
                Is.EqualTo(DirectFacingSource.CombatTarget));
        }

        [Test]
        public void ChooseSource_CameraWithoutCombat_IsCameraForward()
        {
            Assert.That(
                DirectFacingMath.ChooseSource(false, false, false, false, true),
                Is.EqualTo(DirectFacingSource.CameraForward));
        }

        [Test]
        public void ChooseSource_NoCameraButCursor_IsCursorAim()
        {
            Assert.That(
                DirectFacingMath.ChooseSource(false, false, false, true, false),
                Is.EqualTo(DirectFacingSource.CursorAim));
        }

        [Test]
        public void ChooseSource_NothingAvailable_IsNone()
        {
            Assert.That(
                DirectFacingMath.ChooseSource(false, false, false, false, false),
                Is.EqualTo(DirectFacingSource.None));
        }

        [Test]
        public void ChooseSource_Idle_IsCameraForward()
        {
            // Facing is independent of movement by design: this function takes no velocity.
            Assert.That(
                DirectFacingMath.ChooseSource(false, false, false, false, true),
                Is.EqualTo(DirectFacingSource.CameraForward));
        }

        [Test]
        public void ChooseSource_Moving_IsCameraForward()
        {
            // Same inputs as the idle case: holding W changes movement, never the facing source.
            Assert.That(
                DirectFacingMath.ChooseSource(false, false, false, false, true),
                Is.EqualTo(DirectFacingSource.CameraForward));
        }
    }
}
