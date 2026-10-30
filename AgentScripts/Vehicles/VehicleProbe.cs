// Play-mode probe for the vehicle host: status, teleport, E press/release, hotwire, synthetic driving, log, facing.
// Every entry is one short run_script call returning a string; no waiting loops and no probe-owned cross-call state.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Characters.Vehicles;
using Zombera.Core;
using Zombera.Driving;
using Zombera.Systems;
using Zombera.World.Traffic;
using Zombera.World.Vehicles;

namespace AgentScripts
{
    /// <summary>
    ///     Play-mode probe for taking, driving and leaving a parked car. Cross-call state lives only in
    ///     <see cref="VehicleSyntheticInput" />; each call recompiles, so nothing else survives between calls.
    /// </summary>
    public static partial class VehicleProbe
    {
        private const float WallSearchRadiusMeters = 30f;
        private const int WallRingSteps = 16;
        private const int WallHitCapacity = 16;

        public static string Status()
        {
            var service = VehicleDrivingService.Instance;
            var current = DirectControlRegistry.Current;
            var sb = new StringBuilder(512);
            sb.AppendLine($"[play] playing={Application.isPlaying} state={StateName()}");
            sb.AppendLine($"[service] {(service != null ? "present" : "absent")} " +
                          $"hotwire={(service != null && service.IsHotwireRunning)}");
            sb.AppendLine($"[dc] current={(current != null ? current.name : "<none>")} " +
                          $"seated={VehicleOccupancy.IsSeated(current)}");
            if (service == null) return sb.ToString().TrimEnd();

            sb.AppendLine($"[index] count={service.IndexCount}");
            AppendNearest(sb, service, current);
            return sb.ToString().TrimEnd();
        }

        public static string TeleportToNearestCar()
        {
            var service = VehicleDrivingService.Instance;
            if (service == null) return "[FAIL] no VehicleDrivingService in the loaded scene";

            var unit = ResolveOrAcquireUnit();
            if (unit == null) return "[FAIL] no controlled unit and no alive squad member to latch";

            var position = unit.transform.position;
            if (!service.TryPickNearest(position.x, position.z, 2000f, out var index, out var distance))
                return "[FAIL] the parked-car index has no car";
            if (!service.TryGetIndexDriverDoor(index, out var door))
                return $"[FAIL] index entry {index} has no driver door";

            if (NavMesh.SamplePosition(door, out var navHit, 3f, NavMesh.AllAreas)) door = navHit.position;
            WarpUnit(unit, door);

            var car = service.TryGetIndexTransform(index, out var foundCar) ? foundCar : null;
            FacePosition(unit, car != null ? car.position : door);
            var carName = car != null ? car.name : "<unknown>";
            return $"warped '{unit.name}' to the driver door of '{carName}' at {Format(door)} " +
                   $"(index={index}, {distance:F2} m from where the unit stood), facing it";
        }

        /// <summary>
        ///     Warps the controlled unit 4 m ahead of the nearest non-bike traffic car along its heading. Traffic
        ///     yields 7 m ahead inside a 2 m corridor, so the car stops and becomes a carjack candidate.
        /// </summary>
        public static string BlockNearestTrafficCar()
        {
            var unit = ResolveOrAcquireUnit();
            if (unit == null) return "[FAIL] no controlled unit and no alive squad member to latch";
            if (!TryFindNearestTrafficCar(unit.transform.position, float.PositiveInfinity, out var snapshot))
                return "[FAIL] no active non-bike traffic car";

            var car = snapshot.Transform;
            var forward = car.forward;
            forward.y = 0f;
            forward = forward.sqrMagnitude < 0.0001f ? Vector3.forward : forward.normalized;

            var point = car.position + (forward * 4f);
            if (NavMesh.SamplePosition(point, out var navHit, 4f, NavMesh.AllAreas)) point = navHit.position;
            WarpUnit(unit, point);
            return $"warped '{unit.name}' 4 m ahead of traffic car id={snapshot.Id} '{car.name}' at {Format(point)}";
        }

