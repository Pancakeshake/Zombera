// Pure one-hour siege steps and offline resolve (PLAN §7B.2). Deterministic per (inputs, seed).
using System;

namespace Zombera.Building
{
    /// <summary>
    /// Hourly siege arithmetic: raiders walk until arrival, then their damage-per-hour is applied
    /// weakest-first to perimeter structures on the approach side; traps and towers then kill
    /// raiders. <see cref="Step"/> never allocates — create the state once with
    /// <see cref="SiegeState.Create"/>. The random stream is used only for the trap/tower kill
    /// variance, so a zero jitter is fully input-deterministic.
    /// </summary>
    public static class SiegeSim
    {
        /// <summary>Runs exactly one game hour.</summary>
        public static SiegeOutcome Step(
            ref SiegeState state,
            in SiegeInputs inputs,
            in RaidTuning tuning,
            ref DeterministicRandom rng)
        {
            var structureCount = ResolveStructureCount(inputs);
            if (structureCount > 0 &&
                (state.DamageByStructure == null || state.DamageByStructure.Length < structureCount))
            {
                // Documented guard: creating the buffer here would allocate inside the tick.
                return BuildOutcome(state, 0f, 0, 0);
            }

            state.StructureCount = structureCount;
            state.StepsTaken++;

            Advance(ref state, in inputs);

            var damageDealt = 0f;
            var raidersKilled = 0;
            if (state.Arrived)
            {
                damageDealt = ApplyDamage(ref state, in inputs, in tuning, structureCount);
                RefreshBreach(ref state, in inputs, structureCount);
                raidersKilled = ApplyDefences(ref state, in inputs, in tuning, ref rng);
            }

            return BuildOutcome(state, damageDealt, raidersKilled, 1);
        }

        /// <summary>
        /// Advances whole game hours, one <see cref="Step"/> each. A negative, zero or NaN stamp
        /// is the PLAN §7B.1 "clamped to ≥ 0" guard: it runs zero steps instead of throwing, and
        /// an infinite stamp is capped by <see cref="RaidTuning.MaxResolveHours"/>.
        /// </summary>
        public static SiegeOutcome Resolve(
            float elapsedHours,
            ref SiegeState state,
            in SiegeInputs inputs,
            in RaidTuning tuning,
            ref DeterministicRandom rng)
        {
            var hours = WholeHoursToRun(elapsedHours, in tuning);
            if (hours <= 0)
            {
                return BuildOutcome(state, 0f, 0, 0);
            }

            var damageBefore = state.TotalDamageDealt;
            var killedBefore = state.RaidersKilled;
            var executed = 0;

            for (var i = 0; i < hours; i++)
            {
                var step = Step(ref state, in inputs, in tuning, ref rng);
                if (step.Steps == 0)
                {
                    break;
                }

                executed++;
            }

            return BuildOutcome(
                state,
                state.TotalDamageDealt - damageBefore,
                state.RaidersKilled - killedBefore,
                executed);
        }

        private static void Advance(ref SiegeState state, in SiegeInputs inputs)
        {
            if (state.Arrived || !(inputs.SpeedMetresPerHour > 0f))
            {
                return;
            }

            state.DistanceRemainingMetres -= inputs.SpeedMetresPerHour;
            if (state.DistanceRemainingMetres <= 0f)
            {
                state.DistanceRemainingMetres = 0f;
                state.Arrived = true;
            }
        }

        private static float ApplyDamage(
            ref SiegeState state,
            in SiegeInputs inputs,
            in RaidTuning tuning,
            int structureCount)
        {
            if (state.RaidersRemaining <= 0 || !(inputs.DamagePerRaiderHour > 0f))
            {
                return 0f;
            }

            var remainingDamage = state.RaidersRemaining * inputs.DamagePerRaiderHour;
            var damageDealt = 0f;

            // Each pass breaks at most one structure, so count + 1 passes bound the loop.
            var guard = structureCount + 1;
            while (remainingDamage > 0f && guard-- > 0)
            {
                var index = FindWeakestOnApproachSide(in inputs, in state, in tuning, structureCount);
                if (index < 0)
                {
                    break;
                }

                var structure = inputs.Structures[index];
                var remainingHp = structure.Hp - state.DamageByStructure[index];
                if (!(remainingHp > 0f))
                {
                    state.DamageByStructure[index] = structure.Hp;
                    continue;
                }

                var applied = remainingDamage < remainingHp ? remainingDamage : remainingHp;
                state.DamageByStructure[index] += applied;
                state.TotalDamageDealt += applied;
                remainingDamage -= applied;
                damageDealt += applied;
            }

            return damageDealt;
        }

