// Hitscan shot resolution for firearms: plan the pellet cone with the same pure model the offline
// curve grid uses, cast every pellet, aggregate per victim and apply ONE damage call per victim.
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat.Firearms;
using Zombera.Core;
using Zombera.Data;
using Zombera.Gameplay;
using Zombera.Inventory;

namespace Zombera.Combat
{
    public sealed partial class WeaponSystem
    {
        private const float MinTargetRadius = 0.05f;
        private const int MaxPelletBuffer = FirearmShotPlanner.MaxPellets;

        private readonly RaycastHit[] _shotHits = new RaycastHit[16];
        private readonly PlanEdgeHit[] _shotPlanHits = new PlanEdgeHit[16];
        private readonly Float3[] _pelletDirections = new Float3[MaxPelletBuffer];
        private readonly GameObject[] _victimObjects = new GameObject[ShotVictimAggregator.Capacity];
        private readonly IDamageable[] _victimDamageables = new IDamageable[ShotVictimAggregator.Capacity];
        private readonly bool[] _victimWasAlive = new bool[ShotVictimAggregator.Capacity];
        private readonly Vector3[] _victimPoints = new Vector3[ShotVictimAggregator.Capacity];
        private readonly Vector3[] _victimNormals = new Vector3[ShotVictimAggregator.Capacity];

        private void FireShot(WeaponData data, Vector3 aimPoint)
        {
            var profile = FirearmAccuracyPresets.For(data.FirearmClass);
            if (profile == null || _firearmRandom == null)
            {
                return;
            }

            ResolveMuzzlePose(out var muzzle, out var muzzleDirection);
            var axis = aimPoint - muzzle;
            if (axis.sqrMagnitude < 0.0001f)
            {
                axis = muzzleDirection;
            }

            axis.Normalize();
            var range = data.FalloffMaxRange > 0f ? data.FalloffMaxRange : data.effectiveRange;
            range = Mathf.Max(1f, range);

            if (TryFireExplosive(data, muzzle, axis, range)) return;

            ResolveAimTargetForShot(muzzle, axis, range, out var hasTarget, out var targetDistance,
                out var targetRadius, out var targetHeight, out var aimedTarget);
            if (aimedTarget != null)
            {
                RememberAimTarget(aimedTarget);
            }
            var inputs = BuildPlannerInputs(data, profile, hasTarget, targetDistance, targetRadius, targetHeight);
            inputs.Profile = ResolveMountedProfile(inputs.Profile, ResolveMountSpreadMultiplier());
            var pellets = FirearmShotPlanner.Plan(inputs, _firearmRandom, _pelletDirections, out _);
            if (pellets <= 0)
            {
                return;
            }

            _victimAggregator.Reset();
            var hasWorldHit = false;
            var worldHits = 0;
            var worldDistance = float.PositiveInfinity;
            var worldPoint = Vector3.zero;
            var worldNormal = Vector3.up;
            var tracerEnd = muzzle + (axis * range);
            var damagePerPellet = ResolveRangedScaledDamage(data.baseDamage);

            for (var i = 0; i < pellets; i++)
            {
                var direction = ToVector3(ShotGeometry.RotateOntoAxis(
                    new ConeDirection(_pelletDirections[i].X, _pelletDirections[i].Y, _pelletDirections[i].Z),
                    new Float3(axis.x, axis.y, axis.z)));
                var didHit = ResolvePelletHit(muzzle, direction, range, out var hitDistance, out var victim,
                    out var victimRoot, out var hitPoint, out var hitNormal);
                var end = didHit ? hitPoint : muzzle + (direction * range);
                if (i == 0)
                {
                    tracerEnd = end;
                }

                if (victim == null)
                {
                    if (!didHit)
                    {
                        continue;
                    }

                    hasWorldHit = true;
                    worldHits++;
                    if (hitDistance < worldDistance)
                    {
                        worldDistance = hitDistance;
                        worldPoint = hitPoint;
                        worldNormal = hitNormal;
                    }

                    continue;
                }

                var falloff = ResolveFalloff(data, hitDistance);
                var victimId = victimRoot.GetInstanceID();
                var before = _victimAggregator.Count;
                if (!_victimAggregator.AddHit(victimId, damagePerPellet * falloff, 1))
                {
                    continue;
                }

                RememberAimTarget(victimRoot);
                if (_victimAggregator.Count > before && before < ShotVictimAggregator.Capacity)
                {
                    _victimObjects[before] = victimRoot;
                    _victimDamageables[before] = victim;
                    _victimWasAlive[before] = !victim.IsDead;
                    _victimPoints[before] = hitPoint;
                    _victimNormals[before] = hitNormal;
                }
            }

            PublishFired(data, muzzle, axis, pellets);
            if (hasWorldHit)
            {
                PublishWorldHit(data, worldPoint, worldNormal, worldHits);
            }

            PlayShotVfx(data, muzzle, axis, tracerEnd, hasWorldHit, worldPoint, worldNormal);
            ApplyVictimDamage(data);
            ApplyBloom(data);
            PublishGunshotNoise(data, muzzle);
        }

