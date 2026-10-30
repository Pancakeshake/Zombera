// Skill-curve seam plus the exact shared ease-out formula, so P0 does not depend on the Skills folder.
using System;

namespace Zombera.Jobs
{
    public interface ISkillCurve
    {
        float Eased(int level);
    }

    public sealed class DefaultSkillCurve : ISkillCurve
    {
        public const float EaseExponent = 1.5849625f;

        public static readonly DefaultSkillCurve Instance = new DefaultSkillCurve();

        public float Eased(int level)
        {
            var t = (level - 1f) / 99f;
            if (t < 0f)
            {
                t = 0f;
            }
            else if (t > 1f)
            {
                t = 1f;
            }

            var remaining = 1f - t;
            return 1f - (float)Math.Pow(remaining, EaseExponent);
        }
    }
}
