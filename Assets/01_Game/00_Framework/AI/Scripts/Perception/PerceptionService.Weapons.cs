// PerceptionService — gun witness reports. A WeaponHitEvent that wounds a unit goes through ReportHitAssault, the one
// assault entry point Melee also uses, which filters hostile/zombie/self. A killing shot is left to OnUnitDeath (the
// firearm is its DamageSource, so the killer resolves there). A WeaponFiredEvent in sight of someone, with no zombie
// or hostile near the muzzle, is a GunDischarge. Only a player or squad shooter ever reports, and the record names
// that shooter. Hearing a shot records nothing: WeaponSystem publishes its own throttled NoiseEvent, which
// OnNoiseEvent routes to zombies.
//
// Subscription rides SubscribeCombatWitness/UnsubscribeCombatWitness; both ends clear the repeat memories because
// GameTime restarts between sessions.
using System.Collections.Generic;
using UnityEngine;
using Zombera.AI.Perception.Actions;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Factions;
using Zombera.Perception;
using Zombera.Systems;

namespace Zombera.AI.Perception
{
    public sealed partial class PerceptionService
    {
        private bool _weaponWitnessSubscribed;

        // The last shooter reported per victim, and the shooters just considered for a discharge (keyed by shooter).
        // Plain C# stores, so field initializers are safe.
        private readonly KnockoutAttackerMemory<Unit> _weaponHitVictims =
            new(16, WeaponWitnessRules.HitReportWindowSeconds);
        private readonly KnockoutAttackerMemory<Unit> _dischargeShooters =
            new(16, WeaponWitnessRules.DischargeReportWindowSeconds);
        private readonly List<Unit> _dischargeFightBuffer = new(32);

        private void SubscribeWeapons()
        {
            if (_weaponWitnessSubscribed) return;
            ClearWeaponMemories();

            var bus = CoreEventBus.Instance;
            if (bus == null) return;

            bus.Subscribe<WeaponHitEvent>(OnWeaponHit);
            bus.Subscribe<WeaponFiredEvent>(OnWeaponFired);
            _weaponWitnessSubscribed = true;
        }

        private void UnsubscribeWeapons()
        {
            ClearWeaponMemories();
            if (!_weaponWitnessSubscribed) return;

            _weaponWitnessSubscribed = false;
            var bus = CoreEventBus.Instance;
            if (bus == null) return;

            bus.Unsubscribe<WeaponHitEvent>(OnWeaponHit);
            bus.Unsubscribe<WeaponFiredEvent>(OnWeaponFired);
        }

        private void ClearWeaponMemories()
        {
            _weaponHitVictims.Clear();
            _dischargeShooters.Clear();
        }

        private void OnWeaponHit(WeaponHitEvent hit)
        {
            if (hit.Victim == null || !IsWorldState(CurrentGameState())) return;

            var victim = hit.Victim.GetComponentInParent<Unit>();
            if (victim == null) return;

            var victimId = victim.gameObject.GetInstanceID();
            var shooterId = TargetIdOf(hit.Shooter);
            var repeat = _weaponHitVictims.TryGet(victimId, GameTime, out var lastShooterId, out _)
                         && lastShooterId == shooterId;
            if (!WeaponWitnessRules.ShouldReportHit(hit.HitUnit, IsStealthMover(hit.Shooter), victim.IsAlive, repeat))
                return;

            _weaponHitVictims.Record(victimId, shooterId, hit.Shooter, GameTime);
            ReportHitAssault(hit.Shooter, victim, hit.Point);
        }

        private void OnWeaponFired(WeaponFiredEvent fired)
        {
            var shooter = fired.Shooter;
            if (!IsStealthMover(shooter) || !IsWorldState(CurrentGameState())) return;

            var shooterKey = shooter.gameObject.GetInstanceID();
            var repeat = _dischargeShooters.TryGet(shooterKey, GameTime, out _, out _);
            if (!WeaponWitnessRules.ShouldConsiderDischarge(true, fired.Kind == WeaponKind.Bow, repeat)) return;

            // Recorded before the fight check, so a burst pays for that lookup once per window, not once per shot.
            _dischargeShooters.Record(shooterKey, TargetIdOf(shooter), shooter, GameTime);
            if (IsFightNear(shooter, fired.MuzzlePosition)) return;

            ReportWitnessableAct(shooter, WitnessKind.GunDischarge, fired.MuzzlePosition, 0L);
        }

        /// <summary>True when a live zombie or a unit hostile to the shooter is near the muzzle; stops at the first.</summary>
        private bool IsFightNear(Unit shooter, Vector3 muzzle)
        {
            var manager = UnitManager.Instance;
            if (manager == null) return false;

            manager.FindNearbyUnits(muzzle, WeaponWitnessRules.DischargeFightRadiusMeters, _dischargeFightBuffer);
            for (var i = 0; i < _dischargeFightBuffer.Count; i++)
            {
                var unit = _dischargeFightBuffer[i];
                if (unit == null || unit == shooter || !unit.IsAlive) continue;
                if (IsZombie(unit) || FactionManager.AreUnitsHostile(shooter, unit)) return true;
            }

            return false;
        }
    }
}