        private FirearmShotPlannerInputs BuildPlannerInputs(
            WeaponData data,
            FirearmAccuracyProfile profile,
            bool hasTarget,
            float targetDistance,
            float targetRadius,
            float targetHeight)
        {
            var stats = OwnerStats;
            var controller = OwnerUnit != null ? OwnerUnit.Controller : null;
            var velocity = controller != null ? controller.WorldVelocity : Vector3.zero;
            var moveSpeed = controller != null ? Mathf.Max(0.1f, controller.MoveSpeed) : 1f;

            return new FirearmShotPlannerInputs
            {
                Profile = profile,
                Tuning = firearmAccuracyTuning,
                Skill01 = stats != null ? SkillProgressionCurve.Eased(GunEffectiveLevel(stats, data)) : 0f,
                Perception01 = stats != null ? Mathf.Clamp01(stats.GetPerceptionAimBonus()) : 0f,
                BaseSpreadDegrees = data.spreadAngle,
                MoveSpeedRatio = Mathf.Clamp01(velocity.magnitude / moveSpeed),
                StaminaRatio = stats != null ? stats.StaminaRatio : 1f,
                BloomDegrees = _firearm != null ? _firearm.Bloom.Degrees : 0f,
                IsSprinting = controller != null && controller.IsSprinting,
                IsAiming = IsAiming,
                HasTarget = hasTarget,
                Stance = ResolveStance(stats),
                TargetDistance = targetDistance,
                TargetRadius = targetRadius,
                TargetHeight = targetHeight,
                PelletCount = Mathf.Clamp(data.PelletCount, 1, MaxPelletBuffer)
            };
        }

        private static FirearmStance ResolveStance(UnitStats stats)
        {
            if (stats == null)
            {
                return FirearmStance.Upright;
            }

            switch (stats.CurrentPosture)
            {
                case PostureState.Crouching:
                    return FirearmStance.Crouching;
                case PostureState.Crawling:
                    return FirearmStance.Crawling;
                default:
                    return FirearmStance.Upright;
            }
        }

