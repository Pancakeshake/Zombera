// Scope: step-displacement BoxCast against static world geometry plus leading-corner NavMesh wall detection.
using UnityEngine;
using UnityEngine.AI;
using Zombera.Audio;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Driving;

namespace Zombera.World.Vehicles
{
    public sealed partial class DrivableVehicle
    {
        private const int CollisionHitCapacity = 8;
        private const float CollisionInset = 0.05f;
        private const float CollisionLift = 0.35f;
        private const float CollisionStopOffset = 0.02f;
        private const float MinimumDirectionalNormal = 0.3f;
        private const float MinimumHalfExtent = 0.05f;
        private const float MinimumHalfHeight = 0.1f;
        private const float MinimumStepDistance = 0.0001f;
        private const float NavMeshSampleRadius = 2f;
        private const float CornerSampleRadius = 0.3f;

        private readonly RaycastHit[] _collisionHits = new RaycastHit[CollisionHitCapacity];

        /// <summary>
        ///     Resolves the displacement the kinematic step just produced. A physics hit wins; otherwise the
        ///     leading corners are cast through the NavMesh so a building footprint with no collider still stops us.
        /// </summary>
        private void ResolveCollisions()
        {
            var dx = _state.X - _preStepState.X;
            var dz = _state.Z - _preStepState.Z;
            var distance = Mathf.Sqrt((dx * dx) + (dz * dz));
            if (distance < MinimumStepDistance) return;

            if (TryPhysicsHit(dx, dz, distance)) return;
            if (!_useNavMeshWalls) return;

            TryNavMeshWall(dx, dz, distance);
        }

        private bool TryPhysicsHit(float dx, float dz, float distance)
        {
            var halfHeight = Mathf.Max(MinimumHalfHeight, (_footprint.Height * 0.5f) - CollisionInset);
            var halfExtents = new Vector3(
                Mathf.Max(MinimumHalfExtent, _footprint.HalfWidth - CollisionInset),
                halfHeight,
                Mathf.Max(MinimumHalfExtent, _footprint.HalfLength - CollisionInset));

            var baseY = _grounding.Initialized ? _grounding.Y : transform.position.y;
            var origin = new Vector3(_preStepState.X, baseY + CollisionLift + halfHeight, _preStepState.Z);
            var direction = new Vector3(dx, 0f, dz) * (1f / distance);
            var orientation = Quaternion.Euler(0f, _state.Yaw * DegreesPerRadian, 0f);
            var count = Physics.BoxCastNonAlloc(
                origin,
                halfExtents,
                direction,
                _collisionHits,
                orientation,
                distance,
                ~0,
                QueryTriggerInteraction.Ignore);

            if (!TryFindNearestHit(count, out var nearest)) return false;

            var stop = Mathf.Max(0f, nearest.distance - CollisionStopOffset);
            _state.X = _preStepState.X + (direction.x * stop);
            _state.Z = _preStepState.Z + (direction.z * stop);
            ApplyImpact(nearest.normal);
            return true;
        }

        private bool TryFindNearestHit(int count, out RaycastHit nearest)
        {
            nearest = default;
            var bestDistance = float.PositiveInfinity;
            var found = false;
            for (var i = 0; i < count; i++)
            {
                var hit = _collisionHits[i];
                // An initial overlap reports distance 0 with no usable normal; the step must not be pinned by it.
                if (hit.distance <= 0f) continue;
                if (!IsStaticWorldHit(in hit)) continue;
                if (hit.distance >= bestDistance) continue;

                bestDistance = hit.distance;
                nearest = hit;
                found = true;
            }

            return found;
        }

        private bool IsStaticWorldHit(in RaycastHit hit)
        {
            var collider = hit.collider;
            if (collider == null) return false;
            if (collider is TerrainCollider) return false;
            if (collider.transform.IsChildOf(transform)) return false;

            return collider.GetComponentInParent<Unit>() == null;
        }

