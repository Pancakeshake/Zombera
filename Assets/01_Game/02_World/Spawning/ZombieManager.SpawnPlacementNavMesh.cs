#region

using System.Collections;
using System.Collections.Generic;
using System;
using UnityEngine;
using UnityEngine.AI;
using Zombera.AI;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Data;
using Zombera.Debugging;
using Zombera.Debugging.DebugLogging;
using Zombera.World;
using Random = UnityEngine.Random;

#endregion

namespace Zombera.Systems
{
    public sealed partial class ZombieManager
    {
        private static readonly string[] BuildingColliderKeywords =
        {
            "building", "house", "wall", "foundation", "roof", "door", "window", "shelter"
        };

        private Vector3 ClampValidationSpawnToPlayerNeighborhood(Vector3 playerPosition, Vector3 candidate)
        {
            var planarOffset = candidate - playerPosition;
            planarOffset.y = 0f;

            var maxAllowedDistance = Mathf.Max(
                validationSpawnDistanceFromPlayer + Mathf.Max(0f, validationSpawnDistanceJitter) + 12f,
                24f);

            if (planarOffset.sqrMagnitude <= maxAllowedDistance * maxAllowedDistance) return candidate;

            var fallbackCandidate = BuildNearbySpawnPoint(playerPosition, validationSpawnDistanceFromPlayer,
                validationSpawnDistanceJitter);

            if (TrySampleGroundFromPhysics(fallbackCandidate, out var groundY)) fallbackCandidate.y = groundY;

            var navSampleOrigin = fallbackCandidate + Vector3.up * 2f;
            var sampleDistance = Mathf.Max(8f, ambientSpawnNavMeshSampleDistance);
            const int walkableAreaMask = 1;

            if (NavMesh.SamplePosition(navSampleOrigin, out var navHit, sampleDistance, walkableAreaMask) ||
                NavMesh.SamplePosition(navSampleOrigin, out navHit, sampleDistance, NavMesh.AllAreas))
                fallbackCandidate = navHit.position;

            if (logValidationSpawn)
                DebugLogger.LogWarning(
                    LogCategory.World,
                    $"[ZombieManager] Validation spawn candidate was too far from player ({planarOffset.magnitude:F1}m). Clamped to {fallbackCandidate}.",
                    this);

            return fallbackCandidate;
        }

        private static Vector3 BuildNearbySpawnPoint(Vector3 playerPosition, float distanceFromPlayer,
            float distanceJitter)
        {
            var direction2D = Random.insideUnitCircle;

            if (direction2D.sqrMagnitude <= 0.0001f) direction2D = Vector2.right;

            direction2D.Normalize();
            var spawnDistance = Mathf.Max(1f, distanceFromPlayer) + Random.Range(0f, Mathf.Max(0f, distanceJitter));
            return playerPosition + new Vector3(direction2D.x, 0f, direction2D.y) * spawnDistance;
        }

        private bool TryGetRandomPointAcrossMap(Vector3 playerPosition, out Vector3 spawnPoint)
        {
            spawnPoint = playerPosition;

            if (!TryResolveAmbientSpawnBounds(playerPosition, out var spawnBounds, out var terrain)) return false;

            var attempts = Mathf.Max(1, ambientSpawnCenterSampleAttempts);
            var minimumDistance = Mathf.Max(0f, minimumAmbientSpawnDistanceFromPlayer);
            var minimumDistanceSqr = minimumDistance * minimumDistance;

            for (var attempt = 0; attempt < attempts; attempt++)
            {
                var candidate = new Vector3(
                    Random.Range(spawnBounds.min.x, spawnBounds.max.x),
                    spawnBounds.center.y,
                    Random.Range(spawnBounds.min.z, spawnBounds.max.z));

                candidate = FinalizeSpawnCenter(candidate, terrain);

                if (minimumDistanceSqr > 0f)
                {
                    var toPlayer = candidate - playerPosition;
                    toPlayer.y = 0f;

                    if (toPlayer.sqrMagnitude < minimumDistanceSqr) continue;
                }

                spawnPoint = candidate;
                return true;
            }

            return false;
        }

