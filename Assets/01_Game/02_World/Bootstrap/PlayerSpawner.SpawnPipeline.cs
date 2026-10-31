#region

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;
using Zombera.AI;
using Zombera.Core;
using Zombera.Data;
using Zombera.Debugging;
using Zombera.Inventory;
using Zombera.Systems;
using Zombera.UI;
using Zombera.World;
using Random = UnityEngine.Random;

#endregion

namespace Zombera.Characters
{
    public sealed partial class PlayerSpawner : MonoBehaviour
    {
        private RuntimeNavMeshStreamingTuning BuildStreamingNavMeshTuning()
        {
            var profile = MovementGroundingSettings.Active;
            var voxelSize = profile.NavMeshVoxelSize;
            var tileSize = profile.NavMeshTileSize;
            var minRegionArea = profile.NavMeshMinRegionArea;

            if (useCoarseStreamingNavMeshTuning)
            {
                voxelSize = Mathf.Max(0.1f, voxelSize * Mathf.Max(1f, streamingNavMeshVoxelScale));
                tileSize = Mathf.Clamp(Mathf.Max(tileSize, streamingNavMeshMinTileSize), 64, 1024);
                minRegionArea = Mathf.Max(minRegionArea, streamingNavMeshMinRegionAreaFloor);
            }

            return new RuntimeNavMeshStreamingTuning(
                voxelSize,
                tileSize,
                profile.NavMeshMaxSlopeDegrees,
                profile.NavMeshStepHeightMeters,
                minRegionArea,
                profile.NavMeshVerticalHalfExtent);
        }

        private StartupSquadSpawnConfig BuildStartupSquadConfig()
        {
            // The world-start population setting disables the squad for a fresh session, exactly as
            // spawnStartupSquadOnWorldStart = false does. The serialized switch itself is already published
            // that way by PublishWorldStartPopulation; this keeps the decision local to the spawn request as
            // well, so a stale switch value can never spawn the squad anyway.
            var startupSquadEnabled =
                spawnStartupSquadOnWorldStart && !WorldStartPopulation.OnlyMainCharacter;

            return new StartupSquadSpawnConfig(
                startupSquadEnabled,
                startupSquadTotalCount,
                minimumStartupSquadTotalCount,
                startupInitialCharacterCount,
                startupSquadRingRadius,
                randomizeStartupSquadVisualVariants,
                applyStartupSquadSkillTiers,
                logStartupSquadSpawning,
                startupSquadSkillTiers,
                DefaultStartupSquadSkillTiers,
                playerPrefab,
                startupSquadMemberPrefab,
                startupSquadParent,
                terrainHeightOffset,
                navMeshVerticalExtent);
        }

        /// <summary>
        ///     Squad members to instantiate per frame, at the budget that suits the current session state.
        /// </summary>
        /// <remarks>
        ///     THE LOADING BUDGET IS THE ONE THAT MATTERS FOR THIS COST. The deferred spawn runs inside the Players
        ///     loading stage, so the gameplay budget is paid for on the loading screen: measured, 19 members at
        ///     <c>startupSquadSpawnPerFrame = 1</c> took ~7 s of a 34 s stage. The gameplay value is left alone
        ///     because a later deferred spawn should still avoid a CPU spike during play - the same reasoning as
        ///     <c>StreamingNavMeshTileService</c>'s state-based bake budget.
        /// </remarks>
        private int ResolveStartupSquadSpawnPerFrame()
        {
            var state = GameManager.Instance != null ? GameManager.Instance.CurrentState : GameState.Playing;

            if (state == GameState.LoadingWorld)
                return Mathf.Max(1, Mathf.Max(startupSquadSpawnPerFrame, startupSquadLoadingSpawnPerFrame));

            return Mathf.Max(1, startupSquadSpawnPerFrame);
        }

        private PlayerSpawnSnapConfig BuildSpawnSnapConfig()
        {
            return new PlayerSpawnSnapConfig(
                terrainHeightOffset,
                navMeshBakeRadius,
                navMeshVerticalExtent,
                spawnNavMeshBelowTerrainToleranceMeters,
                preferLargestConnectedNavMeshRegionForSpawn,
                spawnNavMeshCandidateSamples,
                spawnNavMeshConnectivityProbes,
                logSpawnTerrainDiagnostics);
        }

        private void HandleMapMagicAllComplete()
        {
            _mapMagicAllCompleteSinceBootstrap = true;

            if (_deferInitialNavMeshThisBootstrap) return;

            _runtimeNavMeshBootstrapper?.QueueThrottledWorldTileNavMeshRebake(
                rebakeNavMeshOnMapMagicComplete,
                mapMagicNavMeshRebakeCooldownSeconds,
                BuildStreamingNavMeshTuning());
        }

