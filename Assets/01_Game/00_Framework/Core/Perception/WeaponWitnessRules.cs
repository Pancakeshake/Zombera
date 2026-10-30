// Pure gun-witness rules: which WeaponHitEvent may become a witnessed Assault, which WeaponFiredEvent a witnessed
// GunDischarge, and the windows that stop sustained fire filing one record per bullet.
namespace Zombera.Perception
{
    public static class WeaponWitnessRules
    {
        /// <summary>One shooter wounding one victim files at most one Assault per this many seconds.</summary>
        public const float HitReportWindowSeconds = 1f;

        /// <summary>One shooter files at most one GunDischarge per this many seconds.</summary>
        public const float DischargeReportWindowSeconds = 1f;

        /// <summary>A live zombie or hostile this close to the muzzle makes the shot a fight, not a crime.</summary>
        public const float DischargeFightRadiusMeters = 30f;

        /// <summary>
        ///     A hit is reportable when the player's side wounded a unit and has not just been reported for that
        ///     victim; police and NPC shots are never crimes. A victim already dead was killed by this shot: the
        ///     UnitDeathEvent reported that Murder first, and one shot is one crime.
        /// </summary>
        public static bool ShouldReportHit(
            bool hitUnit,
            bool shooterIsPlayerSide,
            bool victimAlive,
            bool repeatBySameShooter)
        {
            return hitUnit && shooterIsPlayerSide && victimAlive && !repeatBySameShooter;
        }

        /// <summary>
        ///     A shot may be a discharge when the player's side fired something other than a bow and has not just
        ///     been considered. A suppressed gun still counts: this is what a witness SEES, not what one hears. The
        ///     host then checks for a fight nearby, behind this window so that lookup stays once per second.
        /// </summary>
        public static bool ShouldConsiderDischarge(bool shooterIsPlayerSide, bool isBow, bool repeatWithinWindow)
        {
            return shooterIsPlayerSide && !isBow && !repeatWithinWindow;
        }
    }
}
