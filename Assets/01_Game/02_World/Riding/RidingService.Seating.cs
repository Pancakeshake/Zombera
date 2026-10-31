// Scope: taking the saddle, the exit placement, the mount blend and every forced-eject path.
using System;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Characters.Riding;
using Zombera.Core;
using Zombera.Riding;
using Zombera.World.Roads;

namespace Zombera.World.Riding
{
    public sealed partial class RidingService
    {
        private const int ExitOverlapCapacity = 12;
        private const float ExitClearanceRadius = 0.45f;
        private const float ExitProbeHeight = 0.6f;
        private const float FallbackHipsHeight = 0.95f;

        private readonly Collider[] _exitOverlaps = new Collider[ExitOverlapCapacity];
        private float _appliedHipsHeight = float.NaN;

        /// <summary>
        ///     Seats <paramref name="actor" /> on <paramref name="horse" />: stops the controller and agent, parents
        ///     the unit to the saddle, registers occupancy, suspends direct control and pushes the camera profile.
        ///     Unlike the car, renderers and colliders stay enabled and the rider stays damageable.
        /// </summary>
        private bool Enter(Unit actor, RideableHorse horse)
        {
            if (actor == null || horse == null || _rider != null) return false;
            if (horse.IsDead || !horse.IsAvailable) return false;
            if (!ReferenceEquals(actor, DirectControlRegistry.Current)) return false;
            if (MountOccupancy.IsRiding(actor)) return false;
            if (horse.Saddle == null) return false;

            var effects = RidingSkillEffects.ForLevel(RidingLevel.For(actor));
            _rider = actor;
            _horse = horse;
            _seatedController = actor.Controller;
            _seatedAgent = actor.GetComponent<NavMeshAgent>();

            ForceRiderUpright(actor);

            if (_seatedController != null)
            {
                _seatedController.Stop();
                _seatedController.enabled = false;
            }

            if (_seatedAgent != null) _seatedAgent.enabled = false;

            horse.Seat(actor, in effects);
            ParentRider(actor, horse, in effects);
            MountOccupancy.Seat(actor, horse.gameObject);
            DirectControlRegistry.Suspend(this);

            ResolveCamera();
            if (_camera != null)
            {
                _camera.PushProfile(this, CameraDistance, CameraSmoothSpeed, CameraFocusSmoothTime);
                _camera.SetTarget(_cameraAnchor != null ? _cameraAnchor.transform : horse.transform);
            }

            if (_cameraAnchor != null) _cameraAnchor.SetHorse(horse);
            if (actor.Health != null) actor.Health.Died += OnDriverDied;

            SetAnimatorIdle(actor);
            AttachPoseRig(actor, horse);
            PublishMounted(actor, horse);
            return true;
        }

        /// <summary>Leaves the saddle; a non-forced exit is refused at or above 3 m/s (the E press is still consumed).</summary>
        private bool Exit(bool forced, bool allowPlacement)
        {
            var actor = _rider;
            var horse = _horse;
            if (actor == null)
            {
                ClearSeatState();
                return false;
            }

            if (!forced && horse != null && horse.Speed >= ExitSpeedLimit) return false;

            if (actor.Health != null) actor.Health.Died -= OnDriverDied;
            RemovePoseRig();
            _mounting = false;

            actor.transform.SetParent(null, true);
            if (_seatedController != null) _seatedController.enabled = true;
            if (_seatedAgent != null) _seatedAgent.enabled = true;

            if (allowPlacement && horse != null) PlaceExitedUnit(actor, horse);

            MountOccupancy.Unseat(actor);
            DirectControlRegistry.Resume(this);
            RestoreCamera(actor);
            if (horse != null) horse.Release();

            var mountedHorse = horse;
            ClearSeatState();
            PublishDismounted(actor, mountedHorse);
            return true;
        }

        /// <summary>State left Playing, the host is disabled or it is being destroyed: never leave a rider seated.</summary>
        private void ForceExitAll(bool allowPlacement)
        {
            if (_rider != null)
            {
                Exit(true, allowPlacement);
                return;
            }

            DirectControlRegistry.Resume(this);
        }

        private void ClearSeatState()
        {
            ResetLanceState();
            _rider = null;
            _horse = null;
            _poseRig = null;
            _seatedController = null;
            _seatedAgent = null;
            _mounting = false;
            DirectControlRegistry.Resume(this);
        }

        private void ParentRider(Unit actor, RideableHorse horse, in RidingSkillEffects effects)
        {
            var mount = actor.transform;
            mount.SetParent(horse.Saddle, true);
            _mountFromLocalPosition = mount.localPosition;
            _mountFromLocalRotation = mount.localRotation;
            _mountElapsed = 0f;
            _mountSeconds = Mathf.Max(0.05f, effects.MountSeconds);
            _appliedHipsHeight = float.NaN;
            _mounting = true;
        }