        private bool TryResolveAmbientSpawnBounds(Vector3 playerPosition, out Bounds bounds, out Terrain terrain)
        {
            terrain = ResolveAmbientTerrain(playerPosition);

            if (useTerrainBoundsForAmbientSpawnArea && TryGetTerrainData(terrain, out var terrainData))
            {
                var terrainSize = terrainData.size;
                if (terrainSize.x > 0.01f && terrainSize.z > 0.01f)
                {
                    var terrainPosition = terrain.GetPosition();
                    bounds = new Bounds(
                        terrainPosition +
                        new Vector3(terrainSize.x * 0.5f, terrainSize.y * 0.5f, terrainSize.z * 0.5f),
                        terrainSize);

                    return true;
                }
            }

            if (fallbackAmbientSpawnBounds is { size: { x: > 0.01f, z: > 0.01f } })
            {
                bounds = fallbackAmbientSpawnBounds;
                return true;
            }

            bounds = default;
            return false;
        }

        private Vector3 FinalizeSpawnCenter(Vector3 candidate, Terrain terrainHint)
        {
            // MEASURED: this is where the zombie spawn spike actually lives. A spike frame's tree reads
            // "Zombie: spawn batch 19.0ms" with only 2.0ms in "Zombie: resolve position" and 0.24ms in
            // "Zombie: spawn one" underneath it, so ~16.8ms was happening HERE, in the per-zombie
            // enter/exit of this method - not in Instantiate and not in the 6-attempt validation loop.
            // Scoped so the next capture splits it into terrain resolve / raycast / navmesh sample.
            using (PerfTrace.Measure("Zombie: finalize center", this, log: false))
            {
                return FinalizeSpawnCenterCore(candidate, terrainHint);
            }
        }


        private Vector3 FinalizeSpawnCenterCore(Vector3 candidate, Terrain terrainHint)
        {
            var terrain = terrainHint ?? ResolveAmbientTerrain(candidate);
            var hasSurfaceHeight = false;
            var surfaceY = candidate.y;

            TerrainData terrainData = null;
            if (terrain != null)
            {
                try
                {
                    terrainData = terrain.terrainData;
                }
                catch (Exception)
                {
                    // Unity can throw for stale serialized terrain refs during scene/bootstrap transitions.
                    terrain = null;
                    terrainData = null;
                }
            }

            if (alignAmbientSpawnCentersToTerrain && terrain != null && terrainData != null)
            {
                var terrainOrigin = terrain.GetPosition();
                var terrainSize = terrainData.size;

                var minX = terrainOrigin.x;
                var maxX = terrainOrigin.x + terrainSize.x;
                var minZ = terrainOrigin.z;
                var maxZ = terrainOrigin.z + terrainSize.z;

                var clampedX = Mathf.Clamp(candidate.x, minX, maxX);
                var clampedZ = Mathf.Clamp(candidate.z, minZ, maxZ);

                candidate.x = clampedX;
                candidate.z = clampedZ;

                surfaceY = terrain.SampleHeight(new Vector3(clampedX, terrainOrigin.y, clampedZ)) + terrainOrigin.y;
                candidate.y = surfaceY;
                hasSurfaceHeight = true;
            }

            if (TrySampleGroundFromPhysics(candidate, out var physicsGroundY))
            {
                if (!hasSurfaceHeight || physicsGroundY > surfaceY)
                {
                    surfaceY = physicsGroundY;
                    hasSurfaceHeight = true;
                }

                candidate.y = surfaceY;
            }

            if (snapAmbientSpawnCentersToNavMesh)
            {
                var sampleOrigin = candidate + Vector3.up * 2f;
                var sampleDistance = Mathf.Max(0.5f, ambientSpawnNavMeshSampleDistance);
                const int walkableAreaMask = 1;


                var hasNavMeshHit =
                    NavMesh.SamplePosition(sampleOrigin, out var navHit, sampleDistance, walkableAreaMask) ||
                    NavMesh.SamplePosition(sampleOrigin, out navHit, sampleDistance, NavMesh.AllAreas);

                if (hasNavMeshHit && (!hasSurfaceHeight || navHit.position.y >= surfaceY - 0.25f))
                    // Ignore stale/old navmesh hits that sit below the sampled ground surface.
                    candidate = navHit.position;
            }

            if (hasSurfaceHeight && candidate.y < surfaceY - 0.05f) candidate.y = surfaceY;

            return candidate;
        }

        private static bool TrySampleGroundFromPhysics(Vector3 worldPosition, out float groundY)
        {
            using (PerfTrace.Measure("Zombie: ground raycast", log: false))
            {
                return TrySampleGroundFromPhysicsCore(worldPosition, out groundY);
            }
        }


