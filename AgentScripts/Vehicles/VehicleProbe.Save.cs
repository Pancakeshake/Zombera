// Probe additions for P6: one in-memory provider round trip and an owned-car status line. No SaveSystem calls.

using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.Core;
using Zombera.Systems;
using Zombera.World.Traffic;
using Zombera.World.Vehicles;

namespace AgentScripts
{
    public static partial class VehicleProbe
    {
        /// <summary>Provider OnSave -> JsonUtility -> move cars -> OnLoad, then reports the restore summary and pose errors.</summary>
        public static string SaveRoundTrip()
        {
            var service = VehicleDrivingService.Instance;
            if (service == null) return "[FAIL] no VehicleDrivingService";

            var provider = UnityEngine.Object.FindFirstObjectByType<VehicleSaveProvider>();
            if (provider == null) return "[FAIL] no VehicleSaveProvider (SaveManager not initialized)";

            var data = new GameSaveData();
            provider.OnSave(data);
            var json = JsonUtility.ToJson(data);
            var copy = JsonUtility.FromJson<GameSaveData>(json);
            if (copy?.vehicles is not { hasData: true })
                return "[FAIL] the provider wrote no vehicle payload";

            var entries = copy.vehicles.vehicles ?? new List<VehicleSaveEntry>();
            var owned = new List<DrivableVehicle>(service.OwnedVehicles);
            for (var i = 0; i < owned.Count; i++)
            {
                if (owned[i] != null) owned[i].transform.position += new Vector3(25f, 0f, 25f);
            }

            provider.OnLoad(copy);

            var sb = new StringBuilder(512);
            sb.AppendLine(service.LastRestoreSummary);
            sb.AppendLine($"jsonBytes={json.Length} savedEntries={entries.Count} owned={service.OwnedCount}");

            var restored = service.OwnedVehicles;
            var count = Mathf.Min(entries.Count, restored.Count);
            for (var i = 0; i < count; i++)
            {
                var entry = entries[i];
                var car = restored[i];
                if (entry == null || car == null) continue;

                var position = car.transform.position;
                var deltaX = position.x - entry.x;
                var deltaZ = position.z - entry.z;
                var planar = Mathf.Sqrt((deltaX * deltaX) + (deltaZ * deltaZ));
                var vertical = Mathf.Abs(position.y - entry.y);
                sb.AppendLine($"'{car.name}' planar={planar:F2} m vertical={vertical:F2} m health={car.Health:F1}");
            }

            return sb.ToString().TrimEnd();
        }

        /// <summary>Owned car count plus each car's health; no simulation queries.</summary>
        public static string SaveStatus()
        {
            var service = VehicleDrivingService.Instance;
            if (service == null) return "[vehicle-save] service=<none>";

            var sb = new StringBuilder(256);
            sb.AppendLine($"[vehicle-save] owned={service.OwnedCount} seated={(service.SeatedVehicle != null)}");
            var owned = service.OwnedVehicles;
            for (var i = 0; i < owned.Count; i++)
            {
                var car = owned[i];
                if (car == null) continue;

                sb.AppendLine($"'{car.name}' health={car.Health:F1}/{car.MaxHealth:F1} " +
                              $"disabled={car.IsDisabled} owned={car.IsOwned}");
            }

            return sb.ToString().TrimEnd();
        }

        /// <summary>Each owned car plus the planar distance to its nearest active traffic car.</summary>
        public static string TrafficOverlapCheck()
        {
            var service = VehicleDrivingService.Instance;
            if (service == null) return "[vehicle-traffic] service=<none>";

            var traffic = TrafficSystem.Active;
            var sb = new StringBuilder(512);
            sb.AppendLine($"[vehicle-traffic] owned={service.OwnedCount} " +
                          $"activeTraffic={(traffic != null ? traffic.ActiveCarCount : 0)}");

            var owned = service.OwnedVehicles;
            for (var i = 0; i < owned.Count; i++)
            {
                var car = owned[i];
                if (car == null) continue;

                var nearest = NearestTrafficDistance(traffic, car.transform.position);
                var distance = float.IsPositiveInfinity(nearest) ? "none" : $"{nearest:F2} m";
                sb.AppendLine($"'{car.name}' nearestTraffic={distance}");
            }

            return sb.ToString().TrimEnd();
        }

        private static float NearestTrafficDistance(TrafficSystem traffic, Vector3 position)
        {
            if (traffic == null) return float.PositiveInfinity;

            var nearestSquared = float.PositiveInfinity;
            var count = traffic.ActiveCarCount;
            for (var i = 0; i < count; i++)
            {
                if (!traffic.TryGetActiveCar(i, out var snapshot)) continue;

                var other = snapshot.Transform;
                if (other == null) continue;

                var deltaX = other.position.x - position.x;
                var deltaZ = other.position.z - position.z;
                var squared = (deltaX * deltaX) + (deltaZ * deltaZ);
                if (squared < nearestSquared) nearestSquared = squared;
            }

            return Mathf.Sqrt(nearestSquared);
        }
    }
}
