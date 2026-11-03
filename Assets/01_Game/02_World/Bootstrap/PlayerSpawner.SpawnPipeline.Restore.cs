using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Systems;
using Zombera.Wanted.Host;

namespace Zombera.Characters
{
    public sealed partial class PlayerSpawner : MonoBehaviour
    {
        private bool TryResolveLoadBootstrapContext(out Unit playerUnit, out UnitManager unitManager)
        {
            unitManager = FindFirstObjectByType<UnitManager>();
            playerUnit = SpawnedPlayer;

            if (playerUnit == null && unitManager != null)
                playerUnit = unitManager.FindFirstUnitByRole(UnitRole.Player);

            return playerUnit != null && _startupSquadSpawner != null;
        }

        private int BootstrapLoadSquadMembers(Unit playerUnit, UnitManager unitManager, int requiredMembers, int maxAttempts)
        {
            var baseConfig = BuildStartupSquadConfig();
            var ensuredCount = CountActiveSquadCandidates(unitManager);

            for (var attempt = 1; attempt <= maxAttempts && ensuredCount < requiredMembers; attempt++)
            {
                var loadRestoreConfig = BuildLoadRestoreSquadConfig(baseConfig, requiredMembers);
                _ = _startupSquadSpawner.EnsureStartupSquad(playerUnit, loadRestoreConfig);

                unitManager?.RefreshRegistry();
                ensuredCount = CountActiveSquadCandidates(unitManager);

                LogFocusedSpawnDiagnostics(
                    "EnsureLoadedSaveSquadMembers bootstrap attempt=" + attempt + ", required=" + requiredMembers + ", active=" + ensuredCount,
                    playerUnit.transform.position);
            }

            return ensuredCount;
        }

        private static StartupSquadSpawnConfig BuildLoadRestoreSquadConfig(StartupSquadSpawnConfig baseConfig, int requiredMembers)
        {
            return new StartupSquadSpawnConfig(
                true,
                requiredMembers + 1,
                requiredMembers + 1,
                requiredMembers + 1,
                baseConfig.StartupSquadRingRadius,
                false,
                false,
                baseConfig.LogSpawning,
                baseConfig.SkillTiers,
                baseConfig.DefaultSkillTiers,
                baseConfig.PlayerPrefabFallback,
                baseConfig.SquadMemberPrefab,
                baseConfig.SquadParent,
                baseConfig.TerrainHeightOffset,
                baseConfig.NavMeshVerticalExtent);
        }

        private int CountActiveSquadCandidates(UnitManager unitManager)
        {
            if (unitManager == null) return 0;

            var unitBuffer = new List<Unit>(32);
            var activeUnits = unitManager.GetAllActiveUnits(unitBuffer);
            var count = 0;

            for (var i = 0; i < activeUnits.Count; i++)
            {
                var unit = activeUnits[i];
                if (unit == null) continue;
                if (unit == SpawnedPlayer) continue;
                if (unit.Health != null && unit.Health.IsDead) continue;

                if (PoliceOfficerTag.IsOfficer(unit)) continue;

                // A population Survivor is not a squad candidate, even though the restore path may later
                // adopt one as a fallback for an existing save. Counting it here made the bootstrap think
                // the roster was already full and spawn zero squad members.
                if (unit.Role == UnitRole.SquadMember)
                    count++;
            }

            return count;
        }

