// Scope: street-civilian run-overs and the allocation-free fling/return loop for detached bodies.
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.Vehicles;
using Zombera.Core;
using Zombera.Driving;
using Zombera.World.Crowd;

namespace Zombera.World.Vehicles
{
    public sealed partial class DrivableVehicle
    {
        private const int FlingCapacity = 8;
        private const float CivilianFlingSeconds = 0.6f;
        private const float FlingDragPerSecond = 3f;
        private const float ToppleDegrees = 85f;

        private readonly CivilianFling[] _flings = new CivilianFling[FlingCapacity];

        /// <summary>
        ///     Scans the active crowd behind a coarse centre-distance gate, then the same padded-footprint test
        ///     used for units. Iterates backwards because removing a civilian shifts the snapshot list.
        /// </summary>
        private void TickCivilianRunOver(float impactSpeed)
        {
            if (impactSpeed < _drivingTuning.VictimMinSpeed) return;

            var crowd = CivilianCrowdSystem.Active;
            if (crowd == null) return;

            var driver = _driver;
            if (driver == null) return;

            var centre = transform.position;
            var padding = _drivingTuning.VictimFootprintPadding;
            var radius = Mathf.Sqrt(
                (_footprint.HalfWidth * _footprint.HalfWidth) + (_footprint.HalfLength * _footprint.HalfLength)) + padding;
            var radiusSquared = radius * radius;
            var now = Time.time;

            for (var i = crowd.ActiveCivilianCount - 1; i >= 0; i--)
            {
                if (!crowd.TryGetActiveCivilian(i, out var civilian)) continue;

                var body = civilian.Transform;
                if (body == null) continue;

                var position = body.position;
                var deltaX = position.x - centre.x;
                var deltaZ = position.z - centre.z;
                if ((deltaX * deltaX) + (deltaZ * deltaZ) > radiusSquared) continue;
                if (!VehicleFootprintQuery.Contains(
                        position.x,
                        position.z,
                        centre.x,
                        centre.z,
                        _state.Yaw,
                        _footprint.HalfWidth,
                        _footprint.HalfLength,
                        padding))
                {
                    continue;
                }

                var key = body.GetInstanceID();
                if (_victimCooldown.IsCooling(key, now)) continue;

                _victimCooldown.Mark(key, now, _drivingTuning.VictimRehitSeconds);
                ResolveCivilianVictim(crowd, in civilian, driver, impactSpeed, position);
            }
        }

        private void ResolveCivilianVictim(
            CivilianCrowdSystem crowd,
            in CivilianSnapshot civilian,
            Unit driver,
            float impactSpeed,
            Vector3 position)
        {
            var victimName = civilian.Transform != null ? civilian.Transform.name : "civilian";
            var outcome = CrashRules.ResolveVictim(impactSpeed, in _effects, _drivingTuning);
            if (outcome.Knockdown || outcome.Killed)
            {
                if (crowd.TryRemoveCivilian(civilian.Id, out var body)) StartCivilianFling(body, crowd, impactSpeed);
            }

            _state.ForwardSpeed *= outcome.SpeedRetention;
            ApplyDamage(outcome.CarDamage);

            CivilianHitCount++;
            LastVictimName = victimName;
            _lastImpactSpeed = impactSpeed;
            LastKilled = outcome.Killed;
            PublishVehicleHit(driver, null, position, impactSpeed, outcome.Killed, true, civilian.Id);
        }

        private void StartCivilianFling(GameObject body, CivilianCrowdSystem crowd, float impactSpeed)
        {
            if (body == null) return;

            var slot = FindFreeFlingSlot();
            if (slot < 0)
            {
                crowd.ReturnDetached(body);
                return;
            }

            var velocityX = _state.VelocityX;
            var velocityZ = _state.VelocityZ;
            var magnitude = Mathf.Sqrt((velocityX * velocityX) + (velocityZ * velocityZ));
            var direction = magnitude > 0.0001f
                ? new Vector3(velocityX / magnitude, 0f, velocityZ / magnitude)
                : Vector3.zero;
            var toppleAxis = Vector3.Cross(Vector3.up, direction);
            if (toppleAxis.sqrMagnitude < 0.0001f) toppleAxis = Vector3.right;

            var transform = body.transform;
            _flings[slot] = new CivilianFling
            {
                Body = body,
                Crowd = crowd,
                Velocity = direction * impactSpeed,
                StartRotation = transform.rotation,
                ToppleAxis = toppleAxis.normalized,
                ReturnAt = Time.time + _drivingTuning.CivilianBodySeconds,
                Active = true
            };
        }

        /// <summary>Ticks every active fling; a finished body waits where it fell, then returns to the pool.</summary>
        private void TickCivilianFlings(float dt)
        {
            var now = Time.time;
            for (var i = 0; i < FlingCapacity; i++)
            {
                ref var fling = ref _flings[i];
                if (!fling.Active) continue;

                if (fling.Body == null)
                {
                    fling.Active = false;
                    continue;
                }

                if (now >= fling.ReturnAt)
                {
                    if (fling.Crowd != null) fling.Crowd.ReturnDetached(fling.Body);
                    fling.Active = false;
                    fling.Body = null;
                    fling.Crowd = null;
                    continue;
                }

                if (fling.Age >= CivilianFlingSeconds) continue;

                var step = Mathf.Min(dt, CivilianFlingSeconds - fling.Age);
                fling.Age += step;
                var bodyTransform = fling.Body.transform;
                bodyTransform.position += fling.Velocity * step;
                fling.Velocity *= Mathf.Exp(-FlingDragPerSecond * step);

                var progress = Mathf.Clamp01(fling.Age / CivilianFlingSeconds);
                // The topple axis is world-space, so it must compose on the left of the start rotation.
                bodyTransform.rotation = Quaternion.AngleAxis(ToppleDegrees * progress, fling.ToppleAxis) *
                                         fling.StartRotation;
            }
        }

        private int FindFreeFlingSlot()
        {
            for (var i = 0; i < FlingCapacity; i++)
            {
                if (!_flings[i].Active) return i;
            }

            return -1;
        }

        private struct CivilianFling
        {
            public GameObject Body;
            public CivilianCrowdSystem Crowd;
            public Vector3 Velocity;
            public Vector3 ToppleAxis;
            public Quaternion StartRotation;
            public float Age;
            public float ReturnAt;
            public bool Active;
        }
    }
}
