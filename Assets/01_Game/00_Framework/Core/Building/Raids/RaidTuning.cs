// Every tunable of the raid director and siege sim (PLAN §7A.2 / §7A.3 / §7B). No literals in the tick.
using System;

namespace Zombera.Building
{
    /// <summary>
    /// One serializable set of raid constants. Values are the PLAN §7A.2 defaults; hosts may
    /// copy them into a config asset. Distance is metres, time is game hours, angles are degrees.
    /// </summary>
    [Serializable]
    public struct RaidTuning
    {
        public float HeatRef;
        public float ValueRef;
        public float PressureRef;
        public float RuralCutoffMetres;
        public float NightStartHour;
        public float NightEndHour;
        public float KHeat;
        public float KValue;
        public float KNight;
        public float SizeBase;
        public float SizeHeat;
        public float SizeValue;
        public float SizeNight;
        public int MinRaiders;
        public int MaxRaiders;
        public float CooldownGameHours;
        public float HeatHalfLifeGameHours;
        public float RaidTimeoutGameHours;
        public float DrawRadiusMetres;

        /// <summary>Fractional variance of the trap/tower kill rate; 0 makes the sim fully deterministic from inputs.</summary>
        public float SiegeKillJitter;

        /// <summary>Half-arc around the approach direction that counts as "the approach side".</summary>
        public float ApproachSideHalfAngleDegrees;

        /// <summary>Safety cap for a corrupted/absent offline stamp; 720 game hours = 30 days.</summary>
        public float MaxResolveHours;

        public static RaidTuning CreateDefault()
        {
            return new RaidTuning
            {
                HeatRef = 120f,
                ValueRef = 2000f,
                PressureRef = 20f,
                RuralCutoffMetres = 1500f,
                NightStartHour = 20f,
                NightEndHour = 5f,
                KHeat = 0.35f,
                KValue = 0.30f,
                KNight = 0.35f,
                SizeBase = 8f,
                SizeHeat = 10f,
                SizeValue = 12f,
                SizeNight = 6f,
                MinRaiders = 6,
                MaxRaiders = 40,
                CooldownGameHours = 24f,
                HeatHalfLifeGameHours = 6f,
                RaidTimeoutGameHours = 2f,
                DrawRadiusMetres = 200f,
                SiegeKillJitter = 0.25f,
                ApproachSideHalfAngleDegrees = 90f,
                MaxResolveHours = 720f
            };
        }
    }
}
