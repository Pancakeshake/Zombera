// Target picking for UMA Zombies' AttackStructure state (PLAN §7.2 / §7A.4).
using System;

namespace Zombera.Building
{
    /// <summary>
    /// One attackable perimeter structure supplied by a host. <see cref="Index"/> is the host's
    /// id; <see cref="Position"/> is world space; <see cref="Broken"/> structures are ignored.
    /// </summary>
    public readonly struct RaidTargetCandidate
    {
        public readonly int Index;
        public readonly Vec3 Position;
        public readonly float Hp;
        public readonly float MaxHp;
        public readonly bool Broken;

        public RaidTargetCandidate(int index, Vec3 position, float hp, float maxHp, bool broken)
        {
            Index = index;
            Position = position;
            Hp = hp;
            MaxHp = maxHp;
            Broken = broken;
        }

        public float HpFraction => MaxHp > 0f ? Hp / MaxHp : (Broken ? 0f : 1f);
    }

    /// <summary>
    /// Pure target rules for the raid's AttackStructure state: nearest non-broken structure
    /// inside the base radius, ties broken by the lower HP fraction (so a damaged wall is
    /// finished before a fresh one).
    /// </summary>
    public static class RaidTargetRules
    {
        /// <summary>
        /// Returns the chosen candidate's <see cref="RaidTargetCandidate.Index"/>, or -1 when no
        /// non-broken candidate lies inside the radius. Distances are measured in XZ; iteration
        /// order breaks a complete tie.
        /// </summary>
        public static int PickTarget(
            Vec3 from,
            Vec3 baseCentre,
            float radius,
            ReadOnlySpan<RaidTargetCandidate> candidates)
        {
            if (!(radius >= 0f) || candidates.Length == 0)
            {
                return -1;
            }

            var radiusSquared = radius * radius;
            var bestIndex = -1;
            var bestDistanceSquared = 0f;
            var bestHpFraction = 0f;

            for (var i = 0; i < candidates.Length; i++)
            {
                var candidate = candidates[i];
                if (candidate.Broken)
                {
                    continue;
                }

                var toBaseX = candidate.Position.X - baseCentre.X;
                var toBaseZ = candidate.Position.Z - baseCentre.Z;
                if (toBaseX * toBaseX + toBaseZ * toBaseZ > radiusSquared)
                {
                    continue;
                }

                var fromX = candidate.Position.X - from.X;
                var fromZ = candidate.Position.Z - from.Z;
                var distanceSquared = fromX * fromX + fromZ * fromZ;
                var hpFraction = candidate.HpFraction;

                var nearer = distanceSquared < bestDistanceSquared;
                var tiedAndWeaker = distanceSquared == bestDistanceSquared && hpFraction < bestHpFraction;
                if (bestIndex >= 0 && !nearer && !tiedAndWeaker)
                {
                    continue;
                }

                bestIndex = candidate.Index;
                bestDistanceSquared = distanceSquared;
                bestHpFraction = hpFraction;
            }

            return bestIndex;
        }

        /// <summary>
        /// §7A.3 timeout: give up after the configured raid timeout (2 game hours by default)
        /// without damage dealt. Non-positive elapsed progress never gives up.
        /// </summary>
        public static bool ShouldGiveUp(float secondsWithoutProgress, in RaidTuning tuning)
        {
            if (!(secondsWithoutProgress > 0f))
            {
                return false;
            }

            if (!(tuning.RaidTimeoutGameHours > 0f))
            {
                return true;
            }

            return secondsWithoutProgress >= tuning.RaidTimeoutGameHours * 3600f;
        }

        /// <summary>
        /// §7A.4 false-partial rule: a NavMesh path partial only means "at the wall" when its
        /// last corner is inside the base footprint + margin. A partial that ends outside is a
        /// false partial at an unloaded seam or an unrelated obstruction — raiders must keep
        /// moving instead of switching to AttackStructure.
        /// </summary>
        public static bool IsAtWall(bool lastCornerInsideFootprint)
        {
            return lastCornerInsideFootprint;
        }
    }
}