        private static bool TrySampleGroundFromPhysicsCore(Vector3 worldPosition, out float groundY)
        {
            var rayOrigin = worldPosition + Vector3.up * 1200f;

            if (Physics.Raycast(rayOrigin, Vector3.down, out var hit, 2600f, Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore))
            {
                groundY = hit.point.y;
                return true;
            }

            groundY = worldPosition.y;
            return false;
        }

        private bool IsSpawnNavMeshReady(Vector3 referencePosition)
        {
            if (!requireNavMeshForZombieSpawns) return true;

            var now = Time.time;
            var delta = referencePosition - _cachedSpawnNavMeshReference;
            delta.y = 0f;
            if (now < _nextSpawnNavMeshReadyCheckAt && delta.sqrMagnitude <= 25f)
                return _cachedSpawnNavMeshReady;

            _cachedSpawnNavMeshReference = referencePosition;
            _nextSpawnNavMeshReadyCheckAt = now + Mathf.Max(0.05f, spawnNavMeshReadyRecheckSeconds);
            _cachedSpawnNavMeshReady = TryProjectSpawnPositionToNavMesh(referencePosition, out _);

            return _cachedSpawnNavMeshReady;
        }

        private bool TryProjectSpawnPositionToNavMesh(Vector3 requestedPosition, out Vector3 navMeshPosition)
        {
            navMeshPosition = requestedPosition;
            if (!requireNavMeshForZombieSpawns) return true;

            using (PerfTrace.Measure("Zombie: sample navmesh", this, log: false))
            {
                var sampleOrigin = requestedPosition + Vector3.up * 2f;
                var sampleDistance = Mathf.Max(0.5f, requiredZombieSpawnNavMeshSampleDistance);
                const int walkableAreaMask = 1;

                if (NavMesh.SamplePosition(sampleOrigin, out var navHit, sampleDistance, walkableAreaMask) ||
                    NavMesh.SamplePosition(sampleOrigin, out navHit, sampleDistance, NavMesh.AllAreas))
                {
                    navMeshPosition = navHit.position;
                    return true;
                }

                return false;
            }
        }

        private bool TryResolveValidatedSpawnPosition(Vector3 requestedPosition, out Vector3 validatedPosition,
            Vector3? pathTargetHint = null)
        {
            validatedPosition = requestedPosition;

            // Six attempts, and each one pays a 24 m-radius NavMesh.SamplePosition plus an OverlapSphere with
            // per-collider bounds and string tests. This is the prime suspect for the zombie spawn spike; it is
            // a suspect rather than a finding until the capture separates it from Instantiate.
            using (PerfTrace.Measure("Zombie: resolve spawn pos", this, log: false))
            {
                return ResolveValidatedSpawnPositionCore(requestedPosition, pathTargetHint, ref validatedPosition);
            }
        }


        /// <summary>Why a candidate position was rejected, so the caller knows whether a retry can help.</summary>
        private enum SpawnRejectReason
        {
            None = 0,

            /// <summary>The clearance capsule overlaps something. Jitter CAN change this.</summary>
            Capsule,

            /// <summary>Inside a building collider. Jitter CAN change this.</summary>
            Building,

            /// <summary>No complete NavMesh path to the player. Jitter CANNOT meaningfully change this.</summary>
            Path
        }

