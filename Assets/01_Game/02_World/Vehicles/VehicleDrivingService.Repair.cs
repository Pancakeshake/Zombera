// Scope: the shared timed action (repair and armour fit) — input, reach, cancellation, progress label and repair completion.
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Characters.Vehicles;
using Zombera.Driving;
using Zombera.Inventory;
using Zombera.Systems;

namespace Zombera.World.Vehicles
{
    public sealed partial class VehicleDrivingService
    {
        /// <summary>The two jobs the one timed action can perform; the kind picks the verb and completion.</summary>
        private enum TimedActionKind
        {
            Repair = 0,
            FitArmour = 1
        }

        /// <summary>True when this index is an owned/restored car whose health has reached zero.</summary>
        public bool IsWreck(int index)
        {
            return TryGetIndexVehicle(index, out var vehicle) && vehicle != null && vehicle.IsDisabled;
        }

        /// <summary>E on a wreck: starts the timed repair, or reports the missing kit without arming anything.</summary>
        public bool BeginRepair(Unit actor, int index)
        {
            if (!CanStartTimedAction(actor)) return false;
            if (!TryGetIndexVehicle(index, out var vehicle) || vehicle == null) return false;
            if (!vehicle.IsDisabled) return false;

            return BeginTimedAction(actor, vehicle, TimedActionKind.Repair, false);
        }

        /// <summary>Reads both timed-action hold keys; repair, armour fit and hotwire share one session slot.</summary>
        private void TickTimedActionInput()
        {
            TickRepairInput();
            TickArmourInput();
        }

        /// <summary>Hold G on a damaged running car: starts the same timed action in release-to-cancel mode.</summary>
        private void TickRepairInput()
        {
            var held = ReadRepairHeld();
            var pressed = held && !_repairHoldHeldLastFrame;
            _repairHoldHeldLastFrame = held;

            if (!held)
            {
                if (IsHoldCancelled(TimedActionKind.Repair)) CancelTimedAction();
                return;
            }

            if (!pressed) return;
            if (IsActionBusy()) return;

            var actor = DirectControlRegistry.Current;
            if (!IsTimedActionActorEligible(actor)) return;
            if (!TryGetHoldRepairTarget(actor, out var vehicle)) return;

            BeginTimedAction(actor, vehicle, TimedActionKind.Repair, true);
        }

        private void TickTimedAction(float dt)
        {
            if (!_actionSession.IsRunning) return;

            var actor = _actionActor;
            var vehicle = _actionVehicle;
            if (actor == null || vehicle == null)
            {
                CancelTimedAction();
                return;
            }

            if ((actor.Health != null && actor.Health.IsDead) ||
                (_actionHoldMode && !ReadActionHeld(_actionKind)) ||
                !IsWithinActionReach(vehicle, actor.transform.position))
            {
                CancelTimedAction();
                return;
            }

            var position = actor.transform.position;
            var tick = _actionSession.Tick(dt, position.x, position.z, _actionDamaged);
            _actionDamaged = false;
            if (tick == HotwireTick.Running)
            {
                UpdateTimedActionProgress();
                return;
            }

            if (tick == HotwireTick.Completed)
            {
                CompleteTimedAction(actor, vehicle);
                return;
            }

            EndTimedAction();
        }

        private bool BeginTimedAction(Unit actor, DrivableVehicle vehicle, TimedActionKind kind, bool holdMode)
        {
            if (actor == null || vehicle == null) return false;

            if (kind == TimedActionKind.Repair)
            {
                var decision = CarRepairRules.Decide(vehicle.Health, vehicle.MaxHealth, HasRepairKit(actor));
                if (decision == CarRepairDecision.NotNeeded) return false;
                if (decision == CarRepairDecision.NeedsKit)
                {
                    ShowTimedActionMessage(actor, kind, "Needs a repair kit");
                    return true;
                }

                _repairOutcome = CarRepairRules.Resolve(ResolveMechanicsLevel(actor), vehicle.Health,
                    vehicle.MaxHealth, _drivingTuning);
                return ArmTimedAction(actor, vehicle, kind, holdMode, _repairOutcome.Seconds);
            }

            var armourDecision = CarArmourRules.DecideFit(vehicle.ArmourLevel, HasArmourPlate(actor), _drivingTuning);
            if (armourDecision == CarArmourDecision.AtMaximum)
            {
                ShowTimedActionMessage(actor, kind, "Armour full");
                return true;
            }

            if (armourDecision == CarArmourDecision.NeedsPlate)
            {
                ShowTimedActionMessage(actor, kind, "Needs an armour plate");
                return true;
            }

            _armourOutcome = CarArmourRules.ResolveFit(ResolveSmithingLevel(actor), _drivingTuning);
            return ArmTimedAction(actor, vehicle, kind, holdMode, _armourOutcome.Seconds);
        }