        private void SpawnPlayer()
        {
            var spawnPosition = ResolveHouseAwareSpawnPosition(isFinalSpawn: true);
            if (float.IsNaN(spawnPosition.x))
            {
                if (ShouldDeferSpawnUntilMapMagicTerrainReady(spawnPosition))
                {
                    if (logSpawnTerrainDiagnostics)
                        Debug.Log(
                            "[PlayerSpawner] SpawnPlayer deferred until MapMagic terrain is ready (spawn position unresolved).",
                            this);

                    StartCoroutine(SpawnPlayerWhenMapMagicTerrainReady());
                    return;
                }

                // NO DEFERRAL IS WARRANTED, so the pose must come from the shared resolver - the same one the
                // provisional spawn uses - or the player must not be placed at all. The spawner's own authored
                // position is only legitimate when there is no streamed world to be wrong about; on a streamed
                // world a guessed position is what made the NavMesh stage load the wrong tiles for 45 s.
                if (!TryResolveProvisionalSpawnPose(out spawnPosition, out _))
                {
                    if (SpawnPointSelector.HasTileStreamInScene(gameObject.scene))
                    {
                        Debug.LogWarning(
                            "[PlayerSpawner] SpawnPlayer could not resolve a spawn position on a streamed world; " +
                            "leaving the player unspawned rather than placing it at a guessed position.",
                            this);
                        return;
                    }

                    spawnPosition = transform.position;
                }
            }

            var spawnRotation = ResolveSpawnRotation(spawnPosition);
            LogHouseSpawnFallbackOnce();

            LogFocusedSpawnDiagnostics("SpawnPlayer starting", spawnPosition);

            if (!IsHouseSpawnPosition(spawnPosition) && _playerSpawnSnapper != null)
                spawnPosition = _playerSpawnSnapper.SnapSpawnPosition(
                    spawnPosition,
                    spawnPoint == null,
                    transform.position,
                    _hasLastNavMeshCenter,
                    _lastNavMeshCenter,
                    BuildSpawnSnapConfig());

            var instance = AcquireOrCreatePlayerRootInstance(spawnPosition, spawnRotation);
            if (instance == null) return;

            var avatarRoot = SpawnAppearanceStylingService.PrepareAvatarForSanitizedSpawn(instance);
            SanitizeRuntimeUnitHierarchy(instance);

            var selectedName = CharacterSelectionState.SelectedCharacterName;
            instance.name = string.IsNullOrWhiteSpace(selectedName) ? "Player" : selectedName;

            // Re-enable player-specific components that were disabled during sanitization
            SpawnAppearanceStylingService.EnablePlayerSpecificComponents(instance);

            SpawnedPlayer = instance.GetComponent<Unit>();

            if (SpawnedPlayer == null)
            {
                Debug.LogError("[PlayerSpawner] Spawned prefab has no Unit component.", instance);
                return;
            }

            ApplyDevModeSpawnInventory(SpawnedPlayer);

            // NavMesh is already baked — enable/warp the agent now.
            var unitController = instance.GetComponent<UnitController>();
            if (unitController != null)
            {
                unitController.LogGroundingState("SpawnPlayer.BeforeEnableAgent");
                if (TryHasNearbyNavMesh(instance.transform.position))
                {
                    unitController.ForceEnableAgent();
                }
                else
                {
                    StartCoroutine(ForceEnableAgentWhenNavMeshReady(unitController));
                }
                unitController.LogGroundingState("SpawnPlayer.AfterEnableAgent");
            }

            SeatPlayerOnHouseSpawn(instance);
            StartHouseSpawnRetryIfPending(instance);

            EnsureStartupTestSquad(SpawnedPlayer);
            InitializeSquadControlSwap(SpawnedPlayer);
            ReassertPlayerRoleAfterSquadWiring(SpawnedPlayer);
            RuntimeUiEventSystemUtility.EnsureInteractiveEventSystem();

            // Fallback: ensure the active player's input controller is enabled after spawn wiring.
            // This protects against rare startup-order races where selection logic disables inputs
            // before IsAlive/state flags are fully settled.
            var activeInput = instance.GetComponent<PlayerInputController>();
            if (activeInput != null && !activeInput.enabled)
                activeInput.enabled = true;

            // Apply menu/creator appearance for new games only; load sessions restore from save data later.
            if (!isLoadingSaveSession && (GameManager.Instance == null || !GameManager.Instance.IsLoadingSession))
            {
                var rewarpController = instance.GetComponent<UnitController>();
                var profileJson = PreparePlayerOutfit(instance, avatarRoot);
                _spawnAppearanceStylingService?.StartApplySelectedAppearanceNextFrame(instance, profileJson, avatarRoot,
                    rewarpController);
            }

            if (spawnValidationZombieNearPlayer && !_requestedValidationZombieSpawn)
            {
                _requestedValidationZombieSpawn = true;
                StartCoroutine(SpawnValidationZombieNearPlayer(instance.transform));
            }

            HasFinalizedWorldPlayerSpawn = true;
            LogFocusedSpawnDiagnostics("SpawnPlayer completed", SpawnedPlayer != null ? SpawnedPlayer.transform.position : spawnPosition);
        }

