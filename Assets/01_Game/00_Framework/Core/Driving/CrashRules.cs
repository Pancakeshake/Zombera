// Crash and victim impact rules: car/driver damage, noise, knockdown, kill and speed retention.
using System;

namespace Zombera.Driving
{
    /// <summary>Result of the car hitting a static obstacle.</summary>
    public struct CrashOutcome
    {
        public float CarDamage;
        public float DriverDamage;
        public float NoiseRadius;
    }

    /// <summary>Result of the car hitting a victim (zombie or civilian).</summary>
    public struct VictimHitOutcome
    {
        public float VictimDamage;
        public bool Knockdown;
        public bool Killed;
        public float CarDamage;
        public float SpeedRetention;
    }

    /// <summary>Pure crash resolution; no allocations, no UnityEngine.</summary>
    public static class CrashRules
    {
        public static CrashOutcome Resolve(float impactSpeed, in DrivingSkillEffects fx, DrivingTuning t)
        {
            var overThreshold = MathF.Max(0f, impactSpeed - t.CarDamageMinSpeed);
            var carDamage = t.CarDamageScale * overThreshold * overThreshold * fx.CrashDamageMultiplier;
            var driverDamage = MathF.Max(0f, impactSpeed - t.DriverInjurySpeed)
                * t.DriverDamagePerMps
                * fx.CrashDamageMultiplier;
            var noiseRadius = impactSpeed >= t.CarDamageMinSpeed ? t.CrashRadius : 0f;

            return new CrashOutcome
            {
                CarDamage = carDamage,
                DriverDamage = driverDamage,
                NoiseRadius = noiseRadius
            };
        }

        public static VictimHitOutcome ResolveVictim(float impactSpeed, in DrivingSkillEffects fx, DrivingTuning t)
        {
            if (impactSpeed < 0.5f)
            {
                return new VictimHitOutcome
                {
                    VictimDamage = 0f,
                    Knockdown = false,
                    Killed = false,
                    CarDamage = 0f,
                    SpeedRetention = 1f
                };
            }

            var knockdown = impactSpeed >= t.VictimKnockdownSpeed;
            var killed = impactSpeed >= t.VictimKillSpeed;
            return new VictimHitOutcome
            {
                VictimDamage = t.VictimDamagePerMpsSquared * impactSpeed * impactSpeed,
                Knockdown = knockdown,
                Killed = killed,
                CarDamage = knockdown ? t.CarDamagePerVictimHit * fx.CrashDamageMultiplier : 0f,
                SpeedRetention = knockdown ? t.VictimSpeedRetention : 1f
            };
        }
    }
}