        private bool ArmTimedAction(Unit actor, DrivableVehicle vehicle, TimedActionKind kind, bool holdMode,
            float seconds)
        {
            _actionActor = actor;
            _actionVehicle = vehicle;
            _actionKind = kind;
            _actionHoldMode = holdMode;
            _actionDamaged = false;
            _actionSession.Begin(
                seconds,
                actor.transform.position.x,
                actor.transform.position.z,
                ActionCancelDistance);

            if (actor.Health != null) actor.Health.Damaged += OnTimedActionActorDamaged;
            ShowTimedActionProgress(actor.transform, kind);
            return true;
        }

        private void CompleteTimedAction(Unit actor, DrivableVehicle vehicle)
        {
            if (_actionKind == TimedActionKind.Repair)
            {
                CompleteRepair(actor, vehicle);
                return;
            }

            CompleteArmourFit(actor, vehicle);
        }

        private void CompleteRepair(Unit actor, DrivableVehicle vehicle)
        {
            if (!TryConsumeRepairKit(actor))
            {
                ShowTimedActionMessage(actor, TimedActionKind.Repair, "Needs a repair kit");
                EndTimedAction();
                return;
            }

            var outcome = _repairOutcome;
            vehicle.RepairBy(outcome.Restored);

            var stats = actor != null ? actor.Stats : null;
            if (stats != null && outcome.Xp > 0f) stats.RecordStatExperience(UnitStatKey.Mechanics, outcome.Xp);

            EndTimedAction();
        }

        private void CancelTimedAction()
        {
            _actionSession.Cancel();
            EndTimedAction();
        }

        private void EndTimedAction()
        {
            var actor = _actionActor;
            if (actor != null && actor.Health != null) actor.Health.Damaged -= OnTimedActionActorDamaged;

            _actionActor = null;
            _actionVehicle = null;
            _actionDamaged = false;
            _actionHoldMode = false;
            if (_actionMessageRemaining <= 0f) HideProgressUi();
        }

        private void OnTimedActionActorDamaged(float amount)
        {
            _actionDamaged = true;
        }

        private bool CanStartTimedAction(Unit actor)
        {
            if (actor == null || _driver != null) return false;
            if (IsActionBusy()) return false;
            if (VehicleOccupancy.IsSeated(actor)) return false;

            return actor.Health == null || !actor.Health.IsDead;
        }

        private bool IsActionBusy()
        {
            return _hotwireSession.IsRunning || _actionSession.IsRunning;
        }

        private bool IsHoldCancelled(TimedActionKind kind)
        {
            return _actionSession.IsRunning && _actionHoldMode && _actionKind == kind;
        }

        private bool IsTimedActionActorEligible(Unit actor)
        {
            if (actor == null || _driver != null) return false;
            if (VehicleOccupancy.IsSeated(actor)) return false;
            if (actor.Health != null && actor.Health.IsDead) return false;

            return ReferenceEquals(actor, DirectControlRegistry.Current);
        }

        private bool TryGetHoldRepairTarget(Unit actor, out DrivableVehicle vehicle)
        {
            vehicle = null;
            var position = actor.transform.position;
            if (!TryPickNearest(position.x, position.z, ActionReachMeters, out var index, out _)) return false;
            if (!TryGetIndexVehicle(index, out vehicle) || vehicle == null) return false;
            if (vehicle.IsDisabled) return false;

            return vehicle.Health < vehicle.MaxHealth;
        }

        private static int ResolveMechanicsLevel(Unit actor)
        {
            var stats = actor != null ? actor.Stats : null;
            return stats != null ? stats.GetStatLevel(UnitStatKey.Mechanics) : 1;
        }

