// Explosive blast math: linear damage falloff from full at the centre to a floor at the radius, plus
// a fixed-capacity per-root dedupe. Unity-free so the offline NUnit suite drives the same arithmetic.
using System;

namespace Zombera.Combat.Firearms
{
    public static class ExplosiveBlast
    {
        /// <summary>Maximum number of distinct roots one blast can damage.</summary>
        public const int VictimCapacity = 32;

        /// <summary>
        /// Multiplier at <paramref name="distance" /> from the centre: 1 at the centre, falling linearly
        /// to <paramref name="minMultiplier" /> at <paramref name="radius" /> and clamped there after.
        /// A radius of 0 (or less) is inert and returns 0.
        /// </summary>
        public static float FalloffMultiplier(float distance, float radius, float minMultiplier)
        {
            var min = minMultiplier < 0f ? 0f : (minMultiplier > 1f ? 1f : minMultiplier);
            if (!(radius > 0f))
            {
                return 0f;
            }

            var clamped = distance < 0f ? 0f : distance;
            var t = clamped / radius;
            if (t > 1f)
            {
                t = 1f;
            }

            return 1f + ((min - 1f) * t);
        }

        /// <summary>Metres the line-of-sight cast origin sits behind the impact surface, along its normal.</summary>
        public const float LosBackoff = 0.1f;

        /// <summary>Metres trimmed off the far end so the target's own surface is never read as a blocker.</summary>
        public const float LosSkin = 0.05f;

        /// <summary>
        ///     Cast length for one blast line-of-sight test. The impact point lies ON the surface, so the
        ///     origin is pushed <see cref="LosBackoff" /> back along the impact normal: a target behind the
        ///     wall (alignment -1) is measured from further away, never closer, and the backoff is never
        ///     subtracted twice. Returns 0 when the target is inside the skin and no cast is needed.
        /// </summary>
        public static float LosCastDistance(float centreToTargetDistance, float normalAlignment)
        {
            var alignment = normalAlignment < -1f ? -1f : (normalAlignment > 1f ? 1f : normalAlignment);
            var lean = centreToTargetDistance - (alignment * LosBackoff);
            var travel = lean - LosSkin;
            return travel > 0f ? travel : 0f;
        }

        /// <summary>
        ///     True when the first <paramref name="count" /> ray hits contain non-damageable geometry. Units,
        ///     doors and barricades all implement IDamageable, so none of them shields a unit behind it; a
        ///     door or barricade takes its own blast damage from the overlap instead.
        /// </summary>
        public static bool IsBlockedByGeometry(bool[] damageableHits, int count)
        {
            if (damageableHits == null)
            {
                return false;
            }

            var limit = count < damageableHits.Length ? count : damageableHits.Length;
            for (var i = 0; i < limit; i++)
            {
                if (!damageableHits[i])
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>True when <paramref name="victimId" /> is already in the first <paramref name="count" /> entries.</summary>
        public static bool Contains(int[] victimIds, int count, int victimId)
        {
            if (victimIds == null)
            {
                return false;
            }

            var limit = count < victimIds.Length ? count : victimIds.Length;
            for (var i = 0; i < limit; i++)
            {
                if (victimIds[i] == victimId)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Appends a root id once. Returns false for a duplicate or when the fixed buffer is full, so the
        /// caller keeps one damage event per root however many colliders that root owns.
        /// </summary>
        public static bool TryAppend(int[] victimIds, ref int count, int victimId)
        {
            if (victimIds == null || count < 0 || count >= victimIds.Length)
            {
                return false;
            }

            if (Contains(victimIds, count, victimId))
            {
                return false;
            }

            victimIds[count] = victimId;
            count++;
            return true;
        }
    }
}