        private IEnumerator EnsureStartupSquadWhenNavMeshReady(Unit playerUnit)
        {
            // Short and serialized. This used to be Max(6, retries * delay + 4) which measured ~7 s, and its only
            // possible outcomes are "spawn them now" and "spawn them 7 s later anyway" - squad members do not need
            // NavMesh to exist. Waiting longer cannot change the result, and it happens inside the Players loading
            // stage, so it is paid for on the loading screen.
            var timeoutSeconds = Mathf.Max(0f, startupSquadNavMeshGraceSeconds);
            var start = Time.unscaledTime;

            while (Time.unscaledTime - start < timeoutSeconds)
            {
                if (playerUnit == null)
                {
                    _startupSquadSpawnQueuedForNavMesh = false;
                    yield break;
                }

                if (TryHasNearbyNavMesh(playerUnit.transform.position))
                {
                    _startupSquadSpawnQueuedForNavMesh = false;
                    EnsureStartupTestSquad(playerUnit);
                    yield break;
                }

                yield return StartupNavMeshRetryWait;
            }

            _startupSquadSpawnQueuedForNavMesh = false;
            Debug.LogWarning(
                "[PlayerSpawner] NavMesh is still unavailable near the player after " +
                timeoutSeconds.ToString("0.##") + "s. Spawning startup squad without NavMesh fallback.",
                this);

            if (playerUnit != null && _startupSquadSpawner != null)
            {
                var config = BuildStartupSquadConfig();
                if (deferStartupSquadSpawning)
                    _startupSquadSpawner.StartEnsureStartupSquadDeferred(playerUnit, config, ResolveStartupSquadSpawnPerFrame());
                else
                    _ = _startupSquadSpawner.EnsureStartupSquad(playerUnit, config);
            }

            LogFocusedSpawnDiagnostics("EnsureStartupSquadWhenNavMeshReady timed out", playerUnit != null ? playerUnit.transform.position : transform.position);
        }

        private static bool TryHasNearbyNavMesh(Vector3 origin)
        {
            return UnitNavUtils.TryHasNearbyNavMesh(origin);
        }

        private static IEnumerator ForceEnableAgentWhenNavMeshReady(UnitController controller)
        {
            if (controller == null) yield break;

            // Increased timeout to account for slow terrain streaming on some machines.
            const float timeoutSeconds = 45f;
            var start = Time.unscaledTime;

            while (Time.unscaledTime - start < timeoutSeconds)
            {
                if (TryHasNearbyNavMesh(controller.transform.position))
                {
                    controller.ForceEnableAgent();
                    yield break;
                }

                yield return StartupNavMeshRetryWait;
            }

            Debug.LogWarning($"[PlayerSpawner] Failed to enable NavMeshAgent for {controller.name} after {timeoutSeconds}s near {controller.transform.position}. Spawner retry abandoned.", controller);
        }

        /// <summary>
        ///     When enabled, the player always spawns inside a city site and the spawner WAITS for one instead
        ///     of falling back to a wilderness spawn. Turn off to restore the previous generic
        ///     flattest-point-in-the-deployed-rect behaviour.
        /// </summary>
        [SerializeField] private bool alwaysSpawnInCity = true;

        /// <summary>
        ///     Why the last city-spawn attempt did not produce a position, for diagnostics.
        /// </summary>
        /// <remarks>
        ///     Carried out of <see cref="ResolveMainSpawnPosition" /> because that method answers with a bare NaN and
        ///     the caller cannot tell "no city plan yet" from "the city's tiles are not streamed in" - and those two
        ///     want different waits. Read only in diagnostic logs; nothing branches on it.
        /// </remarks>
        private CitySpawnStatus LastCitySpawnStatus { get; set; } = CitySpawnStatus.NoCityYet;

        private Vector3 ResolveDefaultSpawnPosition()        {
            var terrain = ResolveSpawnTerrain(transform.position);
            if (terrain == null || terrain.terrainData == null)
            {
                // No terrain at the spawner's own position (common when MapMagic tiles are at a
                // different world origin). Prefer the center of the currently deployed MapMagic tile rect.
                if (!SpawnPointSelector.TryGetMapMagicDeployedWorldRect(gameObject.scene, out var deployedRect))
                {
                    // If we have no terrain AND no deployed MapMagic rect, we are likely too early.
                    // Return a distinct "Waiting" position (NaN) so callers know to defer.
                    return new Vector3(float.NaN, float.NaN, float.NaN);
                }

                var deployedCenter = new Vector3(
                    deployedRect.x + deployedRect.width * 0.5f,
                    transform.position.y,
                    deployedRect.y + deployedRect.height * 0.5f);

                if (logSpawnTerrainDiagnostics)
                    Debug.Log(
                        $"[PlayerSpawner] ResolveDefaultSpawnPosition: no terrain at spawner origin — using deployed rect center {deployedCenter} (rect={deployedRect}).",
                        this);

                return deployedCenter;
            }

            var terrainOrigin = terrain.transform.position;
            var terrainSize = terrain.terrainData.size;

            return new Vector3(
                terrainOrigin.x + terrainSize.x * 0.5f,
                transform.position.y,
                terrainOrigin.z + terrainSize.z * 0.5f);
        }

