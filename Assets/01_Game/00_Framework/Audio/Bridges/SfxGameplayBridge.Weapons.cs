// Scope: firearm cues (shot, bullet impact, reload, dry fire, explosive blast) from the live Zombera.Combat weapon events.

#region

using UnityEngine;
using Zombera.Combat;
using Zombera.Core;

#endregion

namespace Zombera.Audio
{
    /// <summary>
    ///     Partial of <see cref="SfxGameplayBridge" />: subscribes the five weapon events in the same world-session
    ///     gate as the other bridges and plays the cue <see cref="SfxWeaponCueSelector" /> picks. Tags are
    ///     <c>weapon.&lt;cue&gt;</c> constants, so a played cue never allocates a string. PelletCount is not read:
    ///     one event is one cue. A dry fire is kept (click, then the auto-reload), so the selector never suppresses it.
    ///     The blast is its own event at <c>Point</c>; Radius and VictimCount are not read.
    /// </summary>
    public sealed partial class SfxGameplayBridge
    {
        private const string TagWeapon = "weapon";
        private const string TagWeaponGunshot = "weapon.Gunshot";
        private const string TagWeaponPistolFire = "weapon.Gun.PistolFire";
        private const string TagWeaponShotgunFire = "weapon.Gun.ShotgunFire";
        private const string TagWeaponSuppressedFire = "weapon.Gun.SuppressedFire";
        private const string TagWeaponReload = "weapon.Gun.Reload";
        private const string TagWeaponReloadShotgun = "weapon.Gun.ReloadShotgun";
        private const string TagWeaponReloadDone = "weapon.Gun.ReloadDone";
        private const string TagWeaponPump = "weapon.Gun.Pump";
        private const string TagWeaponDryFire = "weapon.Gun.DryFire";
        private const string TagWeaponImpactWorld = "weapon.Bullet.ImpactWorld";
        private const string TagWeaponImpactFlesh = "weapon.Bullet.ImpactFlesh";
        private const string TagWeaponExplosion = "weapon.Gun.Explosion";

        private void SubscribeWeapons(CoreEventBus bus)
        {
            bus.Subscribe<WeaponFiredEvent>(OnWeaponFired);
            bus.Subscribe<WeaponHitEvent>(OnWeaponHit);
            bus.Subscribe<WeaponReloadEvent>(OnWeaponReload);
            bus.Subscribe<WeaponDryFireEvent>(OnWeaponDryFire);
            bus.Subscribe<WeaponExplosionEvent>(OnWeaponExplosion);
        }

        private void UnsubscribeWeapons(CoreEventBus bus)
        {
            bus.Unsubscribe<WeaponFiredEvent>(OnWeaponFired);
            bus.Unsubscribe<WeaponHitEvent>(OnWeaponHit);
            bus.Unsubscribe<WeaponReloadEvent>(OnWeaponReload);
            bus.Unsubscribe<WeaponDryFireEvent>(OnWeaponDryFire);
            bus.Unsubscribe<WeaponExplosionEvent>(OnWeaponExplosion);
        }

        private void OnWeaponFired(WeaponFiredEvent gameEvent)
        {
            if (!GameplayActive()) return;
            PlayWeaponCue(SfxWeaponCueSelector.SelectFired(gameEvent.Kind, gameEvent.Suppressed),
                gameEvent.MuzzlePosition);
        }

        private void OnWeaponHit(WeaponHitEvent gameEvent)
        {
            if (!GameplayActive()) return;
            var kind = SfxWeaponCueSelector.SelectHit(gameEvent.HitUnit);
            if (!kind.HasValue) return;
            // Held until LateUpdate: a same-frame VFX sink call replaces it with the surface cue, and an
            // unconsumed hit still plays exactly once at the end of the frame.
            ImpactVoice.Hit(gameEvent.Point, kind.Value);
        }

        private void OnWeaponReload(WeaponReloadEvent gameEvent)
        {
            if (!GameplayActive()) return;
            PlayWeaponCue(SfxWeaponCueSelector.SelectReload(gameEvent.Kind, gameEvent.Phase), gameEvent.Position);
        }

        private void OnWeaponDryFire(WeaponDryFireEvent gameEvent)
        {
            if (!GameplayActive()) return;
            PlayWeaponCue(SfxWeaponCueSelector.SelectDryFire(gameEvent.Kind), gameEvent.Position);
        }

        private void OnWeaponExplosion(WeaponExplosionEvent gameEvent)
        {
            if (!GameplayActive()) return;
            Play(SfxCueKind.GunExplosion, gameEvent.Point, TagWeaponExplosion);
        }

        private void PlayWeaponCue(SfxCueKind? kind, Vector3 position)
        {
            if (!kind.HasValue) return;
            Play(kind.Value, position, WeaponTag(kind.Value));
        }

        private static string WeaponTag(SfxCueKind cue)
        {
            switch (cue)
            {
                case SfxCueKind.Gunshot: return TagWeaponGunshot;
                case SfxCueKind.GunPistolFire: return TagWeaponPistolFire;
                case SfxCueKind.GunShotgunFire: return TagWeaponShotgunFire;
                case SfxCueKind.GunSuppressedFire: return TagWeaponSuppressedFire;
                case SfxCueKind.GunReload: return TagWeaponReload;
                case SfxCueKind.GunReloadShotgun: return TagWeaponReloadShotgun;
                case SfxCueKind.GunReloadDone: return TagWeaponReloadDone;
                case SfxCueKind.GunPump: return TagWeaponPump;
                case SfxCueKind.GunDryFire: return TagWeaponDryFire;
                case SfxCueKind.BulletImpactWorld: return TagWeaponImpactWorld;
                case SfxCueKind.BulletImpactFlesh: return TagWeaponImpactFlesh;
                case SfxCueKind.GunExplosion: return TagWeaponExplosion;
                default: return TagWeapon;
            }
        }
    }
}
