// Scope: vehicle save capture and load restore — build the payload, plan it, claim or spawn cars and log one summary.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.Vehicles;
using Zombera.Core;
using Zombera.Driving;
using Zombera.Systems;

namespace Zombera.World.Vehicles
{
    public sealed partial class VehicleDrivingService
    {
        private const string TrafficNameSuffix = "_Traffic";

        private readonly List<DrivableVehicle> _saveVehicles = new(8);
        private readonly List<VehicleRestoreRecord> _existingRecords = new(8);
        private readonly List<VehicleRestoreRecord> _unresolvedRecords = new(8);
        private readonly List<ParkedCarRef> _parkedRefs = new(64);
        private readonly List<Transform> _parkedTransforms = new(64);
        private readonly List<Unit> _restoreDriverCandidates = new(16);

        private static VehicleSaveData _pendingLoad;
        private int _restoredApplied;
        private int _rebuiltApplied;
        private int _respawnedApplied;
        private int _droppedApplied;

        public string LastRestoreSummary { get; private set; } = string.Empty;
        public IReadOnlyList<DrivableVehicle> OwnedVehicles => _ownedVehicles;

        public int OwnedCount
        {
            get
            {
                var count = 0;
                for (var i = 0; i < _ownedVehicles.Count; i++)
                {
                    if (_ownedVehicles[i] != null) count++;
                }

                return count;
            }
        }

        /// <summary>Captures every owned car plus the seated one, then appends entries a previous load could not apply.</summary>
        public VehicleSaveData BuildSaveData()
        {
            EnsureRestorePrefabs();

            var data = new VehicleSaveData
            {
                worldSeed = CurrentWorldSeed,
                hasData = true
            };

            CollectSaveVehicles();
            for (var i = 0; i < _saveVehicles.Count; i++)
            {
                var vehicle = _saveVehicles[i];
                var seated = ReferenceEquals(vehicle, _vehicle) && _driver != null;
                data.vehicles.Add(ToSaveEntry(BuildRecord(vehicle, seated)));
            }

            for (var i = 0; i < _unresolvedRecords.Count; i++)
                data.unresolved.Add(ToSaveEntry(_unresolvedRecords[i]));

            return data;
        }

        /// <summary>Queues the payload when the host is absent; otherwise applies it now.</summary>
        public static void ApplyOrQueueLoad(VehicleSaveData saveData)
        {
            if (saveData is not { hasData: true }) return;

            var service = Instance;
            if (service == null)
            {
                _pendingLoad = saveData;
                return;
            }

            service.ApplyLoad(saveData);
        }

        /// <summary>Plans the saved entries against this world and applies one operation per entry.</summary>
        public void ApplyLoad(VehicleSaveData saveData)
        {
            if (saveData is not { hasData: true }) return;

            EnsureRestorePrefabs();
            CollectParkedCars();
            CollectExistingRecords();

            var records = MergeRecords(saveData);
            if (records.Count == 0)
            {
                _unresolvedRecords.Clear();
                return;
            }

            var tolerance = _drivingTuning.RestoreHomeToleranceMeters;
            var plan = VehicleRestorePlanner.Plan(
                records,
                CurrentWorldSeed,
                _parkedRefs,
                _knownModelKeys,
                tolerance);

            var operations = VehicleRestoreApplication.Resolve(plan, _existingRecords, tolerance);
            ApplyOperations(operations);

            LastRestoreSummary =
                $"[VehicleSave] restored={_restoredApplied} rebuilt={_rebuiltApplied} " +
                $"respawned={_respawnedApplied} dropped={_droppedApplied} " +
                $"unresolved={_unresolvedRecords.Count}";
            Debug.Log(LastRestoreSummary);
            LogUnresolvedWarnings();
        }

        private void ApplyOperations(List<VehicleRestoreOperation> operations)
        {
            _restoredApplied = 0;
            _rebuiltApplied = 0;
            _respawnedApplied = 0;
            _droppedApplied = 0;
            _unresolvedRecords.Clear();

            for (var i = 0; i < operations.Count; i++)
            {
                var operation = operations[i];
                var decision = operation.Decision;
                var entry = decision.Entry;

                if (operation.Kind == VehicleRestoreOperationKind.Dropped)
                {
                    _droppedApplied++;
                    LogDroppedWarning(entry);
                    continue;
                }

                if (operation.Kind == VehicleRestoreOperationKind.Unresolved)
                {
                    _unresolvedRecords.Add(entry);
                    continue;
                }

                var vehicle = ResolveOperationVehicle(operation);
                if (vehicle == null)
                {
                    _unresolvedRecords.Add(entry);
                    continue;
                }

                _restoredApplied++;
                if (operation.Kind != VehicleRestoreOperationKind.UpdateExisting)
                {
                    if (decision.Rebuilt) _rebuiltApplied++;
                    if (decision.Respawned) _respawnedApplied++;
                }

                if (entry.WasSeated) MoveSavedDriverToDoor(vehicle);
            }
        }

