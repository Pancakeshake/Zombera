// Scope: mounted firearm seam — the mount's spread multiplier read by the shot path.
using Zombera.Characters.Riding;

namespace Zombera.Combat
{
    public sealed partial class WeaponSystem
    {
        /// <summary>
        ///     1 on foot. Mounted, the horse's own speed drives the spread; the rider's agent reads zero while
        ///     disabled, so reading it here would give a galloping rider standing accuracy.
        /// </summary>
        public float ResolveMountSpreadMultiplier()
        {
            if (OwnerUnit == null || !MountOccupancy.TryGetMotion(OwnerUnit, out var motion)) return 1f;

            var multiplier = motion.GunSpreadMultiplier;
            return multiplier > 1f ? multiplier : 1f;
        }
    }
}