        /// <summary>
        ///     Steps the controlled unit to ~1 m from the bumper of the nearest stopped traffic car, inside the
        ///     2 m corridor that keeps it blocked, then reports the 2.5 m carjack reach measured from there.
        /// </summary>
        public static string StepToStoppedTrafficCar()
        {
            var service = VehicleDrivingService.Instance;
            if (service == null) return "[FAIL] no VehicleDrivingService";
            if (!Application.isPlaying) return "[FAIL] not in play mode";

            var unit = ResolveOrAcquireUnit();
            if (unit == null) return "[FAIL] no controlled unit and no alive squad member to latch";
            if (!TryFindNearestTrafficCar(unit.transform.position, 0.5f, out var snapshot))
                return "[FAIL] no stopped non-bike traffic car (speed <= 0.5 m/s)";

            var car = snapshot.Transform;
            if (!TryGetFootprintHalfLength(car, out var halfLength))
                return $"[FAIL] VehicleBounds.ComputeFootprint unavailable for '{car.name}'";

            var forward = car.forward;
            forward.y = 0f;
            forward = forward.sqrMagnitude < 0.0001f ? Vector3.forward : forward.normalized;

            var point = car.position + (forward * (halfLength + 1f));
            if (NavMesh.SamplePosition(point, out var navHit, 1.5f, NavMesh.AllAreas)) point = navHit.position;
            WarpUnit(unit, point);
            FacePosition(unit, car.position);

            var position = unit.transform.position;
            var picked = service.TryPickTrafficCar(
                position.x, position.z, 2.5f, out var pickedId, out _, out var distance) && pickedId == snapshot.Id;
            var distanceText = picked ? $"{distance:F2} m" : "outside 2.5 m";
            return $"stepped to traffic car id={snapshot.Id} '{car.name}' " +
                   $"speed={snapshot.SpeedMetersPerSecond:F2} distance={distanceText}";
        }

        /// <summary>Nearest stopped traffic candidate plus the 2.5 m carjack reach check, in one line of output.</summary>
        public static string TrafficStatus()
        {
            var service = VehicleDrivingService.Instance;
            if (service == null) return "[FAIL] no VehicleDrivingService";

            var actor = DirectControlRegistry.Current;
            var from = actor != null ? actor.transform.position : CameraPosition();
            if (!service.TryPickTrafficCar(from.x, from.z, 2000f, out var carId, out var car, out var distance))
                return "[traffic] no stopped non-bike candidate";

            var traffic = TrafficSystem.Active;
            if (traffic == null || !traffic.TryGetCarById(carId, out var snapshot))
                return $"[FAIL] traffic car id={carId} is no longer bound";

            var pickedNear = service.TryPickTrafficCar(from.x, from.z, 2.5f, out var nearId, out _, out _) &&
                             nearId == carId;
            return $"id={carId} '{car.name}' speed={snapshot.SpeedMetersPerSecond:F2} " +
                   $"blockedByPlayer={snapshot.IsBlockedByPlayer} distance={distance:F2} m " +
                   $"pickableWithin2.5m={pickedNear}";
        }

        /// <summary>Queues an E press through the Input System, like the intro/door probes.</summary>
        public static string PressE()
        {
            if (!Application.isPlaying) return "[FAIL] not in play mode";

            var keyboard = Keyboard.current;
            if (keyboard == null) return "[FAIL] Keyboard.current is null; E not queued";

            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
            return "queued E press via Input System";
        }

        public static string ReleaseE()
        {
            if (!Application.isPlaying) return "[FAIL] not in play mode";

            var keyboard = Keyboard.current;
            if (keyboard == null) return "[FAIL] Keyboard.current is null";

            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            return "queued E release via Input System";
        }

        public static string HotwireStatus()
        {
            var service = VehicleDrivingService.Instance;
            if (service == null) return "[FAIL] no VehicleDrivingService";

            return $"running={service.IsHotwireRunning} progress={service.HotwireProgress01:F3} " +
                   $"remaining={service.HotwireRemainingSeconds:F2}s alarm={service.HotwireAlarmActive}";
        }

        public static string Drive(float throttle, float steer)
        {
            VehicleSyntheticInput.Enabled = true;
            VehicleSyntheticInput.Throttle = Mathf.Clamp(throttle, -1f, 1f);
            VehicleSyntheticInput.Steer = Mathf.Clamp(steer, -1f, 1f);
            return $"synthetic throttle={VehicleSyntheticInput.Throttle:F2} steer={VehicleSyntheticInput.Steer:F2}";
        }

        public static string Handbrake(bool enabled)
        {
            VehicleSyntheticInput.Enabled = true;
            VehicleSyntheticInput.Handbrake = enabled;
            return $"synthetic handbrake={enabled}";
        }

        public static string Horn()
        {
            VehicleSyntheticInput.HornRequested = true;
            return "queued horn (consumed once by the next vehicle tick)";
        }