        private DrivableVehicle ResolveOperationVehicle(VehicleRestoreOperation operation)
        {
            var entry = operation.Decision.Entry;
            if (operation.Kind == VehicleRestoreOperationKind.UpdateExisting)
            {
                if (operation.ExistingIndex < 0 || operation.ExistingIndex >= _saveVehicles.Count) return null;
                var existing = _saveVehicles[operation.ExistingIndex];
                return existing != null ? ApplyRecord(existing.transform, entry) : null;
            }

            if (operation.Kind == VehicleRestoreOperationKind.ClaimParked)
            {
                var index = operation.Decision.ParkedIndex;
                if (index < 0 || index >= _parkedTransforms.Count) return null;
                var car = _parkedTransforms[index];
                return car != null ? ApplyRecord(car, entry) : null;
            }

            return SpawnRecord(entry);
        }

        private DrivableVehicle ApplyRecord(Transform car, VehicleRestoreRecord entry)
        {
            if (car == null || entry == null) return null;

            var vehicle = EnsureDrivableVehicle(car);
            if (_runtimeRoot != null) car.SetParent(_runtimeRoot, true);

            ReleaseRestoreExclusion(vehicle);
            vehicle.Configure(_drivingTuning);
            vehicle.RestoreFromSave(
                entry.X,
                entry.Z,
                entry.Yaw,
                entry.Health,
                entry.ArmourLevel,
                entry.HomeX,
                entry.HomeZ,
                entry.Kind,
                entry.SourceName);
            vehicle.SetModelKeyForSave(entry.ModelKey);
            vehicle.SetTrafficExclusionHandle(
                ReserveTrafficSpace(vehicle.transform.position, _drivingTuning.RestoreExclusionRadiusMeters));

            EnsureOwnedListContains(vehicle);
            MarkIndexDirty();
            return vehicle;
        }

        private DrivableVehicle SpawnRecord(VehicleRestoreRecord entry)
        {
            if (entry == null || !TryGetRestorePrefab(entry.ModelKey, out var prefab)) return null;

            var rotation = Quaternion.Euler(0f, entry.Yaw * Mathf.Rad2Deg, 0f);
            var spawn = new Vector3(entry.X, entry.Y, entry.Z);
            var instance = Instantiate(prefab, spawn, rotation, _runtimeRoot);
            if (instance == null) return null;

            if (entry.IsParked && !string.IsNullOrEmpty(entry.SourceName)) instance.name = entry.SourceName;
            return ApplyRecord(instance.transform, entry);
        }

        private void CollectSaveVehicles()
        {
            _saveVehicles.Clear();
            for (var i = 0; i < _ownedVehicles.Count; i++)
            {
                var vehicle = _ownedVehicles[i];
                if (vehicle != null) _saveVehicles.Add(vehicle);
            }

            if (_vehicle != null && !_saveVehicles.Contains(_vehicle)) _saveVehicles.Add(_vehicle);
        }

        private void CollectExistingRecords()
        {
            CollectSaveVehicles();
            _existingRecords.Clear();

            for (var i = 0; i < _saveVehicles.Count; i++)
                _existingRecords.Add(BuildRecord(_saveVehicles[i], false));
        }

        private VehicleRestoreRecord BuildRecord(DrivableVehicle vehicle, bool wasSeated)
        {
            var car = vehicle.transform;
            var traffic = vehicle.IsSaveTraffic;
            return new VehicleRestoreRecord
            {
                WorldSeed = CurrentWorldSeed,
                Kind = traffic ? VehicleRestoreKinds.Traffic : VehicleRestoreKinds.Parked,
                SourceName = traffic ? string.Empty : ResolveSourceName(vehicle),
                ModelKey = ResolveModelKey(vehicle),
                HomeX = vehicle.HasHome ? vehicle.HomeX : car.position.x,
                HomeZ = vehicle.HasHome ? vehicle.HomeZ : car.position.z,
                X = car.position.x,
                Y = car.position.y,
                Z = car.position.z,
                Yaw = vehicle.State.Yaw,
                Health = vehicle.Health,
                ArmourLevel = vehicle.ArmourLevel,
                WasSeated = wasSeated
            };
        }

        private static string ResolveSourceName(DrivableVehicle vehicle)
        {
            if (!string.IsNullOrEmpty(vehicle.SaveSourceName)) return vehicle.SaveSourceName;
            return vehicle.transform.name;
        }

        private string ResolveModelKey(DrivableVehicle vehicle)
        {
            if (!string.IsNullOrEmpty(vehicle.SaveModelKey)) return vehicle.SaveModelKey;
            if (vehicle.IsSaveTraffic) return StripTrafficSuffix(vehicle.transform.name);

            var model = VehicleBounds.ResolveModelName(vehicle.transform);
            for (var i = 0; i < _restorePrefabModels.Length; i++)
            {
                if (string.Equals(_restorePrefabModels[i], model, StringComparison.Ordinal))
                    return _restorePrefabKeys[i];
            }

            return model;
        }