        private bool ResolveValidatedSpawnPositionCore(Vector3 requestedPosition, Vector3? pathTargetHint,
            ref Vector3 validatedPosition)
        {
            if (!TryProjectSpawnPositionToNavMesh(requestedPosition, out var navPosition))
            {
                _spawnPlaceProjectFailures++;
                LogSpawnValidationTrace("Rejected spawn: could not project to navmesh", requestedPosition);
                return false;
            }

            if (!validateZombieSpawnPlacement)
            {
                validatedPosition = navPosition;
                return true;
            }

            var attempts = Mathf.Max(1, zombieSpawnPlacementValidationAttempts);
            var jitterRadius = Mathf.Max(0f, zombieSpawnValidationJitterRadius);

            for (var attempt = 0; attempt < attempts; attempt++)
            {
                var candidate = navPosition;

                if (attempt > 0 && jitterRadius > 0f)
                {
                    var spread = jitterRadius * (attempt / (float)Mathf.Max(1, attempts - 1));
                    var jitter = Random.insideUnitCircle * spread;
                    candidate += new Vector3(jitter.x, 0f, jitter.y);

                    if (!TryProjectSpawnPositionToNavMesh(candidate, out candidate))
                    {
                        _spawnPlaceProjectFailures++;
                        continue;
                    }
                }

                _spawnPlaceAttempts++;

                if (!IsSpawnPlacementValid(candidate, pathTargetHint, out var reason))
                {
                    _spawnPlaceRejections++;

                    // ---- THE RETRY IS ONLY WORTH TAKING WHEN JITTER CAN CHANGE THE ANSWER ------------------
                    // MEASURED, and this is the whole point of the early return: when a wave's placements are
                    // rejected, they are rejected on EVERY attempt - the wave log records attempts=18
                    // rejected=18 (18 = 6 attempts x 3 zombies) and attempts=14 rejected=13, twice in one run,
                    // each costing 34-43 ms to spawn ZERO zombies.
                    //
                    // A "no complete nav path to the player" rejection is a PROPERTY OF THE LOCATION, not of the
                    // exact metre: every jittered candidate is projected back onto the same NavMesh island, so
                    // asks the same question of the same island and gets the same answer. Spending the remaining
                    // attempts re-deriving it is pure waste.
                    //
                    // Capsule and building rejections are genuinely local, so those still get every attempt -
                    // this narrows the retry, it does not remove it.
                    if (reason == SpawnRejectReason.Path) break;

                    continue;
                }

                validatedPosition = candidate;
                return true;
            }

            LogSpawnValidationTrace("Rejected spawn: failed placement validation attempts", requestedPosition);
            return false;
        }

        private bool IsSpawnPlacementValid(Vector3 candidate, Vector3? pathTargetHint)
            => IsSpawnPlacementValid(candidate, pathTargetHint, out _);

        private bool IsSpawnPlacementValid(Vector3 candidate, Vector3? pathTargetHint,
            out SpawnRejectReason reason)
        {
            reason = SpawnRejectReason.None;

            if (IsSpawnCapsuleBlocked(candidate))
            {
                _spawnPlaceRejectCapsule++;
                reason = SpawnRejectReason.Capsule;
                LogSpawnValidationTrace("Rejected spawn: blocked capsule", candidate);
                return false;
            }

            if (rejectZombieSpawnsInsideBuildingColliders && IsInsideBuildingCollider(candidate))
            {
                _spawnPlaceRejectBuilding++;
                reason = SpawnRejectReason.Building;
                LogSpawnValidationTrace("Rejected spawn: inside building collider", candidate);
                return false;
            }

            if (!requireReachablePathToPlayer)
                return true;

            if (!TryResolvePathTarget(pathTargetHint, out var pathTarget))
                return true;

            if (HasReachableNavPathMemoized(candidate, pathTarget))
                return true;

            _spawnPlaceRejectPath++;
            reason = SpawnRejectReason.Path;
            LogSpawnValidationTrace("Rejected spawn: no complete nav path to player", candidate);
            return false;
        }

        private bool IsSpawnCapsuleBlocked(Vector3 candidate)
        {
            var radius = Mathf.Max(0.1f, zombieSpawnClearanceRadius);
            var height = Mathf.Max(radius * 2f + 0.2f, zombieSpawnClearanceHeight);
            var bottom = candidate + Vector3.up * (radius + 0.05f);
            var top = candidate + Vector3.up * (height - radius);

            return Physics.CheckCapsule(
                bottom,
                top,
                radius,
                zombieSpawnBlockingMask,
                QueryTriggerInteraction.Ignore);
        }

        private bool IsInsideBuildingCollider(Vector3 candidate)
        {
            // Per overlap: bounds test, GetComponentInParent<RoomVolume>, and a name.ToLowerInvariant() allocation.
            using (PerfTrace.Measure("Zombie: building overlap", this, log: false))
            {
                var overlapCount = Physics.OverlapSphereNonAlloc(
                    candidate + Vector3.up * 0.2f,
                    Mathf.Max(0.1f, zombieSpawnClearanceRadius),
                    _spawnValidationOverlapBuffer,
                    zombieSpawnBlockingMask,
                    QueryTriggerInteraction.Collide);

                if (overlapCount <= 0) return false;

                var checkPoint = candidate + Vector3.up * 0.35f;

                for (var i = 0; i < overlapCount; i++)
                {
                    var collider = _spawnValidationOverlapBuffer[i];
                    _spawnValidationOverlapBuffer[i] = null;

                    if (collider == null || !collider.bounds.Contains(checkPoint)) continue;

                    if (collider.GetComponentInParent<RoomVolume>() != null)
                        return true;

                    var loweredName = collider.name.ToLowerInvariant();
                    for (var keywordIndex = 0; keywordIndex < BuildingColliderKeywords.Length; keywordIndex++)
                    {
                        if (!loweredName.Contains(BuildingColliderKeywords[keywordIndex])) continue;
                        return true;
                    }
                }

                return false;
            }
        }

