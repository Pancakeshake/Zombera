#region

using UnityEngine;
using Zombera.Characters;
using Zombera.Data;

#endregion

namespace Zombera.Combat
{
    /// <summary>
    ///     The deferred half of a bow shot: the trigger commits ammo/damage/hit-chance as before, and the
    ///     projectile is spawned at the BowShoot clip's release frame with a travel-time override.
    /// </summary>
    public sealed partial class WeaponSystem
    {
        private readonly struct PendingBowShot
        {
            public readonly Component Target;
            public readonly IDamageable DamageableTarget;
            public readonly float Damage;
            public readonly GameObject Source;
            public readonly UnitStats AttackerStats;
            public readonly bool AwardWeightedStrengthXp;
            public readonly bool CanDamageTarget;
            public readonly BowProjectileSettings Settings;
            public readonly WeaponData Weapon;

            public PendingBowShot(
                Component target,
                IDamageable damageableTarget,
                float damage,
                GameObject source,
                UnitStats attackerStats,
                bool awardWeightedStrengthXp,
                bool canDamageTarget,
                in BowProjectileSettings settings,
                WeaponData weapon)
            {
                Target = target;
                DamageableTarget = damageableTarget;
                Damage = damage;
                Source = source;
                AttackerStats = attackerStats;
                AwardWeightedStrengthXp = awardWeightedStrengthXp;
                CanDamageTarget = canDamageTarget;
                Settings = settings;
                Weapon = weapon;
            }
        }

        private BowShotPending _pendingBowShot = new();
        private PendingBowShot _pendingBowShotContext;

        /// <summary>Arms the single pending slot at the trigger; the shot still consumes its round now.</summary>
        private void ArmPendingBowShot(
            Component targetComponent,
            IDamageable damageableTarget,
            float damage,
            GameObject source,
            bool canDamageTarget,
            in BowProjectileSettings settings)
        {
            _pendingBowShotContext = new PendingBowShot(
                targetComponent,
                damageableTarget,
                damage,
                source,
                OwnerStats,
                ShouldAwardWeightedStrengthXp(),
                canDamageTarget,
                settings,
                equippedWeapon);
            _pendingBowShot.Arm(Time.time + BowShotTiming.ResolveReleaseSeconds(ResolveBowShotTuning()));
        }

        /// <summary>Processed from Update, not a coroutine: one slot, released on the frame the clip reaches 8/30 s.</summary>
        private void TickPendingBowShot()
        {
            if (!_pendingBowShot.TryConsume(Time.time)) return;

            var shot = _pendingBowShotContext;
            _pendingBowShotContext = default;

            if (!CanReleasePendingBowShot(in shot)) return;

            SpawnBowProjectileAtRelease(in shot);
        }

        private void CancelPendingBowShot()
        {
            _pendingBowShot.Cancel();
            _pendingBowShotContext = default;
        }

        private bool CanReleasePendingBowShot(in PendingBowShot shot)
        {
            var targetAlive = shot.Target != null
                              && shot.DamageableTarget != null
                              && !shot.DamageableTarget.IsDead;

            var sameWeaponEquipped = IsBowEquipped && ReferenceEquals(equippedWeapon, shot.Weapon);

            EnsureOwnerContextResolved();
            var ownerAlive = OwnerUnit == null || OwnerUnit.IsAlive;

            return BowShotTiming.CanRelease(targetAlive, sameWeaponEquipped, ownerAlive);
        }

        private void SpawnBowProjectileAtRelease(in PendingBowShot shot)
        {
            var distanceMeters = Vector3.Distance(transform.position, shot.Target.transform.position);
            var flightSeconds = BowShotTiming.ResolveFlightSeconds(distanceMeters, ResolveBowShotTuning());

            ResolveProjectileSpawnPose(out var spawnPosition, out var spawnRotation);
            var projectile = CreateBowProjectileInstance(spawnPosition, spawnRotation);
            if (projectile == null)
            {
                ApplyBowReleaseFallbackDamage(in shot);
                return;
            }

            ConfigureBowProjectileAudio(projectile);

            if (shot.CanDamageTarget)
            {
                projectile.InitializeBallistic(
                    shot.Target.transform,
                    shot.Damage,
                    shot.Source,
                    shot.DamageableTarget,
                    shot.AttackerStats,
                    shot.AwardWeightedStrengthXp,
                    true,
                    shot.Settings.ArcHeight,
                    shot.Settings.GravityScale,
                    shot.Settings.StickToTargets,
                    shot.Settings.EmbedInEnvironment,
                    shot.Settings.EmbeddedLifetimeSeconds,
                    flightSeconds);
                OwnerStats?.RecordRangedHit();
                return;
            }

            projectile.InitializeBallistic(
                null,
                0f,
                shot.Source,
                null,
                shot.AttackerStats,
                false,
                true,
                shot.Settings.ArcHeight,
                shot.Settings.GravityScale,
                false,
                shot.Settings.EmbedInEnvironment,
                shot.Settings.EmbeddedLifetimeSeconds,
                flightSeconds);
        }

        /// <summary>
        ///     The shipped no-projectile fallback, moved to the release frame: damage at the frame the arrow would
        ///     have left, not at the trigger.
        /// </summary>
        private void ApplyBowReleaseFallbackDamage(in PendingBowShot shot)
        {
            if (!shot.CanDamageTarget) return;

            DamageSystem.ApplyDamage(shot.DamageableTarget, shot.Damage, shot.Source);
            TryAwardWeightedCombatStrengthXp(true);
            OwnerStats?.RecordRangedHit();
        }

        private BowShotTuning ResolveBowShotTuning()
        {
            var bowData = GetActiveBowWeaponData();
            if (bowData == null) return BowShotTuning.Defaults;

            return new BowShotTuning(
                bowData.releaseFrame,
                bowData.closeImpactFrame,
                bowData.mediumImpactFrame,
                bowData.farImpactFrame,
                bowData.closeRangeMaxMeters,
                bowData.mediumRangeMaxMeters,
                bowData.animationFps);
        }
    }
}
