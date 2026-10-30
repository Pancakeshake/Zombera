// Officer weapon tier and the shoot-on-sight threshold, both derived from stars only (PLAN 3.4 / 6.1).
// Pure and allocation-free: the host uses the tier to pick a loadout and the threshold to gate hostility.
namespace Zombera.Wanted
{
    public enum OfficerWeaponTier
    {
        None = 0,
        Sidearm = 1,
        Rifle = 2,
        Heavy = 3
    }

    public static class OfficerWeaponTierModel
    {
        /// <summary>Armed package for a star count: none at 0, sidearm up to the rifle row, then heavy.</summary>
        public static OfficerWeaponTier TierForStars(int stars, WantedTuning tuning)
        {
            if (tuning == null || stars <= 0) return OfficerWeaponTier.None;
            if (stars >= tuning.OfficerHeavyWeaponStars) return OfficerWeaponTier.Heavy;
            if (stars >= tuning.OfficerRifleStars) return OfficerWeaponTier.Rifle;
            return OfficerWeaponTier.Sidearm;
        }

        /// <summary>At and above this star count police open fire instead of offering a stop (PLAN 6.1).</summary>
        public static bool ShootsOnSight(int stars, WantedTuning tuning)
        {
            return tuning != null && stars >= tuning.OfficerShootOnSightStars;
        }
    }
}