        /// <summary>
        ///     The single authoritative pose for the PROVISIONAL player, so the provisional and the final spawn cannot
        ///     disagree about where the player is.
        /// </summary>
        /// <remarks>
        ///     WHY THIS EXISTS. These two paths used different sources: the provisional spawn took
        ///     <c>spawnPoint ?? transform.position</c> while the final spawn took <see cref="ResolveMainSpawnPosition" />
        ///     (city-first). Measured on the shipped world, the spawner transform sits at the world origin and no
        ///     spawn point is assigned, so the provisional player landed at <c>(0.00, 1.00, 0.00)</c> while the real
        ///     spawn was the city spawn <c>(9734.10, 31.58, 7973.00)</c> - 12.6 km apart, with terrain base Y at -200.
        ///     <para>
        ///         That one vector was expensive, because the provisional player's position is what the NavMesh
        ///         loading stage uses as its rebuild focus: the stage spent its entire 45 s timeout loading the nine
        ///         tiles nearest the world origin, over and over, from a cache that never missed, while the tile the
        ///         player was actually going to stand on was never baked. The spawn then reported "Could not find
        ///         walkable NavMesh within 36.0m" and the squad waited for a NavMesh that was 12 km away.
        ///     </para>
        ///     <para>
        ///         Returns false when nothing resolvable is known yet (the city spawn is deliberately NaN until a
        ///         site plan and its terrain exist). A caller that gets false must NOT move the unit: parking the
        ///         player at a made-up position is what created the fault, and
        ///         <c>GameManager.EnsureProvisionalPlayerRegisteredForWorldInit</c> already tolerates a provisional
        ///         player that arrives a few frames late.
        ///     </para>
        /// </remarks>
        private bool TryResolveProvisionalSpawnPose(out Vector3 position, out Quaternion rotation)
        {
            rotation = spawnPoint != null ? spawnPoint.rotation : Quaternion.identity;

            var resolved = ResolveHouseAwareSpawnPosition();
            if (IsResolvableSpawnPosition(resolved))
            {
                position = resolved;
                rotation = ResolveSpawnRotation(resolved);
                return true;
            }

            // A CITY-ONLY SPAWN HAS NO PROVISIONAL FALLBACK, and without this guard it silently got one.
            // ResolveMainSpawnPosition returns the NaN "waiting" position above, and the deployed-terrain fallback
            // below then answered it - producing a provisional player at (500.00, 64.69, 500.00) on a world whose
            // city spawn is (9734.10, 31.58, 7973.00). Nothing logged a fault: the player existed, the world
            // loaded, and the only visible symptom was that the player was in wilderness. Off by 9.2 km is exactly
            // the failure this method was unified to prevent, so the constraint has to be enforced HERE too and not
            // only in the resolver that reports it.
            if (alwaysSpawnInCity)
            {
                if (logSpawnTerrainDiagnostics)
                {
                    Debug.Log(
                        "[PlayerSpawner] no city spawn is resolvable yet (cityStatus=" + LastCitySpawnStatus +
                        ") - refusing the deployed-terrain fallback so the provisional player is not placed in " +
                        "wilderness. GameManager tolerates a provisional player that arrives late.", this);
                }

                position = default;
                return false;
            }

            // Not city-only: prefer an authored spawn point, then the deployed-terrain fallback, so a provisional
            // player that CAN be placed is placed somewhere real rather than at the origin - but never invent a
            // position when nothing is known.
            if (spawnPoint != null)
            {
                position = spawnPoint.position;
                return IsResolvableSpawnPosition(position);
            }

            position = ResolveDefaultSpawnPosition();
            return IsResolvableSpawnPosition(position);
        }

        private static bool IsResolvableSpawnPosition(Vector3 candidate)
        {
            return !float.IsNaN(candidate.x)
                   && !float.IsNaN(candidate.y)
                   && !float.IsNaN(candidate.z)
                   && !float.IsInfinity(candidate.x)
                   && !float.IsInfinity(candidate.y)
                   && !float.IsInfinity(candidate.z);
        }

