// Kinematics tests: top speed, acceleration, braking, coasting, steering, handbrake, Advance and determinism.
using System;
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class VehicleKinematicsTests
    {
        private const float Dt = VehicleKinematics.FixedStep;

        private readonly DrivingTuning _drivingTuning = new DrivingTuning();

        [TestCase(1f)]
        [TestCase(100f)]
        public void FullThrottle_ReachesButNeverExceedsTheEffectiveTopSpeed(float level)
        {
            var tuning = VehicleTuning.Sedan();
            var fx = DrivingSkillEffects.From(level, _drivingTuning);
            var effectiveTop = tuning.MaxForwardSpeed * fx.TopSpeedMultiplier;
            var state = new VehicleState();
            var input = new VehicleInput { Throttle = 1f };
            var observedMax = 0f;

            for (var i = 0; i < 3000; i++)
            {
                VehicleKinematics.Step(ref state, in input, tuning, in fx, Dt);
                observedMax = MathF.Max(observedMax, state.ForwardSpeed);
            }

            Assert.That(state.ForwardSpeed, Is.GreaterThanOrEqualTo(effectiveTop * 0.98f));
            Assert.That(state.ForwardSpeed, Is.LessThanOrEqualTo(effectiveTop + 0.001f));
            Assert.That(observedMax, Is.LessThanOrEqualTo(effectiveTop + 0.001f));
        }

        [Test]
        public void LevelHundred_ReachesTwentyMetresPerSecondSoonerThanLevelOne()
        {
            // A Sedan at level 1 tops out at 19.6 m/s, so use the faster Interceptor to compare 20 m/s.
            var tuning = VehicleTuning.Interceptor();
            var slow = TimeToSpeed(tuning, DrivingSkillEffects.From(1f, _drivingTuning), 20f, 60f);
            var fast = TimeToSpeed(tuning, DrivingSkillEffects.From(100f, _drivingTuning), 20f, 60f);

            Assert.That(slow, Is.GreaterThan(0f));
            Assert.That(fast, Is.GreaterThan(0f));
            Assert.That(fast, Is.LessThan(slow));
        }

        [Test]
        public void BrakingFromTwenty_StopsAndThenReversesToTheCap()
        {
            var tuning = VehicleTuning.Sedan();
            var fx = DrivingSkillEffects.From(1f, _drivingTuning);
            var state = new VehicleState { ForwardSpeed = 20f };
            var input = new VehicleInput { Throttle = -1f };
            var switchedToReverse = false;

            for (var i = 0; i < 2000; i++)
            {
                var previous = state.ForwardSpeed;
                VehicleKinematics.Step(ref state, in input, tuning, in fx, Dt);
                if (!switchedToReverse && previous > 0.5f && state.ForwardSpeed <= 0.5f)
                {
                    switchedToReverse = true;
                }

                if (!switchedToReverse)
                {
                    Assert.That(state.ForwardSpeed, Is.GreaterThanOrEqualTo(0f));
                }
            }

            Assert.That(switchedToReverse, Is.True);
            Assert.That(state.ForwardSpeed, Is.LessThan(0f));
            Assert.That(state.ForwardSpeed, Is.GreaterThanOrEqualTo(-tuning.MaxReverseSpeed - 0.001f));
            Assert.That(state.ForwardSpeed, Is.LessThanOrEqualTo(-0.9f * tuning.MaxReverseSpeed));
        }

        [Test]
        public void Coasting_DeceleratesToZeroWithoutOvershoot()
        {
            var tuning = VehicleTuning.Sedan();
            var fx = DrivingSkillEffects.From(50f, _drivingTuning);
            var state = new VehicleState { ForwardSpeed = 20f };
            var input = new VehicleInput();

            for (var i = 0; i < 3000; i++)
            {
                VehicleKinematics.Step(ref state, in input, tuning, in fx, Dt);
                Assert.That(state.ForwardSpeed, Is.GreaterThanOrEqualTo(0f));
            }

            Assert.That(state.ForwardSpeed, Is.LessThan(0.001f));
        }

        [Test]
        public void ZeroSteer_KeepsAStraightLineAlongPositiveZ()
        {
            var tuning = VehicleTuning.Sedan();
            var fx = DrivingSkillEffects.From(100f, _drivingTuning);
            var state = new VehicleState();
            var input = new VehicleInput { Throttle = 1f };

            StepFor(ref state, in input, tuning, in fx, 5f);

            Assert.That(MathF.Abs(state.X), Is.LessThan(1e-6f));
            Assert.That(state.Z, Is.GreaterThan(10f));
            Assert.That(MathF.Abs(state.Yaw), Is.LessThan(1e-6f));
        }

        [Test]
        public void RightSteer_TurnsClockwiseAndMovesTowardPositiveX()
        {
            var tuning = VehicleTuning.Sedan();
            var fx = DrivingSkillEffects.From(100f, _drivingTuning);
            var state = new VehicleState();
            var input = new VehicleInput { Throttle = 1f, Steer = 1f };

            StepFor(ref state, in input, tuning, in fx, 3f);

            Assert.That(state.Yaw, Is.GreaterThan(0.1f));
            Assert.That(state.X, Is.GreaterThan(1f));
        }

        [Test]
        public void HandbrakeTurn_ProducesMoreLateralSpeedThanAGrippedTurn()
        {
            var tuning = VehicleTuning.Sedan();
            var fx = DrivingSkillEffects.From(50f, _drivingTuning);
            var normal = new VehicleState { ForwardSpeed = 10f };
            var handbrake = new VehicleState { ForwardSpeed = 10f };
            var normalInput = new VehicleInput { Throttle = 0.2f, Steer = 1f };
            var handbrakeInput = new VehicleInput { Throttle = 0.2f, Steer = 1f, Handbrake = true };
            var normalLateral = 0f;
            var handbrakeLateral = 0f;

            for (var i = 0; i < 100; i++)
            {
                VehicleKinematics.Step(ref normal, in normalInput, tuning, in fx, Dt);
                VehicleKinematics.Step(ref handbrake, in handbrakeInput, tuning, in fx, Dt);
                normalLateral = MathF.Max(normalLateral, MathF.Abs(normal.LateralSpeed));
                handbrakeLateral = MathF.Max(handbrakeLateral, MathF.Abs(handbrake.LateralSpeed));
            }

            Assert.That(handbrakeLateral, Is.GreaterThan(normalLateral * 1.2f));
        }

        [Test]
        public void SteadyTurnAtTenMetresPerSecond_IsFiniteAndActuallyTurns()
        {
            var tuning = VehicleTuning.Sedan();
            var fx = DrivingSkillEffects.From(50f, _drivingTuning);
            var state = new VehicleState { ForwardSpeed = 10f };
            var input = new VehicleInput { Throttle = 0.2f, Steer = 1f };

            StepFor(ref state, in input, tuning, in fx, 5f);

            Assert.That(IsFinite(state.X), Is.True);
            Assert.That(IsFinite(state.Z), Is.True);
            Assert.That(IsFinite(state.Yaw), Is.True);
            Assert.That(IsFinite(state.ForwardSpeed), Is.True);
            Assert.That(IsFinite(state.LateralSpeed), Is.True);
            Assert.That(MathF.Abs(state.Yaw), Is.GreaterThan(0.5f));
        }

        [TestCase(1f)]
        [TestCase(100f)]
        public void GripLimit_CapsSteadyLateralAcceleration(float level)
        {
            var tuning = VehicleTuning.Sedan();
            var fx = DrivingSkillEffects.From(level, _drivingTuning);
            var state = new VehicleState { ForwardSpeed = 10f };
            var maxLateralAcceleration = 0f;

            for (var i = 0; i < 500; i++)
            {
                var previousYaw = state.Yaw;
                var input = new VehicleInput { Throttle = HoldThrottle(state.ForwardSpeed, 10f), Steer = 1f };
                VehicleKinematics.Step(ref state, in input, tuning, in fx, Dt);
                if (i * Dt < 2f)
                {
                    continue;
                }

                var yawRate = MathF.Abs(state.Yaw - previousYaw) / Dt;
                maxLateralAcceleration = MathF.Max(
                    maxLateralAcceleration,
                    yawRate * MathF.Abs(state.ForwardSpeed));
            }

            var budget = 1.05f * tuning.MaxLateralAcceleration * fx.HandlingMultiplier;
            Assert.That(maxLateralAcceleration, Is.LessThanOrEqualTo(budget));
        }

        [Test]
        public void HigherLevel_HasATighterGripLimitedCircle()
        {
            var low = MeanTurnRadius(1f);
            var high = MeanTurnRadius(100f);

            Assert.That(high, Is.LessThan(low));
        }

        [Test]
        public void Handbrake_AllowsSteeringAboveTheGripCap()
        {
            var tuning = VehicleTuning.Sedan();
            var fx = DrivingSkillEffects.From(100f, _drivingTuning);
            var state = new VehicleState { ForwardSpeed = 10f };
            var input = new VehicleInput { Throttle = 0.5f, Steer = 1f, Handbrake = true };
            var gripCap = MathF.Atan(
                tuning.Wheelbase * tuning.MaxLateralAcceleration * fx.HandlingMultiplier / 100f);

            StepFor(ref state, in input, tuning, in fx, 1f);

            Assert.That(MathF.Abs(state.SteerAngle), Is.GreaterThan(gripCap));
        }

        [Test]
        public void Advance_RunsWholeFixedStepsAndLeavesNoBacklog()
        {
            var tuning = VehicleTuning.Sedan();
            var fx = DrivingSkillEffects.From(50f, _drivingTuning);
            var input = new VehicleInput { Throttle = 1f };
            var advanced = new VehicleState();
            var accumulator = 0f;

            VehicleKinematics.Advance(ref advanced, in input, tuning, in fx, 0.1f, ref accumulator);

            var direct = new VehicleState();
            for (var i = 0; i < 5; i++)
            {
                VehicleKinematics.Step(ref direct, in input, tuning, in fx, Dt);
            }

            Assert.That(accumulator, Is.LessThan(Dt));
            Assert.That(advanced.ForwardSpeed, Is.EqualTo(direct.ForwardSpeed));
            Assert.That(advanced.Z, Is.EqualTo(direct.Z));
        }

        [Test]
        public void Advance_CapsAtEightStepsAndDropsTheBacklog()
        {
            var tuning = VehicleTuning.Sedan();
            var fx = DrivingSkillEffects.From(50f, _drivingTuning);
            var input = new VehicleInput { Throttle = 1f };
            var advanced = new VehicleState();
            var accumulator = 0f;

            VehicleKinematics.Advance(ref advanced, in input, tuning, in fx, 0.5f, ref accumulator);

            var direct = new VehicleState();
            for (var i = 0; i < 8; i++)
            {
                VehicleKinematics.Step(ref direct, in input, tuning, in fx, Dt);
            }

            Assert.That(accumulator, Is.EqualTo(0f));
            Assert.That(advanced.ForwardSpeed, Is.EqualTo(direct.ForwardSpeed));
            Assert.That(advanced.Z, Is.EqualTo(direct.Z));
        }

        [Test]
        public void SameInputs_ProduceBitIdenticalState()
        {
            var tuning = VehicleTuning.Sedan();
            var fx = DrivingSkillEffects.From(50f, _drivingTuning);

            var first = RunScriptedSequence(tuning, in fx);
            var second = RunScriptedSequence(tuning, in fx);

            Assert.That(BitConverter.SingleToInt32Bits(first.X), Is.EqualTo(BitConverter.SingleToInt32Bits(second.X)));
            Assert.That(BitConverter.SingleToInt32Bits(first.Z), Is.EqualTo(BitConverter.SingleToInt32Bits(second.Z)));
            Assert.That(BitConverter.SingleToInt32Bits(first.Yaw), Is.EqualTo(BitConverter.SingleToInt32Bits(second.Yaw)));
            Assert.That(
                BitConverter.SingleToInt32Bits(first.ForwardSpeed),
                Is.EqualTo(BitConverter.SingleToInt32Bits(second.ForwardSpeed)));
            Assert.That(
                BitConverter.SingleToInt32Bits(first.LateralSpeed),
                Is.EqualTo(BitConverter.SingleToInt32Bits(second.LateralSpeed)));
            Assert.That(
                BitConverter.SingleToInt32Bits(first.SteerAngle),
                Is.EqualTo(BitConverter.SingleToInt32Bits(second.SteerAngle)));
        }

        private static VehicleState RunScriptedSequence(VehicleTuning tuning, in DrivingSkillEffects fx)
        {
            var state = new VehicleState();
            for (var i = 0; i < 600; i++)
            {
                var input = new VehicleInput
                {
                    Throttle = i % 120 < 80 ? 1f : 0.3f,
                    Steer = i % 80 < 40 ? 1f : -0.5f,
                    Handbrake = i % 150 == 0
                };
                VehicleKinematics.Step(ref state, in input, tuning, in fx, Dt);
            }

            return state;
        }

        private static float TimeToSpeed(
            VehicleTuning tuning,
            in DrivingSkillEffects fx,
            float target,
            float maxSeconds)
        {
            var state = new VehicleState();
            var input = new VehicleInput { Throttle = 1f };
            var steps = (int)(maxSeconds / Dt);
            for (var i = 1; i <= steps; i++)
            {
                VehicleKinematics.Step(ref state, in input, tuning, in fx, Dt);
                if (state.ForwardSpeed >= target)
                {
                    return i * Dt;
                }
            }

            return -1f;
        }

        private static void StepFor(
            ref VehicleState state,
            in VehicleInput input,
            VehicleTuning tuning,
            in DrivingSkillEffects fx,
            float seconds)
        {
            var steps = (int)MathF.Round(seconds / Dt);
            for (var i = 0; i < steps; i++)
            {
                VehicleKinematics.Step(ref state, in input, tuning, in fx, Dt);
            }
        }

        private float MeanTurnRadius(float level)
        {
            var tuning = VehicleTuning.Sedan();
            var fx = DrivingSkillEffects.From(level, _drivingTuning);
            var state = new VehicleState { ForwardSpeed = 10f };
            var radiusSum = 0f;
            var samples = 0;

            for (var i = 0; i < 500; i++)
            {
                var previousYaw = state.Yaw;
                var input = new VehicleInput { Throttle = HoldThrottle(state.ForwardSpeed, 10f), Steer = 1f };
                VehicleKinematics.Step(ref state, in input, tuning, in fx, Dt);
                if (i * Dt < 2f)
                {
                    continue;
                }

                var yawRate = MathF.Abs(state.Yaw - previousYaw) / Dt;
                if (yawRate < 1e-5f)
                {
                    continue;
                }

                radiusSum += MathF.Abs(state.ForwardSpeed) / yawRate;
                samples++;
            }

            return samples > 0 ? radiusSum / samples : 0f;
        }

        private static float HoldThrottle(float speed, float target)
        {
            var throttle = (target - speed) * 0.8f;
            if (throttle < -1f)
            {
                return -1f;
            }

            return throttle > 1f ? 1f : throttle;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
