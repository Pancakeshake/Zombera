// Heat accumulation for raids (PLAN §7A.1): noise weighted by radius, exponential decay.
using System;

namespace Zombera.Building
{
    /// <summary>
    /// Accumulated raid heat. A noise event contributes its radius as the weight (a gunshot's
    /// wide radius therefore heats the base far more than footsteps), and heat halves every
    /// <see cref="RaidTuning.HeatHalfLifeGameHours"/> (6 h by default).
    /// </summary>
    public struct HeatAccumulator
    {
        public HeatAccumulator(float initialHeat)
        {
            Value = initialHeat > 0f ? initialHeat : 0f;
        }

        public float Value { get; private set; }

        /// <summary>Adds one noise event. Radius is the weight; non-positive radii are ignored.</summary>
        public void AddNoise(float radiusMeters)
        {
            if (!(radiusMeters > 0f))
            {
                return;
            }

            Value += radiusMeters;
        }

        /// <summary>Exponential decay using the tuning half-life.</summary>
        public void Decay(float elapsedGameHours, in RaidTuning tuning)
        {
            Decay(elapsedGameHours, tuning.HeatHalfLifeGameHours);
        }

        /// <summary>
        /// Exponential decay: value × 0.5^(elapsed / halfLife). Negative/NaN elapsed and a
        /// non-positive half-life are no-ops, and the value is never allowed below zero.
        /// </summary>
        public void Decay(float elapsedGameHours, float halfLifeGameHours)
        {
            if (!(elapsedGameHours > 0f) || !(halfLifeGameHours > 0f))
            {
                return;
            }

            Value *= MathF.Pow(0.5f, elapsedGameHours / halfLifeGameHours);
            if (Value < 0f)
            {
                Value = 0f;
            }
        }

        public void Reset()
        {
            Value = 0f;
        }
    }
}
