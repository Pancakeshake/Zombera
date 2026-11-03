// Scope: F0 fire core - immutable per-definition tuning numbers and the shipped presets.
namespace Zombera.Fire
{
    /// <summary>
    /// Immutable numbers that describe one fire definition. Instances are shared and never mutated
    /// after construction, so a <see cref="FireState"/> can be ticked against any of them safely.
    /// </summary>
    public sealed class FireTuning
    {
        public FireTier Tier { get; init; }

        public float BurnGameHoursPerFuel { get; init; } = 2f;

        public float IgniteSeconds { get; init; } = 1.5f;

        public float DyingSeconds { get; init; } = 3f;

        public bool Permanent { get; init; }

        public float TimedSeconds { get; init; }

        public bool Sheltered { get; init; }

        public bool RainCanDouse { get; init; } = true;

        public float DouseGameMinutes { get; init; } = 10f;

        public float DryDecayMultiplier { get; init; } = 4f;

        public float RainDimFactor { get; init; } = 0.5f;

        public float DamagePerSecond { get; init; }

        public float ZoneRadius { get; init; }

        public float BurnSecondsOnContact { get; init; } = 5f;

        public float LightRadius { get; init; }

        public float LightIntensity01 { get; init; }

        public float NoiseRadius { get; init; }

        /// <summary>Small fuel fire used by the campfire build piece. Two game hours per fuel unit.</summary>
        public static FireTuning Campfire { get; } = new FireTuning
        {
            Tier = FireTier.Small,
            BurnGameHoursPerFuel = 2f,
            LightRadius = 6f,
            LightIntensity01 = 0.7f,
            NoiseRadius = 4f,
        };

        /// <summary>Indoor Medium fuel fire. Rain never reaches it.</summary>
        public static FireTuning Fireplace { get; } = new FireTuning
        {
            Tier = FireTier.Medium,
            Sheltered = true,
            BurnGameHoursPerFuel = 2f,
            LightRadius = 8f,
            LightIntensity01 = 0.8f,
            NoiseRadius = 6f,
        };

        /// <summary>Floor spill from a molotov: fifteen real seconds, three metre damage zone.</summary>
        public static FireTuning Molotov { get; } = new FireTuning
        {
            Tier = FireTier.Floor,
            TimedSeconds = 15f,
            DamagePerSecond = 10f,
            ZoneRadius = 3f,
            BurnSecondsOnContact = 5f,
            LightRadius = 5f,
            LightIntensity01 = 0.6f,
            NoiseRadius = 4f,
        };

        /// <summary>Permanent world wreck: dims in rain, never douses and never runs out of clock.</summary>
        public static FireTuning WreckBig { get; } = new FireTuning
        {
            Tier = FireTier.Big,
            Permanent = true,
            RainCanDouse = false,
            DamagePerSecond = 3f,
            ZoneRadius = 2.5f,
            LightRadius = 10f,
            LightIntensity01 = 1f,
            NoiseRadius = 10f,
        };

        /// <summary>Permanent world barrel: smaller damage zone than the wreck.</summary>
        public static FireTuning BarrelMedium { get; } = new FireTuning
        {
            Tier = FireTier.Medium,
            Permanent = true,
            RainCanDouse = false,
            DamagePerSecond = 2f,
            ZoneRadius = 1f,
            LightRadius = 8f,
            LightIntensity01 = 0.8f,
            NoiseRadius = 6f,
        };
    }
}
