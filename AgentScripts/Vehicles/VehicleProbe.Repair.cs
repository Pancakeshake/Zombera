// Probe additions for the repair kit: grant one, damage a car, read the repair action and hold the key.
using UnityEngine;
using Zombera.Characters.DirectControl;
using Zombera.Driving;
using Zombera.Inventory;
using Zombera.World.Vehicles;

namespace AgentScripts
{
    public static partial class VehicleProbe
    {
        /// <summary>Adds one repair kit to the controlled unit's inventory.</summary>
        public static string GrantRepairKit()
        {
            var unit = ResolveOrAcquireUnit();
            if (unit == null) return "[FAIL] no controlled unit and no alive squad member to latch";

            if (!InventoryRuntime.TryGetDefinition(VehicleItemIds.RepairKit, out var kit))
                return $"[FAIL] item '{VehicleItemIds.RepairKit}' is not in the item catalog";

            var inventory = unit.Inventory;
            if (inventory == null) return $"[FAIL] '{unit.name}' has no inventory";

            if (!inventory.AddItem(kit, 1)) return $"[FAIL] '{unit.name}' refused the repair kit (weight?)";

            return $"granted 1x '{kit.displayName}' to '{unit.name}' (now {inventory.GetQuantity(kit)})";
        }

        /// <summary>Applies damage to the seated car, else the nearest car that has a DrivableVehicle.</summary>
        public static string DamageCar(float amount)
        {
            var vehicle = ResolveRepairVehicle();
            if (vehicle == null) return "[FAIL] no car with a DrivableVehicle is available";

            vehicle.ApplyDamage(amount);
            return $"damaged '{vehicle.name}' by {amount:F1}: health={vehicle.Health:F1}/{vehicle.MaxHealth:F1} " +
                   $"disabled={vehicle.IsDisabled}";
        }

        /// <summary>Repair action state, the controlled unit's kit count and the car's health.</summary>
        public static string RepairStatus()
        {
            var service = VehicleDrivingService.Instance;
            if (service == null) return "[FAIL] no VehicleDrivingService";

            var actor = DirectControlRegistry.Current;
            var kitText = "kit=?";
            if (actor != null && InventoryRuntime.TryGetDefinition(VehicleItemIds.RepairKit, out var kit))
                kitText = "kit=" + (actor.Inventory != null ? actor.Inventory.GetQuantity(kit) : -1);

            var vehicle = ResolveRepairVehicle();
            var carText = vehicle != null
                ? $"'{vehicle.name}' health={vehicle.Health:F1}/{vehicle.MaxHealth:F1} disabled={vehicle.IsDisabled}"
                : "<none>";

            return $"repairRunning={service.IsRepairRunning} progress={service.RepairProgress01:F3} " +
                   $"remaining={service.RepairRemainingSeconds:F2}s {kitText} car={carText}";
        }

        /// <summary>Holds or releases the synthetic repair key; the service resolves the real action name.</summary>
        public static string HoldRepair(bool held)
        {
            VehicleSyntheticInput.Enabled = true;
            VehicleSyntheticInput.RepairHeld = held;
            return $"synthetic repair hold={held}";
        }

        private static DrivableVehicle ResolveRepairVehicle()
        {
            var seated = ResolveProbeVehicle();
            if (seated != null) return seated;

            var service = VehicleDrivingService.Instance;
            var unit = ResolveOrAcquireUnit();
            if (service == null || unit == null) return null;

            DrivableVehicle nearest = null;
            var origin = unit.transform.position;
            var bestSqr = float.PositiveInfinity;
            for (var i = 0; i < service.IndexCount; i++)
            {
                if (!service.TryGetIndexVehicle(i, out var vehicle) || vehicle == null) continue;

                var delta = vehicle.transform.position - origin;
                var sqr = (delta.x * delta.x) + (delta.z * delta.z);
                if (sqr >= bestSqr) continue;

                bestSqr = sqr;
                nearest = vehicle;
            }

            return nearest;
        }
    }
}
