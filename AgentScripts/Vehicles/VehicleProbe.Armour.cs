// Probe additions for armour plates: grant one, read the fit action and hold its key.
using Zombera.Characters.DirectControl;
using Zombera.Driving;
using Zombera.Inventory;
using Zombera.World.Vehicles;

namespace AgentScripts
{
    public static partial class VehicleProbe
    {
        /// <summary>Adds one armour plate to the controlled unit's inventory.</summary>
        public static string GrantArmourPlate()
        {
            var unit = ResolveOrAcquireUnit();
            if (unit == null) return "[FAIL] no controlled unit and no alive squad member to latch";

            if (!InventoryRuntime.TryGetDefinition(VehicleItemIds.ArmourPlate, out var plate))
                return $"[FAIL] item '{VehicleItemIds.ArmourPlate}' is not in the item catalog";

            var inventory = unit.Inventory;
            if (inventory == null) return $"[FAIL] '{unit.name}' has no inventory";

            if (!inventory.AddItem(plate, 1)) return $"[FAIL] '{unit.name}' refused the armour plate (weight?)";

            return $"granted 1x '{plate.displayName}' to '{unit.name}' (now {inventory.GetQuantity(plate)})";
        }

        /// <summary>Holds or releases the synthetic armour-fit key.</summary>
        public static string HoldFitArmour(bool held)
        {
            VehicleSyntheticInput.Enabled = true;
            VehicleSyntheticInput.FitArmourHeld = held;
            return $"synthetic armour fit hold={held}";
        }

        /// <summary>Armour-fit state, the controlled unit's plate count and the car's level.</summary>
        public static string ArmourStatus()
        {
            var service = VehicleDrivingService.Instance;
            if (service == null) return "[FAIL] no VehicleDrivingService";

            var actor = DirectControlRegistry.Current;
            var plateText = "plate=?";
            if (actor != null && InventoryRuntime.TryGetDefinition(VehicleItemIds.ArmourPlate, out var plate))
                plateText = "plate=" + (actor.Inventory != null ? actor.Inventory.GetQuantity(plate) : -1);

            var vehicle = ResolveRepairVehicle();
            var carText = vehicle != null
                ? $"'{vehicle.name}' armour={vehicle.ArmourLevel}/{service.ArmourMaxLevel}"
                : "<none>";

            return $"fitting={service.IsArmourFitRunning} progress={service.ArmourFitProgress01:F3} " +
                   $"remaining={service.ArmourFitRemainingSeconds:F2}s {plateText} car={carText}";
        }
    }
}