        private void TickMount(float deltaSeconds)
        {
            var rider = _rider;
            var horse = _horse;
            if (rider == null || horse == null)
            {
                _mounting = false;
                return;
            }

            var hipsHeight = ResolveHipsHeight();
            var seat = SeatLocalPosition(horse.RiderSeatOffset, hipsHeight);

            if (!_mounting)
            {
                if (float.IsNaN(_appliedHipsHeight) || Mathf.Approximately(hipsHeight, _appliedHipsHeight)) return;

                // The rig resolved after the blend ended: move the rider once so the measured hips sit on the saddle.
                rider.transform.localPosition = seat;
                _appliedHipsHeight = hipsHeight;
                return;
            }

            _mountElapsed += deltaSeconds;
            var t = _mountSeconds > 0f ? Mathf.Clamp01(_mountElapsed / _mountSeconds) : 1f;
            var eased = t * t * (3f - 2f * t);
            rider.transform.localPosition = Vector3.Lerp(_mountFromLocalPosition, seat, eased);
            rider.transform.localRotation = Quaternion.Slerp(_mountFromLocalRotation, Quaternion.identity, eased);
            if (t < 1f) return;

            _mounting = false;
            _appliedHipsHeight = hipsHeight;
        }

        private float ResolveHipsHeight()
        {
            var rig = _poseRig;
            return rig != null && rig.HasHipsHeight ? rig.HipsHeight : FallbackHipsHeight;
        }

        private static Vector3 SeatLocalPosition(Vector3 offset, float hipsHeight)
        {
            return new Vector3(offset.x, -hipsHeight + offset.y, offset.z);
        }

        /// <summary>Forces the seated rider out of a crouch/crawl before the controller is disabled.</summary>
        private void ForceRiderUpright(Unit actor)
        {
            var stats = actor.Stats;
            var speedMultiplier = stats != null ? stats.SetPostureState(PostureState.Upright) : 1f;

            if (_seatedController != null)
            {
                _seatedController.SetPostureSpeedMultiplier(speedMultiplier);
                _seatedController.SetSprintActive(false);
            }

            var animation = actor.GetComponentInChildren<PlayerAnimationController>(true);
            if (animation != null) animation.ApplyPostureState(PostureState.Upright);
        }

        private void SetAnimatorIdle(Unit actor)
        {
            var animator = actor.GetComponentInChildren<Animator>();
            if (animator == null) return;

            animator.SetFloat(_speedHash, 0f);
        }

        private void AttachPoseRig(Unit actor, RideableHorse horse)
        {
            _poseRig = actor.GetComponent<SaddlePoseRig>();
            if (_poseRig == null) _poseRig = actor.gameObject.AddComponent<SaddlePoseRig>();
            _poseRig.Initialize(horse);
        }

        private void RemovePoseRig()
        {
            if (_poseRig == null) return;

            _poseRig.enabled = false;
            Destroy(_poseRig);
            _poseRig = null;
        }

        private void PlaceExitedUnit(Unit actor, RideableHorse horse)
        {
            var horsePosition = horse.transform.position;
            Span<float> points = stackalloc float[MountExitPlanner.CandidateCount * 2];
            var count = MountExitPlanner.Plan(
                horsePosition.x,
                horsePosition.z,
                horse.State.YawDegrees,
                horse.HalfWidth,
                horse.HalfLength,
                MountExitPlanner.DefaultClearance,
                points);

            for (var i = 0; i < count; i++)
            {
                var x = points[i * 2];
                var z = points[(i * 2) + 1];
                var y = CityTerrainFootprintFlattener.SampleGroundHeight(new Vector2(x, z), null, horsePosition.y);
                var point = new Vector3(x, y, z);
                if (!IsExitPointClear(point, horse, actor)) continue;
                if (UnitNavUtils.PlaceUnitOnNavMesh(actor.gameObject, point, 4f, false)) return;
            }

            UnitNavUtils.PlaceUnitOnNavMesh(actor.gameObject, horsePosition, 4f, true);
        }

        /// <summary>A candidate is refused when any collider there is neither the horse's nor the rider's own.</summary>
        private bool IsExitPointClear(Vector3 point, RideableHorse horse, Unit actor)
        {
            var probe = point + (Vector3.up * ExitProbeHeight);
            var count = Physics.OverlapSphereNonAlloc(
                probe,
                ExitClearanceRadius,
                _exitOverlaps,
                ~0,
                QueryTriggerInteraction.Ignore);

            for (var i = 0; i < count; i++)
            {
                var collider = _exitOverlaps[i];
                if (collider == null) continue;
                if (collider.transform == horse.transform || collider.transform.IsChildOf(horse.transform)) continue;
                if (collider.GetComponentInParent<Unit>() == actor) continue;

                return false;
            }

            return true;
        }

        private void RestoreCamera(Unit actor)
        {
            if (_cameraAnchor != null) _cameraAnchor.SetHorse(null);
            if (_camera == null) return;

            _camera.PopProfile(this);
            if (actor != null) _camera.SetTarget(actor.transform);
        }

        private static void PublishMounted(Unit actor, RideableHorse horse)
        {
            CoreEventBus.PublishGlobal(new HorseMountedEvent
            {
                Rider = actor,
                Horse = horse.gameObject,
                HorseKey = horse.gameObject.GetInstanceID(),
                Position = horse.transform.position
            });
        }

        private static void PublishDismounted(Unit actor, RideableHorse horse)
        {
            if (horse == null) return;

            CoreEventBus.PublishGlobal(new HorseDismountedEvent
            {
                Rider = actor,
                Horse = horse.gameObject,
                HorseKey = horse.gameObject.GetInstanceID(),
                Position = horse.transform.position
            });
        }
    }
}
