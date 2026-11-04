// Scope: taking a seat (order Direct Control settled on), the exit placement, and every forced-eject path.
using System;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Characters.Vehicles;
using Zombera.Core;
using Zombera.Driving;
using Zombera.World.Roads;

namespace Zombera.World.Vehicles
{
    public sealed partial class VehicleDrivingService
    {
        private static bool _loggedVehicleComponent;

        /// <summary>
        ///     Seats <paramref name="actor" /> in <paramref name="car" />. The unit root stays active: the controller
        ///     and agent are disabled, visuals are hidden, and the unit is parented to the car's seat anchor.
        /// </summary>
        private bool Enter(Unit actor, Transform car, VehicleEntryKind kind)
        {
            if (actor == null || car == null || _driver != null) return false;

            var modelName = VehicleBounds.ResolveModelName(car);
            if (IsBike(modelName, car.name)) return false;
            if (VehicleOccupancy.IsSeated(actor)) return false;

            var vehicle = EnsureDrivableVehicle(car);
            ReleaseRestoreExclusion(vehicle);
            vehicle.CaptureHomeForSave(kind == VehicleEntryKind.Carjack, car.name);
            if (_runtimeRoot != null) car.SetParent(_runtimeRoot, true);
            vehicle.Configure(_drivingTuning);
            vehicle.Seat(actor);

            _driver = actor;
            _vehicle = vehicle;
            _seatedController = actor.Controller;
            _seatedAgent = actor.GetComponent<NavMeshAgent>();

            if (_seatedController != null)
            {
                _seatedController.Stop();
                _seatedController.enabled = false;
            }

            if (_seatedAgent != null) _seatedAgent.enabled = false;

            PrepareUnitVisuals(actor);
            vehicle.AttachSeatedUnit(actor);
            VehicleOccupancy.Seat(actor, car.gameObject);
            DirectControlRegistry.Suspend(this);

            ResolveCamera();
            if (_camera != null)
            {
                _camera.PushProfile(this, 16f, 10f, 0.04f);
                _camera.SetTarget(_cameraAnchor != null ? _cameraAnchor.transform : vehicle.transform);
            }

            if (_cameraAnchor != null) _cameraAnchor.SetVehicle(vehicle);
            if (actor.Health != null) actor.Health.Died += OnDriverDied;

            PublishEntered(actor, vehicle, kind);
            return true;
        }

        /// <summary>Leaves the car; a non-forced exit is refused at or above 3 m/s (the E press is still consumed).</summary>
        private void ExitVehicle(bool forced)
        {
            var actor = _driver;
            var vehicle = _vehicle;
            if (actor == null)
            {
                ClearSeatState();
                return;
            }

            if (!forced && vehicle != null && vehicle.Speed >= DrivableVehicle.ExitSpeedLimitMetersPerSecond) return;

            if (actor.Health != null) actor.Health.Died -= OnDriverDied;

            if (vehicle != null)
            {
                vehicle.DetachSeatedUnit(actor);
                RestoreUnitVisuals(actor);
                RestoreUnitControl();
                PlaceExitedUnit(actor, vehicle);
            }
            else
            {
                RestoreUnitVisuals(actor);
                RestoreUnitControl();
            }

            VehicleOccupancy.Unseat(actor);
            DirectControlRegistry.Resume(this);
            RestoreCamera(actor);

            if (vehicle != null) vehicle.ReleaseDriver();
            _driver = null;
            _vehicle = null;
            _seatedController = null;
            _seatedAgent = null;
            ClearSeatLists();

            if (vehicle == null) return;

            EnsureOwnedListContains(vehicle);
            MarkIndexDirty();
            PublishExited(actor, vehicle);
        }

        /// <summary>State left Playing or the service is being destroyed: never leave a unit seated or suspended.</summary>
        private void ForceExitAll()
        {
            if (_driver != null) ExitVehicle(true);

            DirectControlRegistry.Resume(this);
        }

        private void ClearSeatState()
        {
            _driver = null;
            _vehicle = null;
            _seatedController = null;
            _seatedAgent = null;
            ClearSeatLists();
            DirectControlRegistry.Resume(this);
        }