        private void TryNavMeshWall(float dx, float dz, float distance)
        {
            var baseY = _grounding.Initialized ? _grounding.Y : transform.position.y;
            var origin = new Vector3(_preStepState.X, baseY, _preStepState.Z);
            if (!NavMesh.SamplePosition(origin, out _, NavMeshSampleRadius, NavMesh.AllAreas)) return;

            var sin = Mathf.Sin(_preStepState.Yaw);
            var cos = Mathf.Cos(_preStepState.Yaw);
            var frontX = sin * _footprint.HalfLength;
            var frontZ = cos * _footprint.HalfLength;
            var sideX = cos * _footprint.HalfWidth;
            var sideZ = -sin * _footprint.HalfWidth;
            var inverse = 1f / distance;
            var stepX = dx * inverse;
            var stepZ = dz * inverse;

            // A reversing car leads with its rear corners.
            var leadSign = (stepX * sin) + (stepZ * cos) < 0f ? -1f : 1f;
            var leadX = frontX * leadSign;
            var leadZ = frontZ * leadSign;

            var found = false;
            var bestDistance = float.PositiveInfinity;
            var normal = Vector3.zero;
            ConsiderNavMeshCorner(origin, new NavMeshCorner(leadX + sideX, leadZ + sideZ), stepX, stepZ, distance,
                ref bestDistance, ref normal, ref found);
            ConsiderNavMeshCorner(origin, new NavMeshCorner(leadX - sideX, leadZ - sideZ), stepX, stepZ, distance,
                ref bestDistance, ref normal, ref found);
            if (!found) return;

            var stop = Mathf.Max(0f, bestDistance - CollisionStopOffset);
            _state.X = _preStepState.X + (stepX * stop);
            _state.Z = _preStepState.Z + (stepZ * stop);
            ApplyImpact(normal);
        }

        private static void ConsiderNavMeshCorner(
            Vector3 origin,
            in NavMeshCorner corner,
            float stepX,
            float stepZ,
            float distance,
            ref float bestDistance,
            ref Vector3 normal,
            ref bool found)
        {
            var probe = new Vector3(origin.x + corner.OffsetX, origin.y, origin.z + corner.OffsetZ);
            // An off-mesh start makes NavMesh.Raycast report a hit at the start (distance 0), pinning the car.
            if (!NavMesh.SamplePosition(probe, out var start, CornerSampleRadius, NavMesh.AllAreas)) return;

            var from = start.position;
            var to = new Vector3(from.x + (stepX * distance), from.y, from.z + (stepZ * distance));
            if (!NavMesh.Raycast(from, to, out var hit, NavMesh.AllAreas)) return;

            var normalX = hit.normal.x;
            var normalZ = hit.normal.z;
            if ((normalX * normalX) + (normalZ * normalZ) < MinimumDirectionalNormal * MinimumDirectionalNormal)
                return;
            if (hit.distance >= bestDistance) return;

            bestDistance = hit.distance;
            normal = hit.normal;
            found = true;
        }

        private void ApplyImpact(Vector3 normal)
        {
            var normalX = normal.x;
            var normalZ = normal.z;
            if ((normalX * normalX) + (normalZ * normalZ) < MinimumDirectionalNormal * MinimumDirectionalNormal)
                return;

            var impactSpeed = VehicleKinematics.ApplyImpact(
                ref _state,
                normalX,
                normalZ,
                _drivingTuning.ImpactRestitution);
            if (impactSpeed <= 0f) return;

            _lastImpactSpeed = impactSpeed;
            _xpMeter?.NotifyCrash();

            var outcome = CrashRules.Resolve(impactSpeed, in _effects, _drivingTuning);
            var carDamage = CarArmourRules.Reduce(outcome.CarDamage, _armourLevel, _drivingTuning);
            _state.Health = Mathf.Max(0f, _state.Health - carDamage);
            if (outcome.DriverDamage > 0f) ApplyDriverImpactDamage(outcome.DriverDamage);
            if (outcome.NoiseRadius <= 0f) return;
            if (!_crashGate.TryFire(Time.time)) return;

            SfxVehicleOneShots.PlayCrash(transform.position, Mathf.Clamp01(impactSpeed / 20f));
            PublishCrashNoise();
        }

        /// <summary>
        ///     Seat invulnerability protects the driver from zombies, not from their own crash. It is dropped
        ///     for this one damage call, then restored only while the driver is still seated: a fatal crash
        ///     runs ExitVehicle inside the call and that path already restores the captured prior value.
        /// </summary>
        private void ApplyDriverImpactDamage(float amount)
        {
            var driver = _driver;
            if (driver == null || driver.Health == null) return;

            var health = driver.Health;
            health.IsInvulnerable = false;
            // The 4-arg overload resolves source stats and dereferences the GameObject, so a null source
            // would throw. The explicit-stats overload is the same mitigation path with a null attacker.
            DamageSystem.ApplyDamage(health, amount, (UnitStats)null, DamageType.Generic, null);
            if (!ReferenceEquals(_driver, driver) || health.IsDead) return;

            health.IsInvulnerable = true;
        }

        /// <summary>Planar offset of one footprint corner from the car's origin.</summary>
        private readonly struct NavMeshCorner
        {
            public NavMeshCorner(float offsetX, float offsetZ)
            {
                OffsetX = offsetX;
                OffsetZ = offsetZ;
            }

            public readonly float OffsetX;
            public readonly float OffsetZ;
        }
    }
}