        private Vector3 ResolveMainSpawnPosition()
        {
            var fallbackPosition = spawnPoint != null ? spawnPoint.position : ResolveDefaultSpawnPosition();

            if (!useTerrainAsMainSpawn) return fallbackPosition;

            // CITY-FIRST. The player is required to start inside a city, so this deliberately has NO fallback:
            // if the world build has not produced a site plan yet, or the city's tiles have not streamed in,
            // return the NaN "waiting" position the caller already understands and try again next tick.
            // Falling through to the generic flatter-spawn below would drop the player in wilderness on a
            // 12 km world, which is the situation this exists to avoid.
            if (alwaysSpawnInCity)
            {
                var cityStatus = SpawnPointSelector.TrySelectCitySpawn(
                    gameObject.scene,
                    mapMagicFlatterSpawnSamples,
                    terrainHeightOffset,
                    ResolveSpawnTerrain,
                    logSpawnTerrainDiagnostics,
                    this,
                    out var citySpawn);

                if (cityStatus == CitySpawnStatus.Selected)
                {
                    LastCitySpawnStatus = cityStatus;
                    return citySpawn;
                }

                LastCitySpawnStatus = cityStatus;

                if (logSpawnTerrainDiagnostics)
                    Debug.Log(
                        $"[PlayerSpawner] waiting for a city spawn ({cityStatus}) - deferring.", this);

                return new Vector3(float.NaN, float.NaN, float.NaN);
            }

            // When MapMagic is the terrain authority, prefer the center of the currently deployed tile rect.
            // This avoids spawning on the edge when only a subset of tiles has generated at bootstrap.
            if (SpawnPointSelector.TryGetMapMagicDeployedWorldRect(gameObject.scene, out var deployedRect))
            {
                var deployedNormalized = new Vector2(
                    Mathf.Clamp01(terrainMainSpawnNormalized.x),
                    Mathf.Clamp01(terrainMainSpawnNormalized.y));

                if (SpawnPointSelector.TrySelectFlatterSpawnInMapMagicRect(
                        deployedRect,
                        gameObject.scene,
                        deployedNormalized,
                        mapMagicSpawnRectEdgeMarginNormalized,
                        mapMagicFlatterSpawnSamples,
                        mapMagicMaxSpawnSlopeDegrees,
                        terrainHeightOffset,
                        ResolveSpawnTerrain,
                        logSpawnTerrainDiagnostics,
                        this,
                        out var flatterSpawn,
                        mapMagicRandomUniformSpawnAttempts))
                    return flatterSpawn;

                var margin = Mathf.Clamp(mapMagicSpawnRectEdgeMarginNormalized, 0f, 0.45f);
                var u = margin >= 0.499f ? deployedNormalized.x : Random.Range(margin, 1f - margin);
                var v = margin >= 0.499f ? deployedNormalized.y : Random.Range(margin, 1f - margin);

                var deployedSpawn = new Vector3(
                    deployedRect.x + deployedRect.width * u,
                    fallbackPosition.y,
                    deployedRect.y + deployedRect.height * v);

                // Use heightmap sampling if we can resolve an actual terrain under this point.
                var deployedTerrain = ResolveSpawnTerrain(deployedSpawn);
                if (deployedTerrain is { terrainData: not null })
                {
                    var origin = deployedTerrain.transform.position;
                    var deployedSampledY = deployedTerrain.SampleHeight(deployedSpawn) + origin.y;
                    deployedSpawn.y = deployedSampledY + Mathf.Max(0f, terrainHeightOffset);
                }

                return deployedSpawn;
            }

            var terrain = ResolveSpawnTerrain(fallbackPosition);
            if (terrain == null || terrain.terrainData == null) return fallbackPosition;

            var terrainOrigin = terrain.transform.position;
            var terrainSize = terrain.terrainData.size;

            var normalized = new Vector2(
                Mathf.Clamp01(terrainMainSpawnNormalized.x),
                Mathf.Clamp01(terrainMainSpawnNormalized.y));

            var terrainSpawnPosition = new Vector3(
                terrainOrigin.x + terrainSize.x * normalized.x,
                terrainOrigin.y,
                terrainOrigin.z + terrainSize.z * normalized.y);

            var sampledY = terrain.SampleHeight(terrainSpawnPosition) + terrainOrigin.y;
            terrainSpawnPosition.y = sampledY + Mathf.Max(0f, terrainHeightOffset);
            return terrainSpawnPosition;
        }

        // MapMagic spawn selection helpers moved to SpawnPointSelector.

    }
}
