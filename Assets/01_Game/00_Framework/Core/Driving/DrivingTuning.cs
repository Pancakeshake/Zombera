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
    }
}