        private static bool HasRepairKit(Unit actor)
        {
            var inventory = actor != null ? actor.Inventory : null;
            if (inventory == null) return false;
            if (!InventoryRuntime.TryGetDefinition(VehicleItemIds.RepairKit, out var kit)) return false;

            return inventory.GetQuantity(kit) > 0;
        }

        private static bool TryConsumeRepairKit(Unit actor)
        {
            var inventory = actor != null ? actor.Inventory : null;
            if (inventory == null) return false;
            if (!InventoryRuntime.TryGetDefinition(VehicleItemIds.RepairKit, out var kit)) return false;

            return inventory.RemoveItem(kit, 1);
        }

        private static bool ReadRepairHeld()
        {
            if (VehicleSyntheticInput.Enabled && VehicleSyntheticInput.RepairHeld) return true;

            var controllers = PlayerInputController.ActiveInstances;
            for (var i = 0; i < controllers.Count; i++)
            {
                var input = controllers[i];
                if (input == null) continue;

                return input.IsGameplayActionPressed(PlayerInputController.InputActionNameRepairVehicle);
            }

            return false;
        }

        private static bool ReadActionHeld(TimedActionKind kind)
        {
            return kind == TimedActionKind.Repair ? ReadRepairHeld() : ReadArmourHeld();
        }

        private static bool IsWithinActionReach(DrivableVehicle vehicle, Vector3 actorPosition)
        {
            var footprint = vehicle.Footprint;
            var carPosition = vehicle.transform.position;
            var yaw = vehicle.State.Yaw;
            var deltaX = actorPosition.x - carPosition.x;
            var deltaZ = actorPosition.z - carPosition.z;
            var sin = Mathf.Sin(yaw);
            var cos = Mathf.Cos(yaw);
            var alongForward = (deltaX * sin) + (deltaZ * cos);
            var alongRight = (deltaX * cos) - (deltaZ * sin);
            var overRight = Mathf.Abs(alongRight) - footprint.HalfWidth;
            var overForward = Mathf.Abs(alongForward) - footprint.HalfLength;

            if (overRight <= 0f && overForward <= 0f) return true;
            if (overRight < 0f) overRight = 0f;
            if (overForward < 0f) overForward = 0f;

            return (overRight * overRight) + (overForward * overForward) <= ActionReachMeters * ActionReachMeters;
        }

        private void ShowTimedActionProgress(Transform target, TimedActionKind kind)
        {
            if (_hotwireUi == null) return;

            _actionMessageRemaining = 0f;
            _hotwireUi.SetTarget(target);
            _hotwireUi.SetVerb(VerbFor(kind));
            _hotwireUi.ClearMessage();
            _hotwireUi.SetVisible(true);
            _hotwireUi.SetProgress(_actionSession.RemainingSeconds, _actionSession.Progress01);
        }

        private void UpdateTimedActionProgress()
        {
            if (_hotwireUi == null) return;

            _hotwireUi.SetProgress(_actionSession.RemainingSeconds, _actionSession.Progress01);
        }

        private void ShowTimedActionMessage(Unit actor, TimedActionKind kind, string message)
        {
            _actionMessageRemaining = ActionMessageSeconds;
            if (_hotwireUi == null || actor == null) return;

            _hotwireUi.SetTarget(actor.transform);
            _hotwireUi.SetVerb(VerbFor(kind));
            _hotwireUi.ShowMessage(message);
            _hotwireUi.SetVisible(true);
        }

        private static string VerbFor(TimedActionKind kind)
        {
            return kind == TimedActionKind.Repair ? RepairVerb : ArmourVerb;
        }

        private void TickTimedActionMessage(float dt)
        {
            if (_actionMessageRemaining <= 0f) return;

            _actionMessageRemaining -= dt;
            if (_actionMessageRemaining > 0f) return;

            _actionMessageRemaining = 0f;
            if (_hotwireSession.IsRunning || _actionSession.IsRunning) return;

            HideProgressUi();
        }

        private void HideProgressUi()
        {
            if (_hotwireUi == null) return;

            _hotwireUi.SetVisible(false);
            _hotwireUi.SetTarget(null);
            _hotwireUi.ClearMessage();
        }
    }
}