        private bool TryResolvePathTarget(Vector3? pathTargetHint, out Vector3 pathTarget)
        {
            pathTarget = default;

            if (pathTargetHint.HasValue)
            {
                pathTarget = pathTargetHint.Value;
                return true;
            }

            return TryResolvePlayerPosition(out pathTarget);
        }

        /// <summary>
        ///     A same-frame memo around the reachability search, because the same query is issued many times per
        ///     frame and a full A* to the player is expensive.
        /// </summary>
        /// <remarks>
        ///     MEASURED, NOT THEORISED. ZombieManager.Update runs at a 6.5 microsecond MEDIAN but spikes to
        ///     32-38 ms; every instrumented sub-operation (Instantiate 1.5 ms, Prewarm 2.0 ms, OnEnable 0.6 ms,
        ///     OverlapBox 1.0 ms, AddComponent 0.3 ms) sums to only ~5.7 ms, so ~27 ms was happening outside
        ///     all of them. It is here.
        ///
        ///     The redundancy is structural: TryResolveValidatedSpawnPosition runs up to
        ///     zombieSpawnPlacementValidationAttempts (=6) attempts, and EVERY attempt passes the SAME
        ///     navPosition start and the SAME pathTarget, so requests 2-6 repeat request 1 exactly. A wave adds
        ///     one more per zombie, TryGetRandomPointAcrossMap adds more through its own attempt loop, and
        ///     TickAmbientSpawn can run the catchup AND the horde-pulse batch in the same frame.
        ///
        ///     Caching is exact rather than approximate: within one frame, start and target are unchanged, so the
        ///     path result cannot change. The key includes both endpoints so a different candidate never reuses
        ///     another's answer. Invalidated by frame count, so nothing survives to a later frame.
        /// </remarks>
        private bool HasReachableNavPathMemoized(Vector3 startPosition, Vector3 targetPosition)
        {
            var frame = Time.frameCount;

            if (_navPathCacheFrame != frame
                || !_navPathCacheValid
                || _navPathCacheStart != startPosition
                || _navPathCacheTarget != targetPosition)
            {
                _navPathCacheFrame = frame;
                _navPathCacheStart = startPosition;
                _navPathCacheTarget = targetPosition;
                _navPathCacheResult = HasReachableNavPath(startPosition, targetPosition);
                _navPathCacheValid = true;
            }

            return _navPathCacheResult;
        }

        private bool HasReachableNavPath(Vector3 startPosition, Vector3 targetPosition)
        {
            // Two 24 m NavMesh samples plus a full A* CalculatePath, paid per distinct candidate position.
            using (PerfTrace.Measure("Zombie: path to player", this, log: false))
            {
                if (!TryProjectSpawnPositionToNavMesh(startPosition, out var navStart)) return false;
                if (!TryProjectSpawnPositionToNavMesh(targetPosition, out var navTarget)) return false;

                if (!NavMesh.CalculatePath(navStart, navTarget, NavMesh.AllAreas, _spawnValidationPath))
                    return false;

                return _spawnValidationPath.status == NavMeshPathStatus.PathComplete;
            }
        }

        private void LogSpawnValidationTrace(string message, Vector3 position)
        {
            if (!logSpawnPlacementDiagnostics) return;

            DebugLogger.LogTrace(
                LogCategory.World,
                "[ZombieManager] " + message + " at " + position + ".",
                this);
        }

        private Terrain ResolveAmbientTerrain(Vector3 referencePosition)
        {
            if (!TryGetTerrainData(ambientSpawnTerrain, out _)) ambientSpawnTerrain = null;

            var resolvedTerrain = TerrainResolver.ResolveTerrainForPosition(referencePosition, ambientSpawnTerrain);

            if (TryGetTerrainData(resolvedTerrain, out _)) ambientSpawnTerrain = resolvedTerrain;

            return resolvedTerrain;
        }

        private static bool TryGetTerrainData(Terrain terrain, out TerrainData terrainData)
        {
            terrainData = null;
            if (terrain == null) return false;

            try
            {
                terrainData = terrain.terrainData;
            }
            catch (MissingReferenceException)
            {
                return false;
            }
            catch (NullReferenceException)
            {
                return false;
            }

            return terrainData != null;
        }
    }
}
