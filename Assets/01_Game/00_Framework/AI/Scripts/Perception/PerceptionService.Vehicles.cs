// PerceptionService — vehicle perception: taking a car that is not yours is a witnessed theft (a police or
// armed-response vehicle is the worse kind), pulling its previous occupant out is an assault, a run-over (of a
// unit or a street civilian) is an Assault or a Murder, and a hotwire's car alarm is a heard Horn noise.
//
// Subscription rides SubscribeCombatWitness/UnsubscribeCombatWitness, the same bus lifecycle as every other
// handler; both ends clear the run-over / death dedupe memories because GameTime restarts between sessions.
using UnityEngine;
using Zombera.AI.Perception.Actions;
using Zombera.Characters;
using Zombera.Characters.Vehicles;
using Zombera.Core;
using Zombera.Factions;
using Zombera.Perception;

namespace Zombera.AI.Perception
{
    public sealed partial class PerceptionService
    {
        private bool _vehicleWitnessSubscribed;

        // Run-over kills already reported as Murder, and deaths OnUnitDeath already reported as Murder.
        // Plain C# stores, so a field initializer is safe.
        private readonly KnockoutAttackerMemory<Unit> _vehicleKillVictims =
            new(16, VehicleWitnessRules.KillDeathDedupeSeconds);
        private readonly KnockoutAttackerMemory<Unit> _murderReportedVictims =
            new(16, VehicleWitnessRules.KillDeathDedupeSeconds);

        private void SubscribeVehicles()
        {
            if (_vehicleWitnessSubscribed) return;
            ClearVehicleDedupe();

            var bus = CoreEventBus.Instance;
            if (bus == null) return;

            bus.Subscribe<VehicleEnteredEvent>(OnVehicleEntered);
            bus.Subscribe<VehicleHitEvent>(OnVehicleHit);
            bus.Subscribe<VehicleAlarmEvent>(OnVehicleAlarm);
            _vehicleWitnessSubscribed = true;
        }

        private void UnsubscribeVehicles()
        {
            ClearVehicleDedupe();
            if (!_vehicleWitnessSubscribed) return;

            _vehicleWitnessSubscribed = false;
            var bus = CoreEventBus.Instance;
            if (bus == null) return;

            bus.Unsubscribe<VehicleEnteredEvent>(OnVehicleEntered);
            bus.Unsubscribe<VehicleHitEvent>(OnVehicleHit);
            bus.Unsubscribe<VehicleAlarmEvent>(OnVehicleAlarm);
        }

        private void ClearVehicleDedupe()
        {
            _vehicleKillVictims.Clear();
            _murderReportedVictims.Clear();
        }

        private void OnVehicleEntered(VehicleEnteredEvent entered)
        {
            if (!IsWorldState(CurrentGameState())) return;

            var stolen = entered.EntryKind != VehicleEntryKind.Owned;
            if (!VehicleWitnessRules.TryTheftKind(
                    entered.Driver != null,
                    stolen,
                    entered.IsPoliceVehicle,
                    out var kind))
                return;

            ReportWitnessableAct(
                entered.Driver, kind, entered.Position, PerceptionKeys.Vehicle(entered.VehicleKey));

            // Pulling someone out of their own car is also an assault; ReportHitAssault filters hostile/zombie/self.
            if (entered.EntryKind != VehicleEntryKind.Carjack || entered.PreviousOccupant == null) return;
            ReportHitAssault(entered.Driver, entered.PreviousOccupant, entered.Position);
        }

        private void OnVehicleHit(VehicleHitEvent hit)
        {
            if (hit.Driver == null) return;
            if (!IsWorldState(CurrentGameState())) return;

            if (hit.IsCivilian)
            {
                ReportCivilianRunOver(hit);
                return;
            }

            if (hit.Victim == null) return;
            if (!hit.Killed)
            {
                ReportHitAssault(hit.Driver, hit.Victim, hit.Point);
                return;
            }

            ReportVehicleMurder(hit);
        }

        private void ReportVehicleMurder(VehicleHitEvent hit)
        {
            var driver = hit.Driver;
            var victim = hit.Victim;
            var victimId = victim.gameObject.GetInstanceID();
            // OnUnitDeath already reported this death as Murder; one death is one record.
            if (_murderReportedVictims.TryGet(victimId, GameTime, out _, out _)) return;

            if (!WitnessClassification.IsMurder(
                    true,
                    driver == victim,
                    IsZombie(driver),
                    IsZombie(victim),
                    FactionManager.AreUnitsHostile(driver, victim),
                    StealthActions.IsRecentTakedownVictim(victim)))
                return;

            var victimKey = WitnessKeyMath.VictimKey(
                PopulationPersonId.Of(victim),
                victimId);
            ReportWitnessableAct(driver, WitnessKind.Murder, hit.Point, victimKey);
            _vehicleKillVictims.Record(victimId, TargetIdOf(driver), driver, GameTime);
        }

        /// <summary>
        ///     A street civilian has no Unit, and the crowd releases its body before the event is published, so
        ///     there is no person to key it by: the victim key is 0, the anonymous-civilian key a pickpocket uses.
        ///     No UnitDeathEvent follows a civilian, so the run-over / death dedupe does not apply.
        /// </summary>
        private void ReportCivilianRunOver(VehicleHitEvent hit)
        {
            if (!VehicleWitnessRules.TryCivilianRunOverKind(true, IsZombie(hit.Driver), hit.Killed, out var kind))
                return;

            ReportWitnessableAct(hit.Driver, kind, hit.Point, 0L);
        }

        private void OnVehicleAlarm(VehicleAlarmEvent alarm)
        {
            if (Tuning == null || !IsWorldState(CurrentGameState())) return;

            DispatchNoise(alarm.Position, NoiseModel.DefaultRadius(NoiseKind.Horn, Tuning), null);
        }

        /// <summary>True when a run-over already reported this victim's Murder (a later death is the same act).</summary>
        private bool IsRecentVehicleKill(Unit victim)
        {
            if (victim == null) return false;
            return _vehicleKillVictims.TryGet(victim.gameObject.GetInstanceID(), GameTime, out _, out _);
        }

        /// <summary>Remembers that OnUnitDeath reported this victim, so a following VehicleHitEvent is skipped.</summary>
        private void RememberMurderReported(Unit victim, Unit killer)
        {
            if (victim == null) return;
            _murderReportedVictims.Record(
                victim.gameObject.GetInstanceID(), TargetIdOf(killer), killer, GameTime);
        }
    }
}