        private void PrepareUnitVisuals(Unit actor)
        {
            _unitColliders.Clear();
            _unitColliderEnabled.Clear();
            actor.GetComponentsInChildren(true, _unitColliders);
            for (var i = 0; i < _unitColliders.Count; i++)
            {
                var collider = _unitColliders[i];
                _unitColliderEnabled.Add(collider != null && collider.enabled);
                if (collider != null) collider.enabled = false;
            }

            _unitRenderers.Clear();
            _unitRendererEnabled.Clear();
            actor.GetComponentsInChildren(true, _unitRenderers);
            for (var i = 0; i < _unitRenderers.Count; i++)
            {
                var renderer = _unitRenderers[i];
                _unitRendererEnabled.Add(renderer != null && renderer.enabled);
                if (renderer != null) renderer.enabled = false;
            }

            var health = actor.Health;
            _previousInvulnerable = health != null && health.IsInvulnerable;
            if (health != null) health.IsInvulnerable = true;
        }

        private void RestoreUnitVisuals(Unit actor)
        {
            for (var i = 0; i < _unitColliders.Count; i++)
            {
                var collider = _unitColliders[i];
                if (collider == null || i >= _unitColliderEnabled.Count) continue;
                collider.enabled = _unitColliderEnabled[i];
            }

            for (var i = 0; i < _unitRenderers.Count; i++)
            {
                var renderer = _unitRenderers[i];
                if (renderer == null || i >= _unitRendererEnabled.Count) continue;
                renderer.enabled = _unitRendererEnabled[i];
            }

            var health = actor != null ? actor.Health : null;
            if (health != null) health.IsInvulnerable = _previousInvulnerable;
        }

        private void RestoreUnitControl()
        {
            if (_seatedController != null) _seatedController.enabled = true;

            if (_seatedAgent != null) _seatedAgent.enabled = true;
        }

        private void PlaceExitedUnit(Unit actor, DrivableVehicle vehicle)
        {
            var footprint = vehicle.Footprint;
            var carPosition = vehicle.transform.position;
            Span<float> points = stackalloc float[VehicleExitPlanner.CandidateCount * 2];
            var count = VehicleExitPlanner.Plan(
                carPosition.x,
                carPosition.z,
                vehicle.State.Yaw,
                in footprint,
                VehicleExitPlanner.DefaultClearance,
                points);

            for (var i = 0; i < count; i++)
            {
                var x = points[i * 2];
                var z = points[(i * 2) + 1];
                var y = CityTerrainFootprintFlattener.SampleGroundHeight(new Vector2(x, z), null, carPosition.y);
                if (UnitNavUtils.PlaceUnitOnNavMesh(actor.gameObject, new Vector3(x, y, z), 4f, false)) return;
            }

            UnitNavUtils.PlaceUnitOnNavMesh(actor.gameObject, carPosition, 4f, true);
        }

        private void RestoreCamera(Unit actor)
        {
            if (_cameraAnchor != null) _cameraAnchor.SetVehicle(null);
            if (_camera == null) return;

            _camera.PopProfile(this);
            if (actor != null) _camera.SetTarget(actor.transform);
        }

        private void ClearSeatLists()
        {
            _unitColliders.Clear();
            _unitColliderEnabled.Clear();
            _unitRenderers.Clear();
            _unitRendererEnabled.Clear();
        }

        private static DrivableVehicle EnsureDrivableVehicle(Transform car)
        {
            var existing = car.GetComponent<DrivableVehicle>();
            if (existing != null)
            {
                // Covers a component added by an earlier route in this session: the box may still be enabled.
                existing.DisableParkedBlocker();
                return existing;
            }

            var created = car.gameObject.AddComponent<DrivableVehicle>();

            // AddComponent runs Awake synchronously, but no grounding sample runs until Seat, and this is the
            // one place a DrivableVehicle is created, so the box is already gone by that first sample.
            created.DisableParkedBlocker();
            if (_loggedVehicleComponent) return created;

            _loggedVehicleComponent = true;
            Debug.Log("[Vehicles] DrivableVehicle added to '" + car.name + "' (idempotent, once per session).", created);
            return created;
        }

        private static void PublishEntered(Unit actor, DrivableVehicle vehicle, VehicleEntryKind kind)
        {
            CoreEventBus.PublishGlobal(new VehicleEnteredEvent
            {
                Driver = actor,
                Vehicle = vehicle.gameObject,
                VehicleKey = vehicle.gameObject.GetInstanceID(),
                EntryKind = kind,
                Position = vehicle.transform.position,
                PreviousOccupant = null,
                IsPoliceVehicle = VehicleModelResolver.IsPolice(vehicle.ModelName)
            });
        }

        private static void PublishExited(Unit actor, DrivableVehicle vehicle)
        {
            CoreEventBus.PublishGlobal(new VehicleExitedEvent
            {
                Driver = actor,
                Vehicle = vehicle.gameObject,
                VehicleKey = vehicle.gameObject.GetInstanceID(),
                Position = vehicle.transform.position
            });
        }
    }
}
