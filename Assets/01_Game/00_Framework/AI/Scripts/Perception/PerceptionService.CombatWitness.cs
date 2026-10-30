// PerceptionService — combat witness reports: hostile hits become Assault and non-hostile kills become Murder,
// through the same ReportWitnessableAct path StealthActions uses. Event-driven only; nothing here runs per frame.
//
// HOSTILITY: FactionManager.AreUnitsHostile(attacker, defender) — the exact check UnitManager.FindNearbyEnemies
// uses to decide two units are enemies. A hit between hostiles is combat, not a crime.
// IsTakedown: Melee publishes CombatTickResolvedEvent with IsTakedown = true only on a FAILED or degraded
// takedown. StealthActions already recorded that act's Assassination / Knockout witnesses, so the tick is
// skipped here — otherwise one botched takedown would also be witnessed as an Assault.
// VEHICLES: a run-over kill is reported from VehicleHitEvent (PerceptionService.Vehicles.cs); whichever of that
// and this death event arrives first reports the one Murder, and the other is deduped.
using UnityEngine;
using Zombera.AI.Perception.Actions;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Factions;
using Zombera.Perception;

namespace Zombera.AI.Perception
{
    public sealed partial class PerceptionService
    {
        private bool _combatWitnessSubscribed;

        private void SubscribeCombatWitness()
        {
            // The knockout-wake, vehicle and gun handlers share this bus lifecycle
            // (PerceptionService.Knockout.cs, PerceptionService.Vehicles.cs, PerceptionService.Weapons.cs).
            SubscribeKnockout();
            SubscribeVehicles();
            SubscribeWeapons();
            if (_combatWitnessSubscribed) return;

            var bus = CoreEventBus.Instance;
            if (bus == null) return;

            bus.Subscribe<CombatTickResolvedEvent>(OnCombatTickResolved);
            bus.Subscribe<UnitDeathEvent>(OnUnitDeath);
            _combatWitnessSubscribed = true;
        }

        private void UnsubscribeCombatWitness()
        {
            UnsubscribeKnockout();
            UnsubscribeVehicles();
            UnsubscribeWeapons();
            if (!_combatWitnessSubscribed) return;

            _combatWitnessSubscribed = false;
            var bus = CoreEventBus.Instance;
            if (bus == null) return;

            bus.Unsubscribe<CombatTickResolvedEvent>(OnCombatTickResolved);
            bus.Unsubscribe<UnitDeathEvent>(OnUnitDeath);
        }

        /// <summary>
        ///     The ONE assault entry point (Melee's CombatTickResolvedEvent path and the WeaponHitEvent bridge
        ///     both call it). Classifies and reports; a hostile/zombie/self hit is ignored.
        /// </summary>
        public void ReportHitAssault(Unit attacker, Unit victim, Vector3 point)
        {
            if (attacker == null || victim == null) return;
            if (!IsWorldState(CurrentGameState())) return;

            var hostile = FactionManager.AreUnitsHostile(attacker, victim);
            if (!WitnessClassification.IsAssault(
                    true,
                    true,
                    true,
                    attacker == victim,
                    IsZombie(attacker),
                    IsZombie(victim),
                    hostile))
                return;

            ReportWitnessableAct(
                attacker, WitnessKind.Assault, point, PerceptionKeys.Unit(victim.gameObject.GetInstanceID()));
        }

        private void OnCombatTickResolved(CombatTickResolvedEvent tick)
        {
            if (!tick.DidHit) return;
            // The stealth act already recorded its own Assassination/Knockout witness; no double Assault.
            if (tick.IsTakedown) return;
            ReportHitAssault(tick.Attacker, tick.Defender, tick.Defender != null
                ? tick.Defender.transform.position
                : Vector3.zero);
        }

        private void OnUnitDeath(UnitDeathEvent death)
        {
            if (!IsWorldState(CurrentGameState())) return;

            var victim = death.UnitObject != null ? death.UnitObject.GetComponent<Unit>() : null;
            // A run-over already reported this death as Murder from its VehicleHitEvent.
            if (IsRecentVehicleKill(victim)) return;
            var killer = ResolveKillerUnit(death.DamageSource);

            var hostile = killer != null && victim != null && FactionManager.AreUnitsHostile(killer, victim);
            var takedownAlreadyRecorded = victim != null && StealthActions.IsRecentTakedownVictim(victim);
            if (!WitnessClassification.IsMurder(
                    killer != null,
                    killer == victim,
                    IsZombie(killer),
                    IsZombie(victim) || (victim == null && death.Role == UnitRole.Zombie),
                    hostile,
                    takedownAlreadyRecorded))
                return;

            var victimKey = WitnessKeyMath.VictimKey(
                death.PersonId,
                victim != null ? victim.gameObject.GetInstanceID() : 0);
            ReportWitnessableAct(killer, WitnessKind.Murder, death.Position, victimKey);
            RememberMurderReported(victim, killer);
        }

        /// <summary>DamageSource -> the killer Unit. Only called on a death event, so the parent walk is rare.</summary>
        private static Unit ResolveKillerUnit(GameObject damageSource)
        {
            if (damageSource == null) return null;
            return damageSource.GetComponentInParent<Unit>();
        }

        private static bool IsZombie(Unit unit)
        {
            return unit != null && unit.Role == UnitRole.Zombie;
        }
    }
}
