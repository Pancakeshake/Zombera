// Drive-skill tuning: level endpoints, crash/victim rules, noise radii and XP rates.
namespace Zombera.Driving
{
    /// <summary>Designer tuning for the Driving skill and its crash/noise/XP side effects.</summary>
    public sealed class DrivingTuning
    {
        public float TopSpeedAtMin = 0.70f;
        public float TopSpeedAtMax = 1.00f;
        public float AccelAtMin = 0.80f;
        public float AccelAtMax = 1.00f;
        public float HandlingAtMin = 0.75f;
        public float HandlingAtMax = 1.00f;
        public float CrashDamageAtMin = 1.00f;
        public float CrashDamageAtMax = 0.50f;
        public float HotwireSecondsAtMin = 12f;
        public float HotwireSecondsAtMax = 3f;
        public float RepairSecondsAtMin = 20f;
        public float RepairSecondsAtMax = 6f;
        public float RepairFractionAtMin = 0.4f;
        public float RepairFractionAtMax = 1f;
        public float RepairXp = 3f;
        public int ArmourMaxLevel = 3;
        public float ArmourReductionPerLevel = 0.2f;
        public float ArmourFitSecondsAtMin = 15f;
        public float ArmourFitSecondsAtMax = 5f;
        public float ArmourFitXp = 3f;
        public float AlarmChanceAtMin = 0.45f;
        public float AlarmChanceAtMax = 0.05f;
        public float NoiseAtMin = 1.00f;
        public float NoiseAtMax = 0.80f;

        public float CarDamageMinSpeed = 3f;
        public float CarDamageScale = 0.35f;
        public float DriverInjurySpeed = 15f;
        public float DriverDamagePerMps = 2.5f;
        public float ImpactRestitution = 0.1f;

        public float VictimKnockdownSpeed = 4f;
        public float VictimDamagePerMpsSquared = 0.9f;
        public float VictimKillSpeed = 14f;
        public float CarDamagePerVictimHit = 3f;
        public float VictimSpeedRetention = 0.85f;

        /// <summary>Below this planar speed the footprint scan is skipped entirely.</summary>
        public float VictimMinSpeed = 2f;

        /// <summary>Extra reach around the bodywork for a victim's centre point.</summary>
        public float VictimFootprintPadding = 0.3f;

        /// <summary>Seconds one body is immune to a second hit from the same moving car.</summary>
        public float VictimRehitSeconds = 1f;

        /// <summary>Knockback impulse per metre per second of impact speed.</summary>
        public float VictimKnockbackPerMps = 1.2f;

        /// <summary>Seconds a detached civilian body stays in the fling before it returns to the pool.</summary>
        public float CivilianBodySeconds = 4f;

        /// <summary>Extra reach around the car footprint that lets a zombie at a bumper count.</summary>
        public float ZombieCarContactPadding = 1f;

        /// <summary>Car damage per zombie in contact, applied once per tick.</summary>
        public float ZombieCarDamagePerSecond = 4f;

        /// <summary>Seconds between zombie-contact damage ticks while a driver is seated.</summary>
        public float ZombieCarTickSeconds = 0.5f;

        public float EngineNoiseIdleRadius = 12f;
        public float EngineNoiseMaxRadius = 35f;
        public float HornRadius = 40f;
        public float CrashRadius = 30f;
        public float AlarmRadius = 45f;

        public float XpPerMeter = 0.04f;
        public float MinXpSpeed = 3f;
        public float XpFlushMeters = 25f;
        public float HotwireSuccessXp = 2f;
        public float CleanRunMeters = 200f;
        public float CleanRunSpeedFraction = 0.6f;
        public float CleanRunXp = 1f;

        /// <summary>How far a saved home may move and still count as the same parked spot (metres).</summary>
        public float RestoreHomeToleranceMeters = 1f;

        /// <summary>
        ///     Radius reserved around each restored car in the traffic system: a car's half-length plus a
        ///     spawning traffic car's half-length, with margin (metres).
        /// </summary>
        public float RestoreExclusionRadiusMeters = 5f;
    }
}
