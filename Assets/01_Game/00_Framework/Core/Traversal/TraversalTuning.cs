// Traversal tuning: agility gate, level endpoints, noise, stumble, XP and fence-run planning numbers.
using System;

namespace Zombera.Traversal
{
    /// <summary>Designer tuning for fence and window traversal; every effect lerps between the Level1 and Level100 value.</summary>
    [Serializable]
    public sealed class TraversalTuning
    {
        /// <summary>Minimum Agility level allowed to take a fence link.</summary>
        public int FenceGateLevel = 5;

        public float DurationMultiplierAtMin = 1.5f;
        public float DurationMultiplierAtMax = 0.85f;

        public float StaminaFenceAtMin = 14f;
        public float StaminaFenceAtMax = 7f;
        public float StaminaWindowAtMin = 8f;
        public float StaminaWindowAtMax = 4f;

        public float StumbleChanceAtMin = 0.30f;
        public float StumbleChanceAtMax = 0.02f;
        public float StumbleHeavyCarryBonus = 0.25f;
        public float StumbleSprintingBonus = 0.05f;
        public float StumbleShortOfStaminaBonus = 0.25f;

        /// <summary>Extra duration applied when stamina is short; crossing is slower but never refused.</summary>
        public float ShortOfStaminaDurationMultiplier = 1.25f;

        public float NoiseFenceAtMin = 10f;
        public float NoiseFenceAtMax = 4f;
        public float ChainlinkNoiseMultiplier = 1.4f;
        public float CrouchNoiseMultiplier = 0.5f;
        public float StumbleNoiseMultiplier = 2f;

        /// <summary>Glass noise is flat and independent of Agility level.</summary>
        public float GlassNoiseRadius = 18f;

        public float CrashDamageAtMin = 14f;
        public float CrashDamageAtMax = 4f;

        public float XpFence = 3f;
        public float XpWindow = 2f;
        public float SameLinkXpCooldownSeconds = 60f;

        public float ClimbAreaCostAtMin = 8f;
        public float ClimbAreaCostAtMax = 3f;

        public float MaxRunWidth = 16f;
        public float CollinearAngleDegrees = 5f;
        public float PerpendicularOffset = 0.15f;
        public float EndGap = 0.35f;

        public float LowHeightClass = 1.2f;
        public float FenceHeightClass = 2.0f;

        public float EndpointReach = 1.6f;
        public float MaxSnapDistance = 0.6f;
        public float MaxSideHeightDifference = 0.75f;
    }
}
