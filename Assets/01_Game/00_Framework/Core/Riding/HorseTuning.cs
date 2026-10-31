// Horse handling and combat presets: gait speeds, stamina, terrain limits, contact and lance rules.
namespace Zombera.Riding
{
    /// <summary>Per-horse tuning; public fields so a host can serialize them later.</summary>
    public sealed class HorseTuning
    {
        public float WalkSpeed = 1.8f;
        public float TrotSpeed = 4f;
        public float CanterSpeed = 7.5f;
        public float Acceleration = 3.5f;
        public float Deceleration = 5f;
        public float HardHaltDeceleration = 9f;

        /// <summary>Turn rate on foot at walking speed; gallop uses the Riding skill's own rate.</summary>
        public float WalkTurnRateDegrees = 140f;

        public float StaminaMax = 100f;
        public float StaminaDrainGallopPerSecond = 100f / 45f;
        public float StaminaDrainCanterPerSecond = 0.5f;
        public float StaminaRegenTrotPerSecond = 1f;
        public float StaminaRegenWalkPerSecond = 3f;
        public float StaminaRegenHaltPerSecond = 5f;

        /// <summary>Stamina needed before gallop can be selected again after running dry.</summary>
        public float GallopRecoveryStamina = 20f;

        public float SlopeSlowFromDegrees = 20f;
        public float SlopeLimitDegrees = 38f;
        public float SlopeMinimumMultiplier = 0.35f;
        public float WaterSlowFromMeters = 0.5f;
        public float WaterLimitMeters = 1.2f;
        public float WaterMinimumMultiplier = 0.4f;

        /// <summary>Fraction of contact damage the horse absorbs; the rider carries the rest.</summary>
        public float ContactHorseShare = 0.7f;

        /// <summary>Contact damage one zombie deals per second while inside the padded footprint.</summary>
        public float ContactDamagePerZombiePerSecond = 8f;

        /// <summary>Seconds between contact-damage ticks; damage is applied per tick, not per frame.</summary>
        public float ContactTickSeconds = 0.5f;

        /// <summary>Extra reach around the horse footprint, so a zombie touching the body is counted.</summary>
        public float ContactPadding = 0.4f;

        public float HorseMaxHealth = 300f;
        public float CrashMinimumSpeed = 5f;

        /// <summary>Horse damage from a crash at the gallop top speed; scales linearly with speed ratio.</summary>
        public float CrashHorseDamageAtGallop = 40f;

        /// <summary>Rider damage when thrown from a crash at the gallop top speed; scales with speed ratio.</summary>
        public float CrashRiderDamageWhenThrown = 25f;
        public float LanceMinimumSpeed = 5f;
        public float LanceReferenceSpeed = 13f;
        public float LanceExponent = 1.5f;
        public float LanceRecouchSeconds = 1.5f;
        public float LanceHitSpeedLossFraction = 0.15f;

        /// <summary>Riding XP paid for one confirmed lance hit (the Riding row has no base key).</summary>
        public float LanceHitXp = 4f;

        /// <summary>Knockback impulse per metre per second of lance impact speed.</summary>
        public float LanceKnockbackPerMps = 1.2f;

        /// <summary>Noise radius published once per lance hit.</summary>
        public float LanceNoiseRadius = 20f;

        /// <summary>Seconds one victim is immune to a second lance hit.</summary>
        public float LanceVictimRehitSeconds = 1f;

        /// <summary>Below this speed a canter does not trample; gallop and canter-plus do.</summary>
        public float TrampleMinimumSpeed = 6f;

        /// <summary>Trample damage per metre per second of horse speed.</summary>
        public float TrampleDamagePerMps = 2.5f;

        /// <summary>Knockback impulse per metre per second of trample speed.</summary>
        public float TrampleKnockbackPerMps = 1f;

        /// <summary>Fraction of the horse's speed lost for each body trampled (10%).</summary>
        public float TrampleSpeedLossFraction = 0.1f;

        /// <summary>Extra reach around the front half of the footprint, so a touching body is caught.</summary>
        public float TrampleFootprintPadding = 0.3f;

        /// <summary>Seconds one victim is immune to a second trample from the same horse.</summary>
        public float TrampleRehitSeconds = 1f;

        /// <summary>Noise radius while walking, in metres.</summary>
        public float NoiseRadiusWalk = 4f;

        /// <summary>Noise radius while trotting, in metres.</summary>
        public float NoiseRadiusTrot = 8f;

        /// <summary>Noise radius while cantering, in metres.</summary>
        public float NoiseRadiusCanter = 14f;

        /// <summary>Noise radius while galloping, in metres.</summary>
        public float NoiseRadiusGallop = 22f;

        /// <summary>Radius of the hoof noise a horse at <paramref name="gait" /> reports; halt uses the walk radius.</summary>
        public float NoiseRadiusForGait(HorseGait gait)
        {
            switch (gait)
            {
                case HorseGait.Trot:
                    return NoiseRadiusTrot;
                case HorseGait.Canter:
                    return NoiseRadiusCanter;
                case HorseGait.Gallop:
                    return NoiseRadiusGallop;
                default:
                    return NoiseRadiusWalk;
            }
        }

        /// <summary>Stock riding horse: no per-breed variation yet.</summary>
        public static HorseTuning Default()
        {
            return new HorseTuning();
        }
    }
}
