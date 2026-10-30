// Fixed-step arcade bicycle model: steering, longitudinal forces, yaw, lateral grip and impact response.
using System;

namespace Zombera.Driving
{
    /// <summary>Allocation-free kinematic vehicle integrator. All callers step at most <see cref="FixedStep"/>.</summary>
    public static class VehicleKinematics
    {
        public const float FixedStep = 0.02f;

        private const int MaxStepsPerAdvance = 8;
        private const float DegreesToRadians = 0.017453292f;
        private const float SmallThrottle = 0.01f;
        private const float BrakeDirectionSpeed = 0.5f;
        private const float MinWheelbase = 0.0001f;

        /// <summary>One integration step.</summary>
        public static void Step(
            ref VehicleState s,
            in VehicleInput input,
            VehicleTuning v,
            in DrivingSkillEffects fx,
            float dt)
        {
            if (dt <= 0f)
            {
                return;
            }

            var effectiveTop = v.MaxForwardSpeed * fx.TopSpeedMultiplier;
            UpdateSteering(ref s, input.Steer, input.Handbrake, effectiveTop, v, in fx, dt);
            UpdateLongitudinal(ref s, input.Throttle, input.Handbrake, effectiveTop, v, in fx, dt);
            RotateAndApplyGrip(ref s, input.Handbrake, v, in fx, dt);
            IntegratePosition(ref s, dt);
        }

        /// <summary>
        /// Adds <paramref name="dt"/> to the accumulator, runs whole <see cref="FixedStep"/> steps and caps
        /// at 8 steps per call; backlog beyond the cap is dropped so a stall cannot cascade.
        /// </summary>
        public static void Advance(
            ref VehicleState s,
            in VehicleInput input,
            VehicleTuning v,
            in DrivingSkillEffects fx,
            float dt,
            ref float accumulator)
        {
            if (dt > 0f)
            {
                accumulator += dt;
            }

            if (accumulator < FixedStep)
            {
                return;
            }

            var stepCount = (int)(accumulator / FixedStep);
            var capped = stepCount > MaxStepsPerAdvance;
            if (capped)
            {
                stepCount = MaxStepsPerAdvance;
            }

            for (var i = 0; i < stepCount; i++)
            {
                Step(ref s, in input, v, in fx, FixedStep);
            }

            accumulator -= stepCount * FixedStep;
            if (capped)
            {
                accumulator = 0f;
            }
        }

        /// <summary>
        /// Resolves a hit against a unit surface normal pointing from the obstacle toward the car.
        /// Returns the incoming normal speed and reflects the normal component with restitution.
        /// </summary>
        public static float ApplyImpact(ref VehicleState s, float normalX, float normalZ, float restitution)
        {
            var normalLength = MathF.Sqrt((normalX * normalX) + (normalZ * normalZ));
            if (normalLength < 0.000001f)
            {
                return 0f;
            }

            var nx = normalX / normalLength;
            var nz = normalZ / normalLength;
            var velocityX = s.VelocityX;
            var velocityZ = s.VelocityZ;
            var normalSpeed = (velocityX * nx) + (velocityZ * nz);
            if (normalSpeed >= 0f)
            {
                return 0f;
            }

            var impactSpeed = -normalSpeed;
            var push = impactSpeed * (1f + restitution);
            velocityX += push * nx;
            velocityZ += push * nz;

            var sin = MathF.Sin(s.Yaw);
            var cos = MathF.Cos(s.Yaw);
            s.ForwardSpeed = (velocityX * sin) + (velocityZ * cos);
            s.LateralSpeed = (velocityX * cos) - (velocityZ * sin);
            return impactSpeed;
        }

        private static void UpdateSteering(
            ref VehicleState s,
            float steer,
            bool handbrake,
            float effectiveTop,
            VehicleTuning v,
            in DrivingSkillEffects fx,
            float dt)
        {
            var clampedSteer = Clamp(steer, -1f, 1f);
            var speedFraction = effectiveTop > MinWheelbase
                ? Clamp01(MathF.Abs(s.ForwardSpeed) / effectiveTop)
                : 0f;
            var limitDegrees = v.MaxSteerDegrees * Lerp(1f, v.HighSpeedSteerFactor, speedFraction);
            var limitRadians = ApplyGripLimit(limitDegrees * DegreesToRadians, s.ForwardSpeed, handbrake, v, in fx);
            var target = clampedSteer * limitRadians;
            var rateDegrees = MathF.Abs(clampedSteer) < SmallThrottle
                ? v.SteerReturnRateDegrees
                : v.SteerRateDegrees;
            var maxDelta = rateDegrees * fx.HandlingMultiplier * DegreesToRadians * dt;
            s.SteerAngle = MoveToward(s.SteerAngle, target, maxDelta);
        }

