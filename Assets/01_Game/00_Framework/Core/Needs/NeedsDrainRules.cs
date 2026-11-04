// Pure amount rule for needs damage: a fraction of max health, with no stat, XP or AI side effects.
using System;

namespace Zombera.Needs
{
    public static class NeedsDrainRules
    {
        /// <summary>
        ///     Health removed by a needs drain. Invalid, zero and negative inputs remove nothing; the
        ///     fraction is capped at 1 so one hour's step can never remove more than the whole pool.
        /// </summary>
        public static float AmountFor(float maxHealth, float fractionOfMax)
        {
            if (!(maxHealth > 0f) || !(fractionOfMax > 0f) ||
                float.IsNaN(maxHealth) || float.IsNaN(fractionOfMax) ||
                float.IsInfinity(maxHealth) || float.IsInfinity(fractionOfMax))
            {
                return 0f;
            }

            var fraction = fractionOfMax > 1f ? 1f : fractionOfMax;
            return maxHealth * fraction;
        }
    }
}
