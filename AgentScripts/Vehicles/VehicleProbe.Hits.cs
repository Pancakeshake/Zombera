// Probe additions for P5: aim the stopped car at a zombie and read the run-over counters, health and SFX count.

using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.Audio;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Driving;
using Zombera.Systems;
using Zombera.World.Vehicles;

namespace AgentScripts
{
    public static partial class VehicleProbe
    {
        private const float ZombieSearchRadiusMeters = 80f;

        /// <summary>Points the stopped car at the nearest alive zombie within 80 m and reports it.</summary>
        public static string AimAtNearestZombie()
        {
            var vehicle = ResolveProbeVehicle();
            if (vehicle == null) return "[FAIL] nobody is seated in a car";
            if (vehicle.Speed > 0.5f) return "[FAIL] the car is moving; stop it first (Drive(0,0) + Handbrake(true))";

            var manager = UnitManager.Instance;
            if (manager == null) return "[FAIL] no UnitManager";

            var centre = vehicle.transform.position;
            var nearby = new List<Unit>(16);
            manager.FindNearbyUnits(centre, ZombieSearchRadiusMeters, nearby);

            Unit nearest = null;
            var bestSquared = float.PositiveInfinity;
            for (var i = 0; i < nearby.Count; i++)
            {
                var candidate = nearby[i];
                if (candidate == null || !candidate.IsAlive) continue;
                if (candidate.Faction != UnitFaction.Zombie && candidate.Role != UnitRole.Zombie) continue;

                var delta = candidate.transform.position - centre;
                var squared = (delta.x * delta.x) + (delta.z * delta.z);
                if (squared >= bestSquared) continue;

                bestSquared = squared;
                nearest = candidate;
            }

            if (nearest == null) return $"[FAIL] no alive zombie within {ZombieSearchRadiusMeters:F0} m";

            var toTarget = nearest.transform.position - centre;
            var yaw = Mathf.Atan2(toTarget.x, toTarget.z);
            vehicle.SetYawRadians(yaw);
            var distance = Mathf.Sqrt(bestSquared);
            return $"aimed at zombie '{nearest.name}' distance={distance:F2} m (yaw {yaw * Mathf.Rad2Deg:F1}°)";
        }

        /// <summary>Run-over counters, car/driver health and the live engine-source registration count.</summary>
        public static string HitLog()
        {
            var vehicle = ResolveProbeVehicle();
            if (vehicle == null) return "[vehicle] <none>";

            var driver = vehicle.Driver;
            var health = driver != null ? driver.Health : null;
            var driverHealth = health != null ? $"{health.CurrentHealth:F1}/{health.MaxHealth:F1}" : "<none>";

            var sb = new StringBuilder(256);
            sb.AppendLine($"[hits] unitHits={vehicle.UnitHitCount} civilianHits={vehicle.CivilianHitCount} " +
                          $"lastVictim='{vehicle.LastVictimName}' lastImpact={vehicle.LastImpactSpeed:F2} " +
                          $"lastKilled={vehicle.LastKilled}");
            sb.AppendLine($"[health] car={vehicle.Health:F1}/{vehicle.MaxHealth:F1} driver={driverHealth} " +
                          $"engineSources={SfxEngineSources.Count}");
            return sb.ToString().TrimEnd();
        }

        private static DrivableVehicle ResolveProbeVehicle()
        {
            var service = VehicleDrivingService.Instance;
            if (service != null && service.SeatedVehicle != null) return service.SeatedVehicle;

            return ResolveSeatedVehicle(DirectControlRegistry.Current);
        }
    }
}