        private static int FindWeakestOnApproachSide(
            in SiegeInputs inputs,
            in SiegeState state,
            in RaidTuning tuning,
            int structureCount)
        {
            var bestIndex = -1;
            var bestRemainingHp = 0f;

            for (var i = 0; i < structureCount; i++)
            {
                var structure = inputs.Structures[i];
                if (!IsOnApproachSide(structure.FacingAngleDegrees, inputs.ApproachAngleDegrees, in tuning))
                {
                    continue;
                }

                var remainingHp = structure.Hp - state.DamageByStructure[i];
                if (!(remainingHp > 0f))
                {
                    continue;
                }

                if (bestIndex < 0 || remainingHp < bestRemainingHp)
                {
                    bestIndex = i;
                    bestRemainingHp = remainingHp;
                }
            }

            return bestIndex;
        }

        private static int ApplyDefences(
            ref SiegeState state,
            in SiegeInputs inputs,
            in RaidTuning tuning,
            ref DeterministicRandom rng)
        {
            if (state.RaidersRemaining <= 0)
            {
                return 0;
            }

            var nominalKills = inputs.TrapKillsPerHour + inputs.TowerKillsPerHour;
            if (!(nominalKills > 0f))
            {
                return 0;
            }

            var roll = 1f;
            if (tuning.SiegeKillJitter > 0f)
            {
                roll += tuning.SiegeKillJitter * (2f * rng.NextFloat01() - 1f);
            }

            var kills = (int)MathF.Floor(nominalKills * roll + 0.5f);
            if (kills < 0)
            {
                kills = 0;
            }

            if (kills > state.RaidersRemaining)
            {
                kills = state.RaidersRemaining;
            }

            state.RaidersRemaining -= kills;
            state.RaidersKilled += kills;
            return kills;
        }

        private static void RefreshBreach(ref SiegeState state, in SiegeInputs inputs, int structureCount)
        {
            var broken = 0;
            for (var i = 0; i < structureCount; i++)
            {
                if (state.DamageByStructure[i] >= inputs.Structures[i].Hp)
                {
                    broken++;
                }
            }

            state.StructuresBroken = broken;
            state.Breached = broken > 0;
        }

        private static bool IsOnApproachSide(
            float facingAngleDegrees,
            float approachAngleDegrees,
            in RaidTuning tuning)
        {
            var halfArc = tuning.ApproachSideHalfAngleDegrees;
            if (!(halfArc > 0f) || halfArc >= 180f)
            {
                return true;
            }

            return AngleDifferenceDegrees(facingAngleDegrees, approachAngleDegrees) <= halfArc;
        }

        private static float AngleDifferenceDegrees(float a, float b)
        {
            var difference = (a - b) % 360f;
            if (difference < 0f)
            {
                difference += 360f;
            }

            return difference > 180f ? 360f - difference : difference;
        }

        private static int WholeHoursToRun(float elapsedHours, in RaidTuning tuning)
        {
            if (!(elapsedHours > 0f))
            {
                return 0;
            }

            var maxHours = tuning.MaxResolveHours > 0f ? tuning.MaxResolveHours : 0f;
            var capped = elapsedHours;
            if (float.IsInfinity(capped) || capped > maxHours)
            {
                capped = maxHours;
            }

            var whole = MathF.Floor(capped);
            return whole > 0f ? (int)whole : 0;
        }

        private static int ResolveStructureCount(in SiegeInputs inputs)
        {
            if (inputs.Structures == null || inputs.StructureCount <= 0)
            {
                return 0;
            }

            return inputs.StructureCount > inputs.Structures.Length
                ? inputs.Structures.Length
                : inputs.StructureCount;
        }

        private static SiegeOutcome BuildOutcome(SiegeState state, float damageDealt, int raidersKilled, int steps)
        {
            return new SiegeOutcome(
                steps,
                damageDealt,
                raidersKilled,
                state.RaidersRemaining,
                state.Arrived,
                state.Breached,
                state.StructuresBroken,
                state.DamageByStructure,
                state.StructureCount);
        }
    }
}
