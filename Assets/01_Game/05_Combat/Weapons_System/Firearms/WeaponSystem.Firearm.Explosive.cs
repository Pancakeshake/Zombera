// Explosive firearm shot: one hitscan to the impact point, then one radial blast there. Additive and
// opt-in through WeaponData.explosive; every other gun keeps the ordinary pellet path in
// WeaponSystem.Firearm.Shot.cs, which calls TryFireExplosive once and returns.
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat.Firearms;
using Zombera.Core;
using Zombera.Data;

namespace Zombera.Combat
{
    public sealed partial class WeaponSystem
    {
        private const int BlastColliderCapacity = 64;
        private const int BlastLosCapacity = 16;

        private readonly Collider[] _blastColliders = new Collider[BlastColliderCapacity];
        private readonly RaycastHit[] _blastLosHits = new RaycastHit[BlastLosCapacity];
        private readonly bool[] _blastLosDamageable = new bool[BlastLosCapacity];
        private readonly int[] _blastVictimIds = new int[ExplosiveBlast.VictimCapacity];
        private readonly IDamageable[] _blastDamageables = new IDamageable[ExplosiveBlast.VictimCapacity];
        private readonly GameObject[] _blastRoots = new GameObject[ExplosiveBlast.VictimCapacity];
        private readonly Vector3[] _blastPoints = new Vector3[ExplosiveBlast.VictimCapacity];
        private readonly Vector3[] _blastNormals = new Vector3[ExplosiveBlast.VictimCapacity];
        private readonly float[] _blastDistances = new float[ExplosiveBlast.VictimCapacity];

        private int _blastVictimCount;
        private bool _blastColliderOverflowLogged;
        private bool _blastLosOverflowLogged;
        private Vector3 _blastCentre;

        [Header("Explosive")]
        [Tooltip("Optional authored blast effect. Null reuses the pooled dust impact only and logs nothing.")]
        [SerializeField] private GameObject explosionVfxPrefab;

        [Tooltip("Seconds the authored blast effect lives before it is destroyed.")]
        [SerializeField] [Min(0.1f)] private float explosionVfxLifetimeSeconds = 3f;

        [Tooltip("Explosion noise radius = max(blastRadius, effectiveRange) x this.")]
        [SerializeField] [Min(0f)] private float explosionNoiseRadiusMultiplier = 2f;

        /// <summary>
        ///     The single hook from the shot path. Returns false for every non-explosive gun, so the
        ///     ordinary pellet resolution continues unchanged; true means this shot is fully resolved.
        /// </summary>
        private bool TryFireExplosive(WeaponData data, Vector3 muzzle, Vector3 axis, float range)
        {
            if (!data.Explosive)
            {
                return false;
            }

            ResolveExplosiveImpact(muzzle, axis, range, out var point, out var normal,
                out var directVictim, out var hasWorldHit);
            if (directVictim != null)
            {
                RememberAimTarget(directVictim);
            }

            PublishFired(data, muzzle, axis, Mathf.Clamp(data.PelletCount, 1, MaxPelletBuffer));
            PlayExplosiveLaunchVfx(data, muzzle, axis, point);

            ResolveBlastVictims(data, point);
            var victimCount = ApplyBlastDamage(data, normal);
            if (hasWorldHit)
            {
                PublishWorldHit(data, point, normal, 1);
            }

            PublishExplosion(data, point, victimCount);
            PublishExplosionNoise(data, point);
            PlayBlastVfx(point, normal);
            ApplyBloom(data);
            return true;
        }

        private void ResolveExplosiveImpact(
            Vector3 muzzle,
            Vector3 axis,
            float range,
            out Vector3 point,
            out Vector3 normal,
            out GameObject victimRoot,
            out bool hasWorldHit)
        {
            // The launcher is a hitscan too, so it uses the gun's resolver directly: the same answer about the
            // same plan-edge box, and the shot's buffer already gives the cast a home.
            if (!ResolvePelletHit(muzzle, axis, range, out _, out _, out victimRoot, out point, out normal))
            {
                hasWorldHit = false;
                return;
            }

            hasWorldHit = victimRoot == null;
        }

