// Shared front-loaded (ease-out) skill curve for guns and melee; pure C#, no UnityEngine types.
using System;

namespace Zombera.Characters
{
    public static class SkillProgressionCurve
    {
        /// <summary>log2(3): at the 50.5 midpoint of the 1..100 range the curve has gained exactly 2/3.</summary>
        public const float EaseExponent = 1.5849625f;

        private const float MinLevel = 1f;
        private const float MaxLevel = 100f;

        /// <summary>Skill level 1..100 mapped to 0..1 (clamped); 1 = untrained, 100 = mastered.</summary>
        public static float Normalize(float level)
        {
            var t = (level - MinLevel) / (MaxLevel - MinLevel);
            if (t < 0f)
            {
                return 0f;
            }

            return t > 1f ? 1f : t;
        }

        /// <summary>Ease-out of <see cref="Normalize"/>: 1 - (1 - t)^log2(3), so Eased(1)=0 and Eased(100)=1.</summary>
        public static float Eased(float level)
        {
            var remaining = 1f - Normalize(level);
            return 1f - (float)Math.Pow(remaining, EaseExponent);
        }
    }
}