        public static string StopDriving()
        {
            VehicleSyntheticInput.Clear();
            return "synthetic driving cleared";
        }

        public static string Reset()
        {
            VehicleSyntheticInput.Clear();
            return "VehicleSyntheticInput cleared";
        }

        public static string Log()
        {
            var service = VehicleDrivingService.Instance;
            var unit = DirectControlRegistry.Current;
            var vehicle = service != null ? service.SeatedVehicle : null;
            if (vehicle == null) vehicle = ResolveSeatedVehicle(unit);

            var sb = new StringBuilder(512);
            sb.AppendLine($"[play] playing={Application.isPlaying} state={StateName()}");
            if (vehicle == null)
            {
                sb.AppendLine("[vehicle] <none>");
                sb.AppendLine($"[occupancy] seated={VehicleOccupancy.SeatedCount}");
                return sb.ToString().TrimEnd();
            }

            sb.AppendLine($"[vehicle] '{vehicle.name}' owned={vehicle.IsOwned} pos={Format(vehicle.transform.position)} " +
                          $"yaw={vehicle.YawDegrees:F1} speed={vehicle.Speed:F2} " +
                          $"health={vehicle.Health:F1}/{vehicle.MaxHealth:F1} disabled={vehicle.IsDisabled} " +
                          $"lastImpact={vehicle.LastImpactSpeed:F2} xpAwarded={vehicle.TotalXpAwarded:F2}");
            AppendDriver(sb, unit);
            AppendCamera(sb);
            sb.AppendLine($"[occupancy] seated={VehicleOccupancy.SeatedCount}");
            return sb.ToString().TrimEnd();
        }

        /// <summary>Points the stopped car at the nearest static hit found by a 30 m ring of raycasts.</summary>
        public static string FaceNearestWall()
        {
            var service = VehicleDrivingService.Instance;
            var vehicle = service != null ? service.SeatedVehicle : null;
            if (vehicle == null) return "[FAIL] nobody is seated in a car";
            if (vehicle.Speed > 0.5f) return "[FAIL] the car is moving; stop it first (Drive(0,0) + Handbrake(true))";

            var car = vehicle.transform;
            var origin = car.position + Vector3.up;
            var hits = new RaycastHit[WallHitCapacity];
            var bestDistance = float.PositiveInfinity;
            var bestDirection = Vector3.zero;
            for (var step = 0; step < WallRingSteps; step++)
            {
                var direction = Quaternion.Euler(0f, step * (360f / WallRingSteps), 0f) * Vector3.forward;
                var count = Physics.RaycastNonAlloc(origin, direction, hits, WallSearchRadiusMeters, ~0,
                    QueryTriggerInteraction.Ignore);
                for (var i = 0; i < count; i++)
                {
                    var hit = hits[i];
                    if (!IsWallHit(in hit, car)) continue;
                    if (hit.distance >= bestDistance) continue;

                    bestDistance = hit.distance;
                    bestDirection = direction;
                }
            }

            if (bestDistance == float.PositiveInfinity) return "[FAIL] no wall within 30 m";

            var yaw = Mathf.Atan2(bestDirection.x, bestDirection.z);
            vehicle.SetYawRadians(yaw);
            return $"faced the nearest wall {bestDistance:F2} m away (yaw {yaw * Mathf.Rad2Deg:F1}°)";
        }

        private static bool TryFindNearestTrafficCar(Vector3 position, float maxSpeed, out TrafficCarSnapshot nearest)
        {
            nearest = default;
            var traffic = TrafficSystem.Active;
            if (traffic == null) return false;

            var bestSqr = float.PositiveInfinity;
            for (var i = 0; i < traffic.ActiveCarCount; i++)
            {
                if (!traffic.TryGetActiveCar(i, out var snapshot)) continue;
                if (snapshot.IsBike) continue;
                if (snapshot.SpeedMetersPerSecond > maxSpeed) continue;

                var car = snapshot.Transform;
                if (car == null) continue;

                var delta = car.position - position;
                var sqr = (delta.x * delta.x) + (delta.z * delta.z);
                if (sqr >= bestSqr) continue;

                bestSqr = sqr;
                nearest = snapshot;
            }

            return bestSqr < float.PositiveInfinity;
        }

