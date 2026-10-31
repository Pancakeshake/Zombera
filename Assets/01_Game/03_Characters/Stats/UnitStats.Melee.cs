// Scope: Melee P2 confirmed-hit / kill / takedown XP. One Record API for both melee and Shooting;
// per-skill 8-target falloff lives here so a caller cannot award without it.
using System.Collections.Generic;

namespace Zombera.Characters
{
    public sealed partial class UnitStats
    {
        // One ring per skill: a hit that pays both Melee and Strength must not advance the same
        // ring twice, or Strength would always be paid at the second-hit (60%) rate.
        private readonly TargetXpFalloff _meleeFalloff = new();
        private readonly TargetXpFalloff _shootingFalloff = new();
        private readonly TargetXpFalloff _strengthFalloff = new();

        // Extended owners and bases without a named ring share this lazily created map. It stays null
        // until the first such hit, so a unit that never touches a table row allocates nothing.
        private Dictionary<UnitStatKey, TargetXpFalloff> _extendedFalloffs;

        private const float MeleeTakedownAssassinateXp = 10f;
        private const float MeleeTakedownKnockoutXp = 6f;

        /// <summary>
        ///     Records ONE confirmed hit and returns the XP actually awarded (after the per-target ring).
        /// </summary>
        /// <param name="skill">
        ///     The stat to train. Melee, Shooting and Strength are accepted, as is any table row (which
        ///     also pays its base); other named stats return 0 so a caller cannot use this path to
        ///     bypass their own trigger.
        /// </param>
        /// <param name="targetId">Instance id of the damaged unit.</param>
        /// <param name="targetEligible">
        ///     Caller-computed: the target was alive, hostile, not downed/ragdoll, and the damage this
        ///     call describes was greater than zero. False awards nothing and does not consume a ring slot.
        /// </param>
        /// <param name="baseXp">Award before the ring; use the PLAN §3 table.</param>
        /// <param name="nowSeconds">Caller clock (seconds); the ring resets after 60 s idle.</param>
        public float RecordConfirmedHit(UnitStatKey skill, int targetId, bool targetEligible, float baseXp,
            float nowSeconds)
        {
            if (!targetEligible || baseXp <= 0f) return 0f;

            var owner = ResolveFalloffOwner(skill);
            if (!IsAcceptedHitOwner(owner, skill)) return 0f;

            var falloff = FalloffFor(owner);
            if (falloff == null) return 0f;

            var awarded = baseXp * falloff.NextMultiplier(targetId, nowSeconds);
            if (awarded <= 0f) return 0f;

            AddExperienceInternal(owner, awarded);
            if (skill != owner) AddExperienceInternal(skill, awarded);
            return awarded;
        }

        private static UnitStatKey ResolveFalloffOwner(UnitStatKey skill)
        {
            return UnitStatCatalog.TryGetBase(skill, out var baseKey) ? baseKey : skill;
        }

        private static bool IsAcceptedHitOwner(UnitStatKey owner, UnitStatKey skill)
        {
            if (owner is UnitStatKey.Melee or UnitStatKey.Shooting or UnitStatKey.Strength) return true;
            return UnitStatCatalog.IsExtended(skill);
        }

        /// <summary>
        ///     Records the lethal application only. Kill XP is flat (it is not a hit the ring should
        ///     diminish) and pays once because the caller reaches it only on the killing application.
        ///     A table row also pays its base; other named stats still return 0.
        /// </summary>
        public float RecordKill(UnitStatKey skill, int targetId, bool targetEligible, float baseXp,
            float nowSeconds)
        {
            if (!targetEligible || baseXp <= 0f) return 0f;
            if (!IsAcceptedKillStat(skill)) return 0f;

            if (UnitStatCatalog.TryGetBase(skill, out var baseKey)) AddExperienceInternal(baseKey, baseXp);
            AddExperienceInternal(skill, baseXp);
            return baseXp;
        }

        private static bool IsAcceptedKillStat(UnitStatKey skill)
        {
            return skill is UnitStatKey.Melee or UnitStatKey.Shooting or UnitStatKey.Strength
                   || UnitStatCatalog.IsExtended(skill);
        }

        /// <summary>Successful takedown XP: +10 Melee assassinate, +6 Melee knockout (PLAN §5).</summary>
        public float RecordMeleeTakedown(bool assassinate)
        {
            var award = assassinate ? MeleeTakedownAssassinateXp : MeleeTakedownKnockoutXp;
            AddExperienceInternal(UnitStatKey.Melee, award);
            return award;
        }

        private TargetXpFalloff FalloffFor(UnitStatKey owner)
        {
            switch (owner)
            {
                case UnitStatKey.Melee:
                    return _meleeFalloff;
                case UnitStatKey.Shooting:
                    return _shootingFalloff;
                case UnitStatKey.Strength:
                    return _strengthFalloff;
                default:
                    return GetExtendedFalloff(owner);
            }
        }

        private TargetXpFalloff GetExtendedFalloff(UnitStatKey owner)
        {
            _extendedFalloffs ??= new Dictionary<UnitStatKey, TargetXpFalloff>();
            if (_extendedFalloffs.TryGetValue(owner, out var falloff)) return falloff;

            falloff = new TargetXpFalloff();
            _extendedFalloffs.Add(owner, falloff);
            return falloff;
        }
    }
}
