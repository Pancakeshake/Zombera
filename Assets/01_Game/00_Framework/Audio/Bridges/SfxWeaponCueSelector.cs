// Scope: pure, allocation-free mapping from the weapon events' enums to the A4 firearm cues.

#region

using Zombera.Combat;

#endregion

namespace Zombera.Audio
{
    /// <summary>
    ///     Selection table for <c>WeaponFiredEvent</c>, <c>WeaponHitEvent</c>, <c>WeaponReloadEvent</c> and
    ///     <c>WeaponDryFireEvent</c> as published by the live WeaponSystem. Static and stateless, with no Unity
    ///     types and no allocation; a null result means "silent" (the bow and a cancelled reload).
    ///     <c>PelletCount</c> is deliberately not an input, so a shotgun's pellet spread can only ever produce one
    ///     cue per event.
    /// </summary>
    public static class SfxWeaponCueSelector
    {
        /// <summary>Suppression wins over kind: any suppressed shot is quiet, including a bow (which fires nothing).</summary>
        public static SfxCueKind? SelectFired(WeaponKind kind, bool suppressed)
        {
            if (suppressed) return SfxCueKind.GunSuppressedFire;
            switch (kind)
            {
                case WeaponKind.Pistol: return SfxCueKind.GunPistolFire;
                case WeaponKind.Rifle: return SfxCueKind.Gunshot;
                case WeaponKind.Shotgun: return SfxCueKind.GunShotgunFire;
                default: return null;
            }
        }

        /// <summary>The bow reloads silently; a shotgun racks a pump when it finishes, other guns chamber a round.</summary>
        public static SfxCueKind? SelectReload(WeaponKind kind, WeaponReloadPhase phase)
        {
            if (kind == WeaponKind.Bow) return null;
            if (phase == WeaponReloadPhase.Started)
                return kind == WeaponKind.Shotgun ? SfxCueKind.GunReloadShotgun : SfxCueKind.GunReload;
            if (phase == WeaponReloadPhase.Completed)
                return kind == WeaponKind.Shotgun ? SfxCueKind.GunPump : SfxCueKind.GunReloadDone;
            return null;
        }

        public static SfxCueKind? SelectDryFire(WeaponKind kind)
        {
            return kind == WeaponKind.Bow ? null : SfxCueKind.GunDryFire;
        }

        /// <summary>One hit event is one impact: a unit victim splats, anything else ricochets.</summary>
        public static SfxCueKind? SelectHit(bool hitUnit)
        {
            return hitUnit ? SfxCueKind.BulletImpactFlesh : SfxCueKind.BulletImpactWorld;
        }
    }
}