        // VehicleBounds is internal to Zombera.World, so the probe reaches it by reflection; one call per entry.
        private static bool TryGetFootprintHalfLength(Transform car, out float halfLength)
        {
            halfLength = 0f;
            var boundsType = FindType("Zombera.World.Vehicles.VehicleBounds");
            if (boundsType == null) return false;

            var compute = boundsType.GetMethod(
                "ComputeFootprint",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (compute == null) return false;

            var footprint = (VehicleFootprint)compute.Invoke(null, new object[] { car });
            halfLength = footprint.HalfLength;
            return halfLength > 0f;
        }

        private static Type FindType(string fullName)
        {
            var type = Type.GetType(fullName + ", Zombera.World");
            if (type != null) return type;

            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (var i = 0; i < assemblies.Length; i++)
            {
                type = assemblies[i].GetType(fullName);
                if (type != null) return type;
            }

            return null;
        }

        private static void AppendNearest(StringBuilder sb, VehicleDrivingService service, Unit current)
        {
            var from = current != null ? current.transform.position : CameraPosition();
            if (service.TryPickNearest(from.x, from.z, 500f, out var index, out var distance) &&
                service.TryGetIndexTransform(index, out var car))
            {
                sb.AppendLine($"[nearest] '{car.name}' distance={distance:F2} m index={index}");
                return;
            }

            sb.AppendLine("[nearest] <none>");
        }

        private static void AppendDriver(StringBuilder sb, Unit unit)
        {
            var stats = unit != null ? unit.Stats : null;
            if (stats == null)
            {
                sb.AppendLine("[driver] <none>");
                return;
            }

            var level = stats.GetStatLevel(UnitStatKey.Driving);
            var xp = stats.GetStatExperience(UnitStatKey.Driving);
            sb.AppendLine($"[driver] '{unit.name}' drivingLevel={level} drivingXp={xp:F2}");
        }

        private static void AppendCamera(StringBuilder sb)
        {
            var main = Camera.main;
            var follow = main != null ? main.GetComponent<PlayerFollowCamera>() : null;
            sb.AppendLine($"[camera] follow={(follow != null ? follow.name : "<none>")} " +
                          $"hasProfile={(follow != null && follow.HasProfile)}");
        }

        private static bool IsWallHit(in RaycastHit hit, Transform car)
        {
            var collider = hit.collider;
            if (collider == null) return false;
            if (collider is TerrainCollider) return false;
            if (collider.transform.IsChildOf(car.root)) return false;

            return collider.GetComponentInParent<Unit>() == null;
        }

        private static Unit ResolveOrAcquireUnit()
        {
            var current = DirectControlRegistry.Current;
            if (current != null) return current;

            var manager = SquadManager.HasInstance
                ? SquadManager.Instance
                : UnityEngine.Object.FindFirstObjectByType<SquadManager>(FindObjectsInactive.Include);
            if (manager == null) return null;

            var member = PickMember(manager);
            if (member == null || member.Unit == null) return null;

            manager.SetSelectedMembers(new List<SquadMember>(1) { member });
            DirectControlRegistry.Acquire(member.Unit);
            return member.Unit;
        }

        private static SquadMember PickMember(SquadManager manager)
        {
            SquadMember fallback = null;
            foreach (var member in manager.SquadMembers)
            {
                if (member == null || member.Unit == null) continue;
                if (member.UnitHealth == null || member.UnitHealth.IsDead) continue;
                if (member.Unit.Role == UnitRole.Player) return member;

                fallback ??= member;
            }

            return fallback;
        }

        private static DrivableVehicle ResolveSeatedVehicle(Unit unit)
        {
            if (unit == null) return null;
            if (!VehicleOccupancy.TryGetVehicle(unit, out var vehicleObject) || vehicleObject == null) return null;

            return vehicleObject.GetComponent<DrivableVehicle>();
        }

        private static void WarpUnit(Unit unit, Vector3 position)
        {
            var agent = unit.GetComponent<NavMeshAgent>();
            if (agent != null && agent.enabled && agent.Warp(position)) return;

            unit.transform.position = position;
        }

        private static void FacePosition(Unit unit, Vector3 target)
        {
            var facing = target - unit.transform.position;
            facing.y = 0f;
            if (facing.sqrMagnitude <= 0.0001f) return;

            unit.transform.rotation = Quaternion.LookRotation(facing.normalized, Vector3.up);
        }

        private static string StateName()
        {
            var manager = GameManager.Instance;
            return manager != null ? manager.CurrentState.ToString() : "n/a";
        }

        private static Vector3 CameraPosition()
        {
            var camera = Camera.main;
            return camera != null ? camera.transform.position : Vector3.zero;
        }

        private static string Format(Vector3 value) => value.ToString("F2");
    }
}
