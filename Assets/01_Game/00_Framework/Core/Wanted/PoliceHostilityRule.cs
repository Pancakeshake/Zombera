// Police-vs-wanted hostility, kept pure so the permission diff has one tested rule and no second copy.
// Officers already fight zombies through the ordinary faction relation; this rule covers the one missing
// pair (law.police -> the wanted perpetrator) without turning the whole squad hostile.
namespace Zombera.Wanted
{
    public static class PoliceHostilityRule
    {
        /// <summary>
        ///     True only for a police attacker engaging a wanted target at or above the shoot-on-sight
        ///     threshold. A non-police attacker, an unwarranted target (0 stars) and an idle squad are all false,
        ///     which is what keeps the zombie / idle-squad control unchanged.
        /// </summary>
        public static bool MayEngage(bool attackerIsPolice, bool targetIsWanted, int targetStars,
            int shootOnSightStars)
        {
            if (!attackerIsPolice || !targetIsWanted) return false;
            return targetStars >= shootOnSightStars;
        }

        /// <summary>Convenience form for the Unity bridge, which already knows the unit is a police officer.</summary>
        public static bool MayEngageWanted(bool attackerIsPolice, int targetStars, WantedTuning tuning)
        {
            if (tuning == null) return false;
            return MayEngageWanted(attackerIsPolice, targetStars, tuning.OfficerShootOnSightStars);
        }

        /// <summary>
        ///     Convenience form for the live threshold: the caller passes the shoot-on-sight row from the same
        ///     <see cref="WantedTuning" /> the running service uses (<c>WantedStars.ShootOnSightStars</c>), so a
        ///     tuned value cannot be shadowed by a second default tuning here.
        /// </summary>
        public static bool MayEngageWanted(bool attackerIsPolice, int targetStars, int shootOnSightStars)
        {
            return MayEngage(attackerIsPolice, targetStars > 0, targetStars, shootOnSightStars);
        }
    }
}