        /// <summary>
        ///     Guarantees the freshly spawned player still reads as <see cref="UnitRole.Player" /> after the squad
        ///     control-swap wiring has run.
        /// </summary>
        /// <remarks>
        ///     The wiring legitimately adds a <c>SquadMember</c> to the player so the roster and control-swap have
        ///     something to bind to. <c>SquadMember.Awake</c> used to demote whatever it was attached to; it no longer
        ///     touches a unit that is already the player, but this re-assert makes the invariant local and checkable
        ///     rather than dependent on that component's behaviour and on Awake ordering. StartupReadinessValidator
        ///     counts units by role, so a demotion here used to abort the whole session and bounce the player back to
        ///     the main menu - too expensive a failure mode to leave resting on ordering alone.
        /// </remarks>
        private void ReassertPlayerRoleAfterSquadWiring(Unit playerUnit)
        {
            if (playerUnit == null) return;
            if (playerUnit.Role == UnitRole.Player) return;

            Debug.LogWarning(
                "[PlayerSpawner] Player unit '" + playerUnit.name + "' had role " + playerUnit.Role +
                " after squad wiring; restoring UnitRole.Player.",
                playerUnit);

            playerUnit.SetRole(UnitRole.Player);
        }

        private void EnsureStartupTestSquad(Unit playerUnit)
        {
            if (WorldStartPopulation.OnlyMainCharacter)
            {
                LogFocusedSpawnDiagnostics(
                    "EnsureStartupTestSquad skipped: world start population is main character only",
                    playerUnit != null ? playerUnit.transform.position : transform.position);
                return;
            }

            if (isLoadingSaveSession || (GameManager.Instance != null && GameManager.Instance.IsLoadingSession))
            {
                LogFocusedSpawnDiagnostics("EnsureStartupTestSquad skipped: loading existing save session", playerUnit != null ? playerUnit.transform.position : transform.position);
                return;
            }

            if (_startupSquadSpawner == null) return;
            if (playerUnit == null) return;

            LogFocusedSpawnDiagnostics("EnsureStartupTestSquad invoked", playerUnit.transform.position);

            if (!TryHasNearbyNavMesh(playerUnit.transform.position))
            {
                if (!_startupSquadSpawnQueuedForNavMesh)
                {
                    _startupSquadSpawnQueuedForNavMesh = true;
                    StartCoroutine(EnsureStartupSquadWhenNavMeshReady(playerUnit));
                }

                LogFocusedSpawnDiagnostics("EnsureStartupTestSquad waiting for NavMesh", playerUnit.transform.position);

                return;
            }

            _startupSquadSpawnQueuedForNavMesh = false;

            var config = BuildStartupSquadConfig();
            if (deferStartupSquadSpawning)
                _startupSquadSpawner.StartEnsureStartupSquadDeferred(playerUnit, config, ResolveStartupSquadSpawnPerFrame());
            else
                _ = _startupSquadSpawner.EnsureStartupSquad(playerUnit, config);

            LogFocusedSpawnDiagnostics(
                "EnsureStartupTestSquad requested spawn (defer=" + deferStartupSquadSpawning + ")",
                playerUnit.transform.position);
        }

        public int EnsureLoadedSaveSquadMembers(int savedSquadCount)
        {
            var requiredMembers = Mathf.Max(0, savedSquadCount);
            if (requiredMembers <= 0) return 0;

            if (!TryResolveLoadBootstrapContext(out var playerUnit, out var unitManager))
            {
                LogFocusedSpawnDiagnostics(
                    "EnsureLoadedSaveSquadMembers skipped: missing player or startup squad spawner");
                return 0;
            }

            const int maxBootstrapAttempts = 3;
            var ensuredCount = BootstrapLoadSquadMembers(playerUnit, unitManager, requiredMembers, maxBootstrapAttempts);

            LogFocusedSpawnDiagnostics(
                "EnsureLoadedSaveSquadMembers requested=" + requiredMembers + ", ensured=" + ensuredCount,
                playerUnit.transform.position);

            if (ensuredCount < requiredMembers)
            {
                Debug.LogWarning(
                    "[PlayerSpawner] EnsureLoadedSaveSquadMembers could not reach required saved squad count. " +
                    "Required=" + requiredMembers + ", ActiveAfterBootstrap=" + ensuredCount + ".",
                    this);
            }

            return ensuredCount;
        }

    }
}
