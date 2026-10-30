// Pure traversal rules: one resolve call turns level, kind, material and state into every effect.
using System;
using Zombera.Characters;

namespace Zombera.Traversal
{
    public enum TraversalKind
    {
        FenceClimb,
        WindowClimb,
        WindowCrash
    }

    public enum FenceMaterial
    {
        Timber,
        Sheet,
        Chainlink
    }

    /// <summary>Everything the resolver reads. Roll is 0..1; a stumble happens while roll is below the chance.</summary>
    public readonly struct TraversalInputs
    {
        public readonly float AgilityLevel;
        public readonly TraversalKind Kind;
        public readonly FenceMaterial Material;
        public readonly bool CarryHeavy;
        public readonly bool Sprinting;
        public readonly bool Crouched;
        public readonly float StaminaAvailable;
        public readonly float Roll;

        public TraversalInputs(
            float agilityLevel,
            TraversalKind kind,
            FenceMaterial material,
            bool carryHeavy,
            bool sprinting,
            bool crouched,
            float staminaAvailable,
            float roll)
        {
            AgilityLevel = agilityLevel;
            Kind = kind;
            Material = material;
            CarryHeavy = carryHeavy;
            Sprinting = sprinting;
            Crouched = crouched;
            StaminaAvailable = staminaAvailable;
            Roll = roll;
        }
    }

    /// <summary>Resolved effects for one crossing; there is no failure flag because every crossing succeeds.</summary>
    public readonly struct TraversalOutcome
    {
        public readonly float DurationMultiplier;
        public readonly float StaminaCost;
        public readonly float NoiseRadius;
        public readonly float StumbleChance;
        public readonly bool Stumbled;
        public readonly float Damage;

        public TraversalOutcome(
            float durationMultiplier,
            float staminaCost,
            float noiseRadius,
            float stumbleChance,
            bool stumbled,
            float damage)
        {
            DurationMultiplier = durationMultiplier;
            StaminaCost = staminaCost;
            NoiseRadius = noiseRadius;
            StumbleChance = stumbleChance;
            Stumbled = stumbled;
            Damage = damage;
        }
    }

    public static class TraversalRules
    {
        private const float Epsilon = 1e-5f;

        /// <summary>Agility gate and carry state for fence links.</summary>
        public static bool CanUseFence(float level, bool carryHeavy, TraversalTuning tuning)
        {
            return !carryHeavy && level >= tuning.FenceGateLevel;
        }

        /// <summary>NavMesh area cost for the Climb area, high at low skill so a nearby gate is preferred.</summary>
        public static float ClimbAreaCost(float level, TraversalTuning tuning)
        {
            return Lerp(tuning.ClimbAreaCostAtMin, tuning.ClimbAreaCostAtMax, SkillProgressionCurve.Eased(level));
        }

        /// <summary>Resolves every effect. Short of stamina means the remaining pool is below the crossing's cost.</summary>
        public static TraversalOutcome Resolve(in TraversalInputs inputs, TraversalTuning tuning)
        {
            var eased = SkillProgressionCurve.Eased(inputs.AgilityLevel);
            var isWindow = inputs.Kind != TraversalKind.FenceClimb;
            var staminaCost = isWindow
                ? Lerp(tuning.StaminaWindowAtMin, tuning.StaminaWindowAtMax, eased)
                : Lerp(tuning.StaminaFenceAtMin, tuning.StaminaFenceAtMax, eased);
            var shortOfStamina = inputs.StaminaAvailable < staminaCost;

            var duration = Lerp(tuning.DurationMultiplierAtMin, tuning.DurationMultiplierAtMax, eased);
            if (shortOfStamina)
            {
                duration *= tuning.ShortOfStaminaDurationMultiplier;
            }

            var stumbleChance = ResolveStumbleChance(inputs, tuning, eased, shortOfStamina);
            var stumbled = inputs.Roll < stumbleChance;
            var noise = ResolveNoise(inputs, tuning, eased, stumbled);
            var damage = inputs.Kind == TraversalKind.WindowCrash
                ? Lerp(tuning.CrashDamageAtMin, tuning.CrashDamageAtMax, eased)
                : 0f;

            return new TraversalOutcome(duration, staminaCost, noise, stumbleChance, stumbled, damage);
        }

        private static float ResolveStumbleChance(
            in TraversalInputs inputs,
            TraversalTuning tuning,
            float eased,
            bool shortOfStamina)
        {
            var chance = Lerp(tuning.StumbleChanceAtMin, tuning.StumbleChanceAtMax, eased);
            if (inputs.CarryHeavy) chance += tuning.StumbleHeavyCarryBonus;
            if (inputs.Sprinting) chance += tuning.StumbleSprintingBonus;
            if (shortOfStamina) chance += tuning.StumbleShortOfStaminaBonus;
            return chance < 0f ? 0f : chance > 1f ? 1f : chance;
        }

        private static float ResolveNoise(
            in TraversalInputs inputs,
            TraversalTuning tuning,
            float eased,
            bool stumbled)
        {
            if (inputs.Kind == TraversalKind.WindowCrash)
            {
                return tuning.GlassNoiseRadius;
            }

            var noise = Lerp(tuning.NoiseFenceAtMin, tuning.NoiseFenceAtMax, eased);
            if (inputs.Kind == TraversalKind.WindowClimb)
            {
                noise *= 0.5f;
            }
            else if (inputs.Material == FenceMaterial.Chainlink)
            {
                noise *= tuning.ChainlinkNoiseMultiplier;
            }

            if (inputs.Crouched)
            {
                noise *= tuning.CrouchNoiseMultiplier;
            }

            if (stumbled)
            {
                noise *= tuning.StumbleNoiseMultiplier;
            }

            return noise;
        }

        private static float Lerp(float from, float to, float t)
        {
            var value = from + ((to - from) * t);
            var low = from < to ? from : to;
            var high = from < to ? to : from;
            return value < low ? low : value > high ? high : value;
        }
    }
}
