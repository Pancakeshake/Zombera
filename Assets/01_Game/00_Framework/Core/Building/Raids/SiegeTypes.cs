// Plain data for the pure siege sim (PLAN §7B): inputs, mutable state and outcome.
using System;

namespace Zombera.Building
{
    /// <summary>One perimeter structure on the side the raiders are approaching.</summary>
    public struct RaidPerimeterStructure
    {
        public float Hp;

        /// <summary>Outward facing angle in degrees (0 = +X), compared with the approach angle.</summary>
        public float FacingAngleDegrees;

        public RaidPerimeterStructure(float hp, float facingAngleDegrees)
        {
            Hp = hp;
            FacingAngleDegrees = facingAngleDegrees;
        }
    }

    /// <summary>
    /// One hour's siege inputs. <see cref="Structures"/> is caller-owned and never mutated; only
    /// the first <see cref="StructureCount"/> entries are read.
    /// </summary>
    public struct SiegeInputs
    {
        public float ArrivalDistanceMetres;
        public float SpeedMetresPerHour;
        public float DamagePerRaiderHour;
        public float TrapKillsPerHour;
        public float TowerKillsPerHour;
        public float ApproachAngleDegrees;
        public RaidPerimeterStructure[] Structures;
        public int StructureCount;
    }

    /// <summary>
    /// Persistent siege state, carried between hourly steps. Create it once with
    /// <see cref="Create"/>; the damage buffer is the only allocation and is reused by every step.
    /// </summary>
    public struct SiegeState
    {
        public float DistanceRemainingMetres;
        public bool Arrived;
        public int RaidersRemaining;
        public int RaidersKilled;
        public int StepsTaken;
        public bool Breached;
        public float TotalDamageDealt;
        public int StructuresBroken;
        public float[] DamageByStructure;
        public int StructureCount;

        /// <summary>Builds the state, seeding the arrival distance and a zeroed damage buffer.</summary>
        public static SiegeState Create(int raiders, in SiegeInputs inputs)
        {
            var count = inputs.Structures == null ? 0 : inputs.StructureCount;
            if (count < 0)
            {
                count = 0;
            }

            if (inputs.Structures != null && count > inputs.Structures.Length)
            {
                count = inputs.Structures.Length;
            }

            var arrivesImmediately = !(inputs.ArrivalDistanceMetres > 0f);
            return new SiegeState
            {
                RaidersRemaining = raiders > 0 ? raiders : 0,
                DamageByStructure = count > 0 ? new float[count] : Array.Empty<float>(),
                StructureCount = count,
                DistanceRemainingMetres = arrivesImmediately ? 0f : inputs.ArrivalDistanceMetres,
                Arrived = arrivesImmediately
            };
        }
    }

    /// <summary>
    /// Result of one <see cref="SiegeSim.Step"/> or a whole <see cref="SiegeSim.Resolve"/> run.
    /// Damage and kill fields cover the call; <see cref="DamageByStructure"/> is the state's
    /// cumulative per-structure buffer (indexed like <see cref="SiegeInputs.Structures"/>).
    /// </summary>
    public readonly struct SiegeOutcome
    {
        public readonly int Steps;
        public readonly float DamageDealt;
        public readonly int RaidersKilled;
        public readonly int RaidersRemaining;
        public readonly bool Arrived;
        public readonly bool Breached;
        public readonly int StructuresBroken;
        public readonly float[] DamageByStructure;
        public readonly int StructureCount;

        public SiegeOutcome(
            int steps,
            float damageDealt,
            int raidersKilled,
            int raidersRemaining,
            bool arrived,
            bool breached,
            int structuresBroken,
            float[] damageByStructure,
            int structureCount)
        {
            Steps = steps;
            DamageDealt = damageDealt;
            RaidersKilled = raidersKilled;
            RaidersRemaining = raidersRemaining;
            Arrived = arrived;
            Breached = breached;
            StructuresBroken = structuresBroken;
            DamageByStructure = damageByStructure;
            StructureCount = structureCount;
        }
    }
}
