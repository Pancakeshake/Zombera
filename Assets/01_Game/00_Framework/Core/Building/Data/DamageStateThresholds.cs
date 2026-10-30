// HP-band damage states and their perception transmission values (PLAN §4.5 / §7.4).
using System;

namespace Zombera.Building
{
    /// <summary>
    /// Damage bands: 100..66% Intact, 66..33% Damaged, 33..0% Critical, 0 Broken.
    /// Boundary rule: a fraction exactly on 0.66 is Intact and exactly on 0.33 is Damaged,
    /// because each band is inclusive of its lower edge (the upper edge belongs to the next band).
    /// </summary>
    public static class DamageStateThresholds
    {
        public const float IntactMinFraction = 0.66f;
        public const float DamagedMinFraction = 0.33f;
        public const float BrokenFraction = 0f;

        private static readonly float[] SightTransmission =
        {
            0f, 0.35f, 0.7f, 1f
        };

        private static readonly float[] SoundTransmission =
        {
            0f, 0.35f, 0.6f, 1f
        };

        /// <summary>Classifies an HP fraction (1 = full, 0 = broken).</summary>
        public static DamageState Classify(float hpFraction)
        {
            if (hpFraction >= IntactMinFraction)
            {
                return DamageState.Intact;
            }

            if (hpFraction >= DamagedMinFraction)
            {
                return DamageState.Damaged;
            }

            return hpFraction > BrokenFraction ? DamageState.Critical : DamageState.Broken;
        }

        /// <summary>Classifies an absolute HP value against its maximum.</summary>
        public static DamageState ClassifyFromHp(float hp, float maxHp)
        {
            if (maxHp <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(maxHp), "Max HP must be positive.");
            }

            var safeHp = hp < 0f ? 0f : hp;
            return Classify(safeHp / maxHp);
        }

        /// <summary>Sight transmission 0..1 for a damage state (§7.4 values).</summary>
        public static float SightTransmission01(DamageState state) => ValueAt(SightTransmission, state, nameof(state));

        /// <summary>Sound transmission 0..1 for a damage state (§7.4 values).</summary>
        public static float SoundTransmission01(DamageState state) => ValueAt(SoundTransmission, state, nameof(state));

        /// <summary>The occluder contribution of a damaged piece; Broken counts as open.</summary>
        public static OccluderProfile Transmission(DamageState state)
        {
            return new OccluderProfile(
                SightTransmission01(state),
                SoundTransmission01(state),
                state == DamageState.Broken);
        }

        private static float ValueAt(float[] values, DamageState state, string paramName)
        {
            var index = (int)state;
            if (index < 0 || index >= values.Length)
            {
                throw new ArgumentOutOfRangeException(paramName, state, "Unknown damage state.");
            }

            return values[index];
        }
    }
}