        private void CollectParkedCars()
        {
            _parkedRefs.Clear();
            _parkedTransforms.Clear();

            var root = ResolveParkedCarsRoot();
            if (root == null) return;

            for (var i = 0; i < root.childCount; i++)
            {
                var child = root.GetChild(i);
                if (child == null) continue;

                if (child.name.StartsWith(TilePrefix, StringComparison.Ordinal))
                {
                    for (var j = 0; j < child.childCount; j++) AddParkedRef(child.GetChild(j));
                    continue;
                }

                AddParkedRef(child);
            }
        }

        private void AddParkedRef(Transform car)
        {
            if (car == null) return;
            if (car.GetComponent<DrivableVehicle>() != null) return;

            var position = car.position;
            _parkedTransforms.Add(car);
            _parkedRefs.Add(new ParkedCarRef(car.name, position.x, position.z));
        }

        private void MoveSavedDriverToDoor(DrivableVehicle vehicle)
        {
            if (vehicle == null) return;

            var unit = FindSavedDriver(vehicle);
            if (unit == null)
            {
                Debug.LogWarning(
                    $"[VehicleSave] restored car '{vehicle.name}' was saved with a driver, but no alive player " +
                    $"or squad member is within {ResolveDriverSearchRadius(vehicle):F1} m of it.");
                return;
            }

            MoveUnitToDriverDoor(vehicle, unit);
        }

        private Unit FindSavedDriver(DrivableVehicle vehicle)
        {
            var manager = UnitManager.Instance;
            if (manager == null) return null;

            var position = vehicle.transform.position;
            var candidates = manager.FindNearbyUnits(
                position,
                ResolveDriverSearchRadius(vehicle),
                _restoreDriverCandidates);
            Unit nearest = null;
            var nearestSquared = float.PositiveInfinity;

            for (var i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                if (!IsSavedDriver(candidate)) continue;

                var squared = (candidate.transform.position - position).sqrMagnitude;
                if (squared >= nearestSquared) continue;

                nearestSquared = squared;
                nearest = candidate;
            }

            return nearest;
        }

        private static bool IsSavedDriver(Unit unit)
        {
            if (unit == null || !unit.IsAlive) return false;
            if (unit.Faction != UnitFaction.Survivor) return false;
            return unit.Role is UnitRole.Player or UnitRole.SquadMember;
        }

        private static float ResolveDriverSearchRadius(DrivableVehicle vehicle)
        {
            var footprint = vehicle.Footprint;
            var diagonal = Mathf.Sqrt(
                (footprint.HalfWidth * footprint.HalfWidth) + (footprint.HalfLength * footprint.HalfLength)) * 2f;
            return diagonal + 2f;
        }

        private static void MoveUnitToDriverDoor(DrivableVehicle vehicle, Unit unit)
        {
            var position = vehicle.transform.position;
            var footprint = vehicle.Footprint;
            VehicleExitPlanner.DriverDoor(
                position.x,
                position.z,
                vehicle.State.Yaw,
                in footprint,
                VehicleExitPlanner.DefaultClearance,
                out var doorX,
                out var doorZ);

            UnitNavUtils.PlaceUnitOnNavMesh(
                unit.gameObject,
                new Vector3(doorX, position.y, doorZ),
                4f,
                false);
        }

        private static void LogDroppedWarning(VehicleRestoreRecord entry)
        {
            Debug.LogWarning(
                $"[VehicleSave] dropped kind='{entry.Kind}' source='{entry.SourceName}' model='{entry.ModelKey}' " +
                $"at ({entry.X:F1}, {entry.Z:F1}); its parked spot is already claimed by another entry.");
        }

        private void LogUnresolvedWarnings()
        {
            for (var i = 0; i < _unresolvedRecords.Count; i++)
            {
                var entry = _unresolvedRecords[i];
                Debug.LogWarning(
                    $"[VehicleSave] unresolved kind='{entry.Kind}' source='{entry.SourceName}' " +
                    $"model='{entry.ModelKey}' at ({entry.X:F1}, {entry.Z:F1}) " +
                    $"home ({entry.HomeX:F1}, {entry.HomeZ:F1}); kept for the next load.");
            }
        }

        private static int CurrentWorldSeed =>
            ProceduralWorldSession.IsActive ? ProceduralWorldSession.WorldSeed : 0;

        private static string StripTrafficSuffix(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            if (!name.EndsWith(TrafficNameSuffix, StringComparison.Ordinal)) return name;

            return name.Substring(0, name.Length - TrafficNameSuffix.Length);
        }

        private void Start()
        {
            DrainPendingLoad();
        }

        private static void DrainPendingLoad()
        {
            var pending = _pendingLoad;
            if (pending == null) return;

            _pendingLoad = null;
            var service = Instance;
            if (service != null) service.ApplyLoad(pending);
        }
    }
}
