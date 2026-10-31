// Fixed-step horse model: gait ladder, stamina, terrain gating, in-place turns and forward motion.
using System;

namespace Zombera.Riding
{
    /// <summary>Allocation-free horse integrator. Callers pass frame delta; at most 8 fixed steps run.</summary>
    public static class HorseModel
    {
        public const float FixedStep = 0.02f;

        private const int MaxStepsPerCall = 8;
        private const float DegreesToRadians = 0.017453292f;
        private const float MinMovingSpeed = 0.0001f;
        private const float SmallSteer = 0.0001f;

        /// <summary>
        ///     Adds the frame delta to the step backlog, runs whole 0.02 s steps and caps the call at 8 steps;
        ///     backlog beyond the cap is dropped. Gait presses are applied once per call, not once per step.
        /// </summary>
        public static void Advance(
            ref HorseState state,
            in HorseInput input,
            HorseTuning tuning,
            in RidingSkillEffects effects,
            in TerrainVerdict verdict,
            float deltaSeconds)
        {
            if (tuning == null || deltaSeconds <= 0f)
            {
                return;
            }

            ApplyGaitPress(ref state, in input, tuning);

            state.StepAccumulator += deltaSeconds;
            if (state.StepAccumulator < FixedStep)
            {
                return;
            }

            var stepCount = (int)(state.StepAccumulator / FixedStep);
            var capped = stepCount > MaxStepsPerCall;
            if (capped)
            {
                stepCount = MaxStepsPerCall;
            }

            for (var i = 0; i < stepCount; i++)
            {
                Step(ref state, in input, tuning, in effects, in verdict, FixedStep);
            }

            state.StepAccumulator -= stepCount * FixedStep;
            if (capped)
            {
                state.StepAccumulator = 0f;
            }
        }

        private static void ApplyGaitPress(ref HorseState state, in HorseInput input, HorseTuning tuning)
        {
            if (input.HardHalt)
            {
                state.Gait = HorseGait.Halt;
                return;
            }

            if (input.GaitUp == input.GaitDown)
            {
                return;
            }

            if (input.GaitUp)
            {
                if (state.Gait >= HorseGait.Gallop)
                {
                    return;
                }

                state.Gait++;
                if (state.Gait == HorseGait.Gallop && state.Stamina < tuning.GallopRecoveryStamina)
                {
                    state.Gait = HorseGait.Canter;
                }

                return;
            }

            if (state.Gait > HorseGait.Halt)
            {
                state.Gait--;
            }
        }

        private static void Step(
            ref HorseState state,
            in HorseInput input,
            HorseTuning tuning,
            in RidingSkillEffects effects,
            in TerrainVerdict verdict,
            float deltaSeconds)
        {
            if (verdict.Blocked)
            {
                state.Gait = HorseGait.Halt;
                state.Speed = 0f;
                UpdateYaw(ref state, input.Steer, tuning, in effects, deltaSeconds);
                UpdateStamina(ref state, tuning, in effects, deltaSeconds);
                return;
            }

            var target = TargetSpeed(state.Gait, tuning, in effects, verdict.SpeedMultiplier);
            var rate = target >= state.Speed
                ? tuning.Acceleration
                : (input.HardHalt ? tuning.HardHaltDeceleration : tuning.Deceleration);
            state.Speed = MoveToward(state.Speed, target, rate * deltaSeconds);
            UpdateYaw(ref state, input.Steer, tuning, in effects, deltaSeconds);
            MoveForward(ref state, deltaSeconds);
            UpdateStamina(ref state, tuning, in effects, deltaSeconds);
        }

        private static float TargetSpeed(
            HorseGait gait,
            HorseTuning tuning,
            in RidingSkillEffects effects,
            float terrainMultiplier)
        {
            float baseSpeed;
            switch (gait)
            {
                case HorseGait.Walk:
                    baseSpeed = tuning.WalkSpeed;
                    break;
                case HorseGait.Trot:
                    baseSpeed = tuning.TrotSpeed;
                    break;
                case HorseGait.Canter:
                    baseSpeed = tuning.CanterSpeed;
                    break;
                case HorseGait.Gallop:
                    baseSpeed = effects.GallopTopSpeed;
                    break;
                default:
                    baseSpeed = 0f;
                    break;
            }

            return baseSpeed * Clamp01(terrainMultiplier);
        }

