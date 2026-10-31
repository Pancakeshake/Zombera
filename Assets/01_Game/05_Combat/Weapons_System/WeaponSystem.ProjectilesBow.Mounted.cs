// Scope: the mounted bow's hit-chance seam. Archery has no owner yet, so this stays neutral.
using Zombera.Characters;

namespace Zombera.Combat
{
    /// <summary>
    ///     Stub for the mounted-archery hit-chance effect. Today it is exactly 1: this is where
    ///     <see cref="Zombera.Riding.MountedAccuracy.BowHitMultiplier" /> goes once Archery has an owner.
    /// </summary>
    public static class MountedBowEffect
    {
        /// <summary>Hit-chance multiplier for a mounted shooter; neutral until Archery owns the effect.</summary>
        public static float HitMultiplier(Unit unit)
        {
            return 1f;
        }
    }
}
