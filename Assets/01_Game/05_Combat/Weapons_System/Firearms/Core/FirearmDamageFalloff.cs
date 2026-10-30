// Damage multiplier by distance: flat to effective range, linear to minimum at max range, zero past it.
using System;

namespace Zombera.Combat.Firearms
{
    public static class FirearmDamageFalloff
    {
        public static float Multiplier(float distance, float effectiveRange, float maxRange, float minMultiplier)
        {
            var min = minMultiplier < 0f ? 0f : (minMultiplier > 1f ? 1f : minMultiplier);

            if (distance <= effectiveRange)
            {
                return 1f;
            }

            if (distance > maxRange)
            {
                return 0f;
            }

            var span = maxRange - effectiveRange;
            if (!(span > 0f))
            {
                return min;
            }

            var t = (distance - effectiveRange) / span;
            if (t < 0f)
            {
                t = 0f;
            }
            else if (t > 1f)
            {
                t = 1f;
            }

            return 1f + ((min - 1f) * t);
        }
    }
}
