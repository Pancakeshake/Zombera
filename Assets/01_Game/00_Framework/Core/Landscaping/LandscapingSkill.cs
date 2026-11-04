// Landscaping skill effects. Pure functions of eased01, because SkillProgressionCurve
// is not in this tree (the board supplies the eased value). Precision noise is a
// deterministic SplitMix64 hash, not an RNG, so a reload reproduces the surface.
using System;

namespace Zombera.Landscaping
{
    public static class LandscapingSkill
    {
        // Allocated by GrandPlan (shared note skill-ids.md): UnitStatKey.Landscaping = 22,
        // UnitSkillType.Landscaping = 16. Never append skill ids outside that registry.
        public const int UnitStatKeyId = 22;
        public const int UnitSkillTypeId = 16;

        public static float SpeedMultiplier(float eased01)
        {
            return 1f + Clamp01(eased01);
        }

        public static float FlattenSigma(float eased01)
        {
            return 0.20f * (1f - Clamp01(eased01)) + 0.02f;
        }

        public static float MaxVolume(float eased01)
        {
            return 200f * (1f + 4f * Clamp01(eased01));
        }

        public static float MaxDepth(float eased01)
        {
            return 2f + 4f * Clamp01(eased01);
        }

        public static float MaxHeight(float eased01)
        {
            return 2f + 4f * Clamp01(eased01);
        }

        public static float MaxBrushSide(float eased01)
        {
            return 16f + 48f * Clamp01(eased01);
        }

        /// <summary>Sigma-times-hash in [-sigma, +sigma], deterministic per (job, cell).</summary>
        public static float PrecisionOffset(long jobId, long cellKey, float eased01)
        {
            return FlattenSigma(eased01) * SignedHash(jobId, cellKey);
        }

        private static float Clamp01(float value)
        {
            if (value <= 0f)
            {
                return 0f;
            }

            if (value >= 1f)
            {
                return 1f;
            }

            return value;
        }

        private static float SignedHash(long jobId, long cellKey)
        {
            ulong mixed = Mix((ulong)jobId ^ Mix((ulong)cellKey));
            uint top24 = (uint)(mixed >> 40);
            float unit = top24 * (1f / 16777216f);
            return unit * 2f - 1f;
        }

        private static ulong Mix(ulong z)
        {
            z += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }
}
