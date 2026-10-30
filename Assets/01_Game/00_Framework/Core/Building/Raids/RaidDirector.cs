// Pure raid director: one evaluation per game hour per base (PLAN §7A.2). No allocation.
using System;

namespace Zombera.Building
{
    /// <summary>
    /// Implements the PLAN §7A.2 probability and company-size formula exactly:
    /// chance = clamp01(kHeat·heat01 + kValue·value01 + kNight·night01·pressure01) and
    /// n = clamp(round(sizeBase + sizeHeat·heat01 + sizeValue·value01 + sizeNight·night01), 6, 40).
    /// Gates (outbreak, cooldown, structures, turned available) are checked before any draw.
    /// </summary>
    public static class RaidDirector
    {
        /// <summary>heat01 = 1 − exp(−heat / heatRef), clamped to 0..1.</summary>
        public static float Heat01(float heat, in RaidTuning tuning)
        {
            if (!(heat > 0f))
            {
                return 0f;
            }

            if (!(tuning.HeatRef > 0f))
            {
                return 1f;
            }

            return Clamp01(1f - MathF.Exp(-heat / tuning.HeatRef));
        }

        /// <summary>value01 = 1 − exp(−baseValue / valueRef), clamped to 0..1.</summary>
        public static float Value01(float baseValue, in RaidTuning tuning)
        {
            if (!(baseValue > 0f))
            {
                return 0f;
            }

            if (!(tuning.ValueRef > 0f))
            {
                return 1f;
            }

            return Clamp01(1f - MathF.Exp(-baseValue / tuning.ValueRef));
        }

        /// <summary>
        /// Rural falloff is linear from 1 at the base to 0 at the cutoff (1500 m by default):
        /// falloff = clamp01(1 − distance / cutoff).
        /// </summary>
        public static float RuralFalloff(float distanceMetres, in RaidTuning tuning)
        {
            if (!(distanceMetres > 0f))
            {
                return 1f;
            }

            if (!(tuning.RuralCutoffMetres > 0f))
            {
                return 0f;
            }

            return Clamp01(1f - distanceMetres / tuning.RuralCutoffMetres);
        }

        /// <summary>
        /// pressure01 = clamp01(zombiesNear / pressureRef). Inside a settlement that count is the
        /// local population; rural bases pass the nearest settlement's pressure and it is scaled
        /// by <see cref="RuralFalloff"/>, reaching 0 at the cutoff.
        /// </summary>
        public static float Pressure01(in RaidInputs inputs, in RaidTuning tuning)
        {
            var pressure = inputs.ZombiesNear > 0f ? inputs.ZombiesNear : 0f;
            if (inputs.IsRural)
            {
                pressure *= RuralFalloff(inputs.NearestSettlementDistanceMetres, tuning);
            }

            if (!(pressure > 0f))
            {
                return 0f;
            }

            if (!(tuning.PressureRef > 0f))
            {
                return 1f;
            }

            return Clamp01(pressure / tuning.PressureRef);
        }

        /// <summary>True inside the configured night window; 20:00–05:00 by default, end exclusive.</summary>
        public static bool IsNight(float hour, in RaidTuning tuning)
        {
            if (float.IsNaN(hour))
            {
                return false;
            }

            var normalisedHour = NormaliseHour(hour);
            var start = NormaliseHour(tuning.NightStartHour);
            var end = NormaliseHour(tuning.NightEndHour);
            if (start == end)
            {
                return false;
            }

            return start < end
                ? normalisedHour >= start && normalisedHour < end
                : normalisedHour >= start || normalisedHour < end;
        }

        /// <summary>night01 is 1 inside the night window and 0 outside it.</summary>
        public static float Night01(float hour, in RaidTuning tuning)
        {
            return IsNight(hour, tuning) ? 1f : 0f;
        }

        /// <summary>The exact §7A.2 chance, before the random roll.</summary>
        public static float Chance01(in RaidInputs inputs, in RaidTuning tuning)
        {
            var chance = tuning.KHeat * Heat01(inputs.Heat, tuning)
                + tuning.KValue * Value01(inputs.BaseValue, tuning)
                + tuning.KNight * Night01(inputs.Hour, tuning) * Pressure01(inputs, tuning);
            return Clamp01(chance);
        }

        /// <summary>The §7A.2 company size after the 6..40 clamp but before the turned cap.</summary>
        public static int SizeBeforeTurnedCap(in RaidInputs inputs, in RaidTuning tuning)
        {
            var size = tuning.SizeBase
                + tuning.SizeHeat * Heat01(inputs.Heat, tuning)
                + tuning.SizeValue * Value01(inputs.BaseValue, tuning)
                + tuning.SizeNight * Night01(inputs.Hour, tuning);
            var rounded = (int)MathF.Floor(size + 0.5f);
            return ClampInt(rounded, tuning.MinRaiders, tuning.MaxRaiders);
        }

        /// <summary>
        /// Evaluates one base for one game hour. A gate failure (or zero turned available) never
        /// consumes a draw; an eligible evaluation always consumes exactly one, so the stream is
        /// reproducible from (worldSeed, baseId, gameHour).
        /// </summary>
        public static RaidDecision Evaluate(in RaidInputs inputs, in RaidTuning tuning, ref DeterministicRandom rng)
        {
            if (!inputs.OutbreakActive)
            {
                return Reject(RaidReason.OutbreakInactive);
            }

            if (inputs.GameHour < inputs.CooldownUntilGameHour)
            {
                return Reject(RaidReason.Cooldown);
            }

            if (!inputs.HasStructures)
            {
                return Reject(RaidReason.NoStructures);
            }

            var chance = Chance01(inputs, tuning);

            if (inputs.NearestSettlementTurned <= 0)
            {
                return new RaidDecision(false, 0, chance, RaidReason.NoTurnedAvailable);
            }

            var size = SizeBeforeTurnedCap(inputs, tuning);
            if (size > inputs.NearestSettlementTurned)
            {
                size = inputs.NearestSettlementTurned;
            }

            var roll = rng.NextFloat01();
            if (roll >= chance)
            {
                return new RaidDecision(false, 0, chance, RaidReason.ChanceFailed);
            }

            return new RaidDecision(true, size, chance, RaidReason.None);
        }

        private static RaidDecision Reject(RaidReason reason)
        {
            return new RaidDecision(false, 0, 0f, reason);
        }

        private static float NormaliseHour(float hour)
        {
            var normalised = hour % 24f;
            if (normalised < 0f)
            {
                normalised += 24f;
            }

            return normalised;
        }

        private static float Clamp01(float value)
        {
            if (value < 0f)
            {
                return 0f;
            }

            return value > 1f ? 1f : value;
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (max < min)
            {
                max = min;
            }

            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }
    }
}