        /// <summary>
        ///     One OverlapSphereNonAlloc into the reused collider buffer, one entry per victim ROOT however
        ///     many colliders it owns. A full buffer is reported once per shooter, never silently ignored.
        /// </summary>
        private void ResolveBlastVictims(WeaponData data, Vector3 centre)
        {
            _blastCentre = centre;
            _blastVictimCount = 0;
            var radius = data.BlastRadius;
            if (!(radius > 0f))
            {
                return;
            }

            var count = Physics.OverlapSphereNonAlloc(centre, radius, _blastColliders,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (count >= _blastColliders.Length && !_blastColliderOverflowLogged)
            {
                _blastColliderOverflowLogged = true;
                Debug.LogWarning("[WeaponSystem] explosive blast collider buffer (" +
                                 _blastColliders.Length +
                                 ") filled; colliders past the cap were not considered.", this);
            }

            for (var i = 0; i < count; i++)
            {
                TryRegisterBlastVictim(radius, _blastColliders[i]);
            }
        }

        private void TryRegisterBlastVictim(float radius, Collider candidate)
        {
            if (candidate == null)
            {
                return;
            }

            var victim = candidate.GetComponentInParent<IDamageable>();
            if (victim == null || victim.IsDead || victim is not Component component)
            {
                return;
            }

            var root = component.gameObject;
            if (ExplosiveBlast.Contains(_blastVictimIds, _blastVictimCount, root.GetInstanceID()))
            {
                return;
            }

            if (!ExplosiveBlast.TryAppend(_blastVictimIds, ref _blastVictimCount, root.GetInstanceID()))
            {
                return;
            }

            var index = _blastVictimCount - 1;
            var closest = candidate.ClosestPoint(_blastCentre);
            var offset = closest - _blastCentre;
            var distance = offset.magnitude;
            if (distance > radius)
            {
                distance = radius;
            }

            _blastDamageables[index] = victim;
            _blastRoots[index] = root;
            _blastPoints[index] = closest;
            _blastNormals[index] = offset.sqrMagnitude > 0.000001f ? offset.normalized : Vector3.up;
            _blastDistances[index] = distance;
        }

        /// <summary>
        ///     Applies one DamageType.Explosion call per surviving victim root, after a raycast from just
        ///     behind the impact surface proves line of sight (geometry shields, other units never do).
        ///     Friendly fire is intentional, the shooter included; XP is routed through the existing
        ///     FirearmXpEligibility gate only.
        /// </summary>
        private int ApplyBlastDamage(WeaponData data, Vector3 impactNormal)
        {
            var baseDamage = ResolveRangedScaledDamage(data.baseDamage);
            var damaged = 0;
            for (var i = 0; i < _blastVictimCount; i++)
            {
                var victim = _blastDamageables[i];
                var root = _blastRoots[i];
                if (victim == null || victim.IsDead || root == null)
                {
                    continue;
                }

                if (!HasBlastLineOfSight(_blastPoints[i], impactNormal))
                {
                    continue;
                }

                var falloff = ExplosiveBlast.FalloffMultiplier(_blastDistances[i], data.BlastRadius,
                    data.BlastMinDamageMultiplier);
                var damage = baseDamage * falloff;
                if (damage <= 0f)
                {
                    continue;
                }

                var wasAlive = !victim.IsDead;
                DamageSystem.ApplyDamage(victim, damage, OwnerStats, DamageType.Explosion, gameObject);
                PublishHit(data, root, _blastPoints[i], _blastNormals[i], true, 1);
                AwardBlastExperience(victim, root, wasAlive, damage);
                damaged++;
            }

            return damaged;
        }

        /// <summary>
        ///     The blast centre is the rocket's impact point, exactly ON the surface. A ray started there
        ///     and nudged towards a target behind the wall begins INSIDE the wall, and a ray that starts
        ///     inside a collider never reports it — so the cast starts <see cref="ExplosiveBlast.LosBackoff" />
        ///     back along the impact normal. Every hit is inspected, and only geometry with no IDamageable in
        ///     its parents blocks: a unit, door or barricade in the way does not shield what is behind it
        ///     (doors and barricades take their own damage from the overlap). Damage distance still comes
        ///     from the true centre, in _blastDistances.
        /// </summary>
        private bool HasBlastLineOfSight(Vector3 target, Vector3 impactNormal)
        {
            var centreDelta = target - _blastCentre;
            var centreDistance = centreDelta.magnitude;
            if (centreDistance < 0.0001f)
            {
                return true;
            }

            var alignment = Vector3.Dot(impactNormal, centreDelta / centreDistance);
            var castDistance = ExplosiveBlast.LosCastDistance(centreDistance, alignment);
            if (castDistance <= 0f)
            {
                return true;
            }

            var origin = _blastCentre + (impactNormal * ExplosiveBlast.LosBackoff);
            var direction = (target - origin).normalized;
            var count = Physics.RaycastNonAlloc(origin, direction, _blastLosHits, castDistance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            ReportBlastLosOverflow(count);
            FillBlastLosDamageable(count);
            return !ExplosiveBlast.IsBlockedByGeometry(_blastLosDamageable, count);
        }

        /// <summary>
        ///     A plan-edge blocker is not geometry that shields: it is the proxy's stand-in for a wall, and a real
        ///     wall carries StructureHealth (damageable, therefore not shielding) once the chunk is loaded. Treating
        ///     the blocker as solid would make blast shielding depend on whether the chunk happens to be loaded.
        /// </summary>
        private void FillBlastLosDamageable(int count)
        {
            var limit = Mathf.Min(count, _blastLosDamageable.Length);
            for (var i = 0; i < limit; i++)
            {
                var collider = _blastLosHits[i].collider;
                _blastLosDamageable[i] = collider != null &&
                                         (PlanEdgeHitResolver.IsBlocker(collider) ||
                                          collider.GetComponentInParent<IDamageable>() != null);
            }
        }

        private void ReportBlastLosOverflow(int count)
        {
            if (count < _blastLosHits.Length || _blastLosOverflowLogged)
            {
                return;
            }

            _blastLosOverflowLogged = true;
            Debug.LogWarning("[WeaponSystem] explosive line-of-sight ray buffer (" + _blastLosHits.Length +
                             ") filled; geometry past the cap was not considered.", this);
        }

        private void AwardBlastExperience(IDamageable victim, GameObject root, bool wasAlive, float damage)
        {
            if (OwnerStats == null || !FirearmXpEligibility.IsEligible(OwnerUnit, root, wasAlive, damage))
            {
                return;
            }

            var victimId = root.GetInstanceID();
            var key = EquippedRangedSkillKey;
            OwnerStats.RecordConfirmedHit(key, victimId, true, 3f, Time.time);
            if (victim.IsDead)
            {
                OwnerStats.RecordKill(key, victimId, true, rangedKillExperience, Time.time);
            }
        }

        private void PublishExplosion(WeaponData data, Vector3 point, int victimCount)
        {
            CoreEventBus.PublishGlobal(new WeaponExplosionEvent
            {
                Shooter = OwnerUnit,
                Point = point,
                Radius = data.BlastRadius,
                VictimCount = victimCount
            });
        }

        private void PublishExplosionNoise(WeaponData data, Vector3 point)
        {
            var radius = Mathf.Max(data.BlastRadius, data.effectiveRange) * explosionNoiseRadiusMultiplier;
            CoreEventBus.PublishGlobal(new NoiseEvent
            {
                Position = point,
                Radius = radius,
                NoiseType = NoiseType.Explosion,
                Source = gameObject
            });
        }

        private void PlayExplosiveLaunchVfx(WeaponData data, Vector3 muzzle, Vector3 axis, Vector3 point)
        {
            var pool = WeaponVfxPool.Shared;
            pool.PlayMuzzleFlash(muzzle, axis);
            if (ShouldPlayTracer(data))
            {
                pool.PlayTracer(muzzle, point);
            }
        }

        private void PlayBlastVfx(Vector3 point, Vector3 normal)
        {
            WeaponVfxPool.Shared.PlayImpact(point, normal, false);
            if (explosionVfxPrefab == null)
            {
                return;
            }

            var instance = Instantiate(explosionVfxPrefab, point, Quaternion.identity);
            Destroy(instance, Mathf.Max(0.1f, explosionVfxLifetimeSeconds));
        }
    }
}