        private static void UpdateYaw(
            ref HorseState state,
            float steer,
            HorseTuning tuning,
            in RidingSkillEffects effects,
            float deltaSeconds)
        {
            var clampedSteer = Clamp(steer, -1f, 1f);
            if (MathF.Abs(clampedSteer) < SmallSteer)
            {
                return;
            }

            float rateDegrees;
            if (state.Speed > MinMovingSpeed)
            {
                rateDegrees = TurnRateAtSpeed(state.Speed, tuning, in effects);
            }
            else if (state.Gait == HorseGait.Halt)
            {
                rateDegrees = tuning.WalkTurnRateDegrees * 0.5f;
            }
            else
            {
                return;
            }

            state.YawDegrees = WrapDegrees(state.YawDegrees + (clampedSteer * rateDegrees * deltaSeconds));
        }

        private static float TurnRateAtSpeed(
            float speed,
            HorseTuning tuning,
            in RidingSkillEffects effects)
        {
            var walk = tuning.WalkSpeed > MinMovingSpeed ? tuning.WalkSpeed : MinMovingSpeed;
            if (speed <= walk)
            {
                return tuning.WalkTurnRateDegrees;
            }

            var gallop = effects.GallopTopSpeed;
            if (gallop <= walk)
            {
                return effects.GallopTurnRateDegrees;
            }

            var t = (speed - walk) / (gallop - walk);
            if (t > 1f)
            {
                t = 1f;
            }

            return Lerp(tuning.WalkTurnRateDegrees, effects.GallopTurnRateDegrees, t);
        }

        private static void MoveForward(ref HorseState state, float deltaSeconds)
        {
            if (state.Speed <= 0f)
            {
                return;
            }

            var radians = state.YawDegrees * DegreesToRadians;
            state.X += state.Speed * MathF.Sin(radians) * deltaSeconds;
            state.Z += state.Speed * MathF.Cos(radians) * deltaSeconds;
        }

        private static void UpdateStamina(
            ref HorseState state,
            HorseTuning tuning,
            in RidingSkillEffects effects,
            float deltaSeconds)
        {
            var max = tuning.StaminaMax > 0f ? tuning.StaminaMax : 0f;
            var stamina = state.Stamina + (StaminaDeltaPerSecond(state.Gait, tuning, in effects) * deltaSeconds);
            if (stamina < 0f)
            {
                stamina = 0f;
            }
            else if (stamina > max)
            {
                stamina = max;
            }

            state.Stamina = stamina;
            if (stamina <= 0f && (state.Gait == HorseGait.Gallop || state.Gait == HorseGait.Canter))
            {
                state.Gait = HorseGait.Trot;
            }
        }

        private static float StaminaDeltaPerSecond(
            HorseGait gait,
            HorseTuning tuning,
            in RidingSkillEffects effects)
        {
            switch (gait)
            {
                case HorseGait.Gallop:
                    return -(tuning.StaminaDrainGallopPerSecond * effects.StaminaDrainMultiplier);
                case HorseGait.Canter:
                    return -(tuning.StaminaDrainCanterPerSecond * effects.StaminaDrainMultiplier);
                case HorseGait.Trot:
                    return tuning.StaminaRegenTrotPerSecond;
                case HorseGait.Walk:
                    return tuning.StaminaRegenWalkPerSecond;
                default:
                    return tuning.StaminaRegenHaltPerSecond;
            }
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

        private static float WrapDegrees(float degrees)
        {
            var wrapped = degrees % 360f;
            if (wrapped < 0f)
            {
                wrapped += 360f;
            }

            return wrapped >= 360f ? 0f : wrapped;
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