        private void ResolveAimTargetForShot(
            Vector3 muzzle,
            Vector3 axis,
            float range,
            out bool hasTarget,
            out float distance,
            out float radius,
            out float height,
            out GameObject aimedTarget)
        {
            hasTarget = false;
            distance = 1f;
            radius = 0.25f;
            height = 1.75f;
            aimedTarget = null;

            // HEAD's single Raycast first: its nearest hit is the answer for every ordinary shot, the shooter
            // return included, and a miss is a miss. RaycastNonAlloc can drop the true nearest when its 16 slots
            // fill, so the unsorted list is read only when this hit is a blocker - the one case where the answer
            // may be the wall behind it.
            if (!Physics.Raycast(muzzle, axis, out var hit, range, Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore))
            {
                return;
            }

            if (IsShooterCollider(hit.collider))
            {
                return;
            }

            if (!PlanEdgeBlockerRules.AimRaycastIsConclusive(PlanEdgeHitResolver.IsBlocker(hit.collider)))
            {
                var count = Physics.RaycastNonAlloc(muzzle, axis, _shotHits, range,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                var kept = CompactShooterHits(count);
                var selected = PlanEdgeHitResolver.Select(_shotHits, kept, _shotPlanHits, range);
                if (selected < 0)
                {
                    return;
                }

                hit = _shotHits[selected];
            }

            var victim = hit.collider.GetComponentInParent<IDamageable>();
            if (victim == null)
            {
                return;
            }

            var bounds = hit.collider.bounds;
            hasTarget = true;
            distance = Mathf.Max(0.1f, Vector3.Distance(muzzle, bounds.center));
            radius = Mathf.Max(MinTargetRadius, Mathf.Max(bounds.extents.x, bounds.extents.z));
            height = Mathf.Max(0.2f, bounds.size.y);
            if (victim is Component victimComponent)
            {
                aimedTarget = victimComponent.gameObject;
            }
        }

        private bool ResolvePelletHit(
            Vector3 origin,
            Vector3 direction,
            float range,
            out float hitDistance,
            out IDamageable victim,
            out GameObject victimRoot,
            out Vector3 point,
            out Vector3 normal)
        {
            hitDistance = range;
            victim = null;
            victimRoot = null;
            point = origin + (direction * range);
            normal = -direction;

            var count = Physics.RaycastNonAlloc(origin, direction, _shotHits, range,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            var kept = CompactShooterHits(count);
            var selected = PlanEdgeHitResolver.Select(_shotHits, kept, _shotPlanHits, range);
            if (selected < 0)
            {
                return false;
            }

            var nearestHit = _shotHits[selected];
            hitDistance = nearestHit.distance;
            point = nearestHit.point;
            normal = nearestHit.normal;
            victim = nearestHit.collider.GetComponentInParent<IDamageable>();
            if (victim != null && victim is Component component)
            {
                victimRoot = component.gameObject;
            }

            return true;
        }

        private bool IsShooterCollider(Collider candidate)
        {
            if (candidate == null)
            {
                return true;
            }

            var candidateTransform = candidate.transform;
            return candidateTransform == transform || candidateTransform.IsChildOf(transform);
        }

        private float ResolveFalloff(WeaponData data, float hitDistance)
        {
            if (data.FalloffMaxRange <= data.effectiveRange)
            {
                return 1f;
            }

            return FirearmDamageFalloff.Multiplier(
                hitDistance, data.effectiveRange, data.FalloffMaxRange, data.FalloffMinMultiplier);
        }

        private void ApplyVictimDamage(WeaponData data)
        {
            var count = _victimAggregator.Count;
            for (var i = 0; i < count; i++)
            {
                var victim = _victimDamageables[i];
                if (victim == null)
                {
                    continue;
                }

                var damage = _victimAggregator.DamageAt(i);
                var pellets = _victimAggregator.PelletCountAt(i);
                var victimRoot = _victimObjects[i];
                var wasAlive = _victimWasAlive[i];
                DamageSystem.ApplyDamage(victim, damage, OwnerStats, DamageType.Ranged, gameObject);
                PublishHit(data, victimRoot, _victimPoints[i], _victimNormals[i], true, pellets);

                if (wasAlive && victim.IsDead && OwnerStats != null &&
                    FirearmXpEligibility.IsEligible(OwnerUnit, victimRoot, wasAlive, damage))
                {
                    OwnerStats.RecordKill(GunSkillKey(data), _victimAggregator.VictimIdAt(i), true,
                        rangedKillExperience, Time.time);
                }
            }
        }

        private void ApplyBloom(WeaponData data)
        {
            if (_firearm == null || !(data.BloomPerShotDegrees > 0f))
            {
                return;
            }

            var strength = OwnerStats != null
                ? SkillProgressionCurve.Eased(OwnerStats.GetStatValue(UnitStatKey.Strength))
                : 0f;
            var perShot = data.BloomPerShotDegrees * Mathf.Lerp(1.15f, 0.75f, strength) *
                          SpecialityRecoilMultiplier(data);
            _firearm.Bloom.AddShot(perShot, data.BloomMaxDegrees);
        }

        private void PublishFired(WeaponData data, Vector3 muzzle, Vector3 direction, int pellets)
        {
            CoreEventBus.PublishGlobal(new WeaponFiredEvent
            {
                Shooter = OwnerUnit,
                MuzzlePosition = muzzle,
                Direction = direction,
                Kind = ResolveWeaponKind(data.FirearmClass),
                Suppressed = data.Suppressed,
                PelletCount = pellets
            });
        }

        private void PublishHit(
            WeaponData data,
            GameObject victim,
            Vector3 point,
            Vector3 normal,
            bool hitUnit,
            int pellets)
        {
            CoreEventBus.PublishGlobal(new WeaponHitEvent
            {
                Shooter = OwnerUnit,
                Victim = victim,
                Point = point,
                Normal = normal,
                Kind = ResolveWeaponKind(data.FirearmClass),
                HitUnit = hitUnit,
                PelletCount = pellets
            });
        }

        private void PublishWorldHit(WeaponData data, Vector3 point, Vector3 normal, int pellets)
        {
            PublishHit(data, null, point, normal, false, pellets);
        }

        private void PublishGunshotNoise(WeaponData data, Vector3 muzzle)
        {
            var radius = data.effectiveRange * 2f *
                         (data.Suppressed ? suppressedNoiseRadiusMultiplier : 1f);
            if (!_noiseThrottle.TryPublish(Time.timeAsDouble, radius, gunshotNoiseIntervalSeconds,
                    out var publishedRadius))
            {
                return;
            }

            CoreEventBus.PublishGlobal(new NoiseEvent
            {
                Position = muzzle,
                Radius = publishedRadius,
                NoiseType = NoiseType.Gunshot,
                Source = gameObject
            });
        }

        private void PlayShotVfx(
            WeaponData data,
            Vector3 muzzle,
            Vector3 axis,
            Vector3 tracerEnd,
            bool hasWorldHit,
            Vector3 worldPoint,
            Vector3 worldNormal)
        {
            var pool = WeaponVfxPool.Shared;
            pool.PlayMuzzleFlash(muzzle, axis);

            if (ShouldPlayTracer(data))
            {
                pool.PlayTracer(muzzle, tracerEnd);
            }

            for (var i = 0; i < _victimAggregator.Count; i++)
            {
                pool.PlayImpact(_victimPoints[i], _victimNormals[i], true);
            }

            if (hasWorldHit)
            {
                pool.PlayImpact(worldPoint, worldNormal, false);
            }
        }

        private bool ShouldPlayTracer(WeaponData data)
        {
            if (data.TriggerMode != FireMode.Auto && data.TriggerMode != FireMode.Burst)
            {
                return true;
            }

            var every = Mathf.Max(1, WeaponVfxSettings.Load().tracerEveryNRounds);
            _roundsSinceTracer++;
            return _roundsSinceTracer % every == 0;
        }

        private void ResolveMuzzlePose(out Vector3 position, out Vector3 direction)
        {
            if (TryResolveGripMuzzle(out position, out direction))
            {
                return;
            }

            if (TryResolveMuzzlePose(out position, out var rotation))
            {
                direction = rotation * Vector3.forward;
                return;
            }

            position = transform.position + (Vector3.up * 1.2f);
            direction = transform.forward;
        }

        private bool TryResolveGripMuzzle(out Vector3 position, out Vector3 direction)
        {
            position = Vector3.zero;
            direction = Vector3.forward;
            if (_equippedItem == null || !_visualInstances.TryGetValue(WeaponSlot.Hand_R, out var view) ||
                view == null)
            {
                return false;
            }

            var catalog = WeaponGripCatalog.Load();
            if (catalog == null || !catalog.TryGet(_equippedItem.name, null, out var entry))
            {
                return false;
            }

            position = view.transform.TransformPoint(entry.muzzleLocalPosition);
            direction = view.transform.TransformDirection(entry.muzzleLocalDirection);
            if (direction.sqrMagnitude < 0.0001f)
            {
                direction = view.transform.forward;
            }
            else
            {
                direction.Normalize();
            }

            return true;
        }

        private static Vector3 ToVector3(Float3 value)
        {
            return new Vector3(value.X, value.Y, value.Z);
        }
    }
}
