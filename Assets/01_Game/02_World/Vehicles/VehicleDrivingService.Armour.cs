// Scope: the armour-plate fit action — hold input, target pick, plate checks, level gain and Smithing XP.
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Driving;
using Zombera.Inventory;
using Zombera.Systems;

namespace Zombera.World.Vehicles
{
    public sealed partial class VehicleDrivingService
    {
        private const string ArmourVerb = "Fitting armour";

        public bool IsArmourFitRunning => _actionSession.IsRunning && _actionKind == TimedActionKind.FitArmour;
        public float ArmourFitProgress01 => IsArmourFitRunning ? _actionSession.Progress01 : 0f;

        public float ArmourFitRemainingSeconds =>
            IsArmourFitRunning ? _actionSession.RemainingSeconds : 0f;

        public int ArmourMaxLevel => _drivingTuning.ArmourMaxLevel;

        /// <summary>Hold J on the nearest entered/restored car, wrecks included; H is the horn in direct mode.</summary>
        private void TickArmourInput()
        {
            var held = ReadArmourHeld();
            var pressed = held && !_armourHoldHeldLastFrame;
            _armourHoldHeldLastFrame = held;

            if (!held)
            {
                if (IsHoldCancelled(TimedActionKind.FitArmour)) CancelTimedAction();
                return;
            }

            if (!pressed) return;
            if (IsActionBusy()) return;

            var actor = DirectControlRegistry.Current;
            if (!IsTimedActionActorEligible(actor)) return;
            if (!TryGetArmourTarget(actor, out var vehicle)) return;

            BeginTimedAction(actor, vehicle, TimedActionKind.FitArmour, true);
        }

        private bool TryGetArmourTarget(Unit actor, out DrivableVehicle vehicle)
        {
            vehicle = null;
            var position = actor.transform.position;
            if (!TryPickNearest(position.x, position.z, ActionReachMeters, out var index, out _)) return false;
            if (!TryGetIndexVehicle(index, out vehicle) || vehicle == null) return false;

            return IsWithinActionReach(vehicle, position);
        }

        private void CompleteArmourFit(Unit actor, DrivableVehicle vehicle)
        {
            if (!TryConsumeArmourPlate(actor))
            {
                ShowTimedActionMessage(actor, TimedActionKind.FitArmour, "Needs an armour plate");
                EndTimedAction();
                return;
            }

            var maxLevel = _drivingTuning.ArmourMaxLevel;
            vehicle.AddArmourLevel(maxLevel);

            var stats = actor != null ? actor.Stats : null;
            if (stats != null && _armourOutcome.Xp > 0f)
                stats.RecordStatExperience(UnitStatKey.Smithing, _armourOutcome.Xp);

            ShowTimedActionMessage(actor, TimedActionKind.FitArmour,
                "Armour " + vehicle.ArmourLevel + "/" + maxLevel);
            EndTimedAction();
        }

        private static int ResolveSmithingLevel(Unit actor)
        {
            var stats = actor != null ? actor.Stats : null;
            return stats != null ? stats.GetStatLevel(UnitStatKey.Smithing) : 1;
        }

        private static bool HasArmourPlate(Unit actor)
        {
            var inventory = actor != null ? actor.Inventory : null;
            if (inventory == null) return false;
            if (!InventoryRuntime.TryGetDefinition(VehicleItemIds.ArmourPlate, out var plate)) return false;

            return inventory.GetQuantity(plate) > 0;
        }

        private static bool TryConsumeArmourPlate(Unit actor)
        {
            var inventory = actor != null ? actor.Inventory : null;
            if (inventory == null) return false;
            if (!InventoryRuntime.TryGetDefinition(VehicleItemIds.ArmourPlate, out var plate)) return false;

            return inventory.RemoveItem(plate, 1);
        }

        private static bool ReadArmourHeld()
        {
            if (VehicleSyntheticInput.Enabled && VehicleSyntheticInput.FitArmourHeld) return true;

            var controllers = PlayerInputController.ActiveInstances;
            for (var i = 0; i < controllers.Count; i++)
            {
                var input = controllers[i];
                if (input == null) continue;

                return input.IsGameplayActionPressed(PlayerInputController.InputActionNameFitArmour);
            }

            return false;
        }
    }
}