        /// <summary>
        /// Caps the steer angle so lateral acceleration stays within the tyre grip budget. The handbrake
        /// deliberately skips the cap: a drift turn is allowed to rotate tighter than grip would permit.
        /// </summary>
        private static float ApplyGripLimit(
            float speedLimitRadians,
            float forwardSpeed,
            bool handbrake,
            VehicleTuning v,
            in DrivingSkillEffects fx)
        {
            if (handbrake)
            {
                return speedLimitRadians;
            }

            var speed = MathF.Abs(forwardSpeed);
            if (speed <= 1f || v.Wheelbase <= MinWheelbase)
            {
                return speedLimitRadians;
            }

            var lateralBudget = v.Wheelbase * v.MaxLateralAcceleration * fx.HandlingMultiplier;
            var gripLimitRadians = MathF.Atan(lateralBudget / (speed * speed));
            return gripLimitRadians < speedLimitRadians ? gripLimitRadians : speedLimitRadians;
        }

        private static void UpdateLongitudinal(
            ref VehicleState s,
            float throttle,
            bool handbrake,
            float effectiveTop,
            VehicleTuning v,
            in DrivingSkillEffects fx,
            float dt)
        {
            var clampedThrottle = Clamp(throttle, -1f, 1f);
            var speed = s.ForwardSpeed;
            if (clampedThrottle >= SmallThrottle)
            {
                speed = ApplyForwardThrottle(speed, clampedThrottle, effectiveTop, v, in fx, dt);
            }
            else if (clampedThrottle <= -SmallThrottle)
            {
                speed = ApplyReverseThrottle(speed, -clampedThrottle, v, in fx, dt);
            }
            else
            {
                speed = MoveTowardZero(speed, v.RollingDeceleration * dt);
            }

            speed = MoveTowardZero(speed, v.AeroDrag * speed * speed * dt);
            if (handbrake)
            {
                speed = MoveTowardZero(speed, v.HandbrakeDeceleration * dt);
            }

            s.ForwardSpeed = speed;
        }

        private static float ApplyForwardThrottle(
            float speed,
            float throttle,
            float effectiveTop,
            VehicleTuning v,
            in DrivingSkillEffects fx,
            float dt)
        {
            if (speed < -BrakeDirectionSpeed)
            {
                return MoveTowardZero(speed, v.BrakeDeceleration * throttle * dt);
            }

            var accelerated = speed + (v.Acceleration * fx.AccelerationMultiplier * throttle * dt);
            return accelerated > effectiveTop ? effectiveTop : accelerated;
        }

        private static float ApplyReverseThrottle(
            float speed,
            float throttleMagnitude,
            VehicleTuning v,
            in DrivingSkillEffects fx,
            float dt)
        {
            if (speed > BrakeDirectionSpeed)
            {
                return MoveTowardZero(speed, v.BrakeDeceleration * throttleMagnitude * dt);
            }

            var decelerated = speed - (v.ReverseAcceleration * throttleMagnitude * dt);
            var reverseLimit = -v.MaxReverseSpeed;
            return decelerated < reverseLimit ? reverseLimit : decelerated;
        }

        private static void RotateAndApplyGrip(
            ref VehicleState s,
            bool handbrake,
            VehicleTuning v,
            in DrivingSkillEffects fx,
            float dt)
        {
            var wheelbase = v.Wheelbase > MinWheelbase ? v.Wheelbase : MinWheelbase;
            var yawRate = s.ForwardSpeed / wheelbase * MathF.Tan(s.SteerAngle);
            var velocityX = s.VelocityX;
            var velocityZ = s.VelocityZ;
            var newYaw = s.Yaw + (yawRate * dt);
            var sin = MathF.Sin(newYaw);
            var cos = MathF.Cos(newYaw);

            s.Yaw = newYaw;
            s.ForwardSpeed = (velocityX * sin) + (velocityZ * cos);
            s.LateralSpeed = (velocityX * cos) - (velocityZ * sin);

            var grip = (handbrake ? v.HandbrakeGrip : v.LateralGrip) * fx.HandlingMultiplier;
            s.LateralSpeed *= MathF.Exp(-grip * dt);
        }

        private static void IntegratePosition(ref VehicleState s, float dt)
        {
            var sin = MathF.Sin(s.Yaw);
            var cos = MathF.Cos(s.Yaw);
            s.X += ((s.ForwardSpeed * sin) + (s.LateralSpeed * cos)) * dt;
            s.Z += ((s.ForwardSpeed * cos) - (s.LateralSpeed * sin)) * dt;
        }

        private static float MoveToward(float current, float target, float maxDelta)
        {
            var delta = target - current;
            if (delta > maxDelta)
            {
                return current + maxDelta;
            }

            return delta < -maxDelta ? current - maxDelta : target;
        }

        private static float MoveTowardZero(float value, float maxDelta)
        {
            if (value > maxDelta)
            {
                return value - maxDelta;
            }

            return value < -maxDelta ? value + maxDelta : 0f;
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }

        private static float Clamp01(float value)
        {
            return Clamp(value, 0f, 1f);
        }

        private static float Lerp(float from, float to, float t)
        {
            return from + ((to - from) * t);
        }
    }
}
