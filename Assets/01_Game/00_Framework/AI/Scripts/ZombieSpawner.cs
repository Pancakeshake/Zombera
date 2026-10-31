#region

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Data;
using Zombera.Systems;
using Random = UnityEngine.Random;

#endregion

namespace Zombera.AI
{
    /// <summary>
    ///     Handles runtime pooling and spawning of zombie entities.
    ///     Provides performance-optimized prewarming and reuse of zombie controllers.
    /// </summary>
    /// <remarks>
    ///     SPAWNING IS TYPE-DRIVEN. <see cref="SpawnZombie" /> resolves the prefab for the requested
    ///     <see cref="ZombieType" /> and pools instances PER PREFAB.
    ///
    ///     WHY POOLS ARE PER PREFAB. A single pool was invisible while every zombie shared one prefab: with
    ///     several, the first pooled civilian would be handed back out on a request for a juggernaut. Each
    ///     instance therefore records the prefab it came from and returns to that prefab's own queue.
    ///
    ///     WHICH PREFAB A TYPE GETS, highest priority first:
    ///     <list type="number">
    ///         <item><see cref="zombieTypePrefabOverrides" /> - an explicit per-scene mapping.</item>
    ///         <item>The prefab authored on the <see cref="ZombieType" /> asset itself.</item>
    ///         <item><see cref="zombiePrefab" /> - this spawner's default, also used for typeless spawns.</item>
    ///     </list>
    ///
    ///     The type also carries tuning (health, move speed, AI tick interval, perception), applied on spawn
    ///     so choosing a type is not only a choice of model.
    /// </remarks>
    public sealed partial class ZombieSpawner : MonoBehaviour
    {
        /// <summary>Maps a zombie type onto the prefab that represents it, for one scene.</summary>
        [Serializable]
        public sealed class ZombieTypePrefabOverride
        {
            public ZombieType zombieType;
            public ZombieController prefab;
        }

        /// <summary>Instance-to-prefab bookkeeping is only swept once it grows past this size.</summary>
        private const int PruneThreshold = 128;

        [Header("Settings")]
        [Tooltip("Default prefab: used for typeless spawns, and for any type with no prefab of its own.")]
        [SerializeField] private ZombieController zombiePrefab;

        [Tooltip("Optional per-scene type overrides. These win over the prefab authored on the ZombieType asset.")]
        [SerializeField] private List<ZombieTypePrefabOverride> zombieTypePrefabOverrides = new();

        [SerializeField] private Transform poolParent;
        [SerializeField] private bool autoInitializeOnSpawn = true;

        [Tooltip("Applies the type's health, move speed, AI tick interval and perception to every spawn.")]
        [SerializeField] private bool applyZombieTypeTuning = true;

        [Tooltip("Logs one summary line on the first spawn, naming the prefab the requested type resolved to.")]
        [SerializeField] private bool logTypeResolution = true;

        // One queue per prefab. Pooling across variants would hand out the wrong model.
        private readonly Dictionary<ZombieController, Queue<ZombieController>> _poolsByPrefab = new();

        // The prefab each instance came from. A fact about the instance, kept for as long as it exists.
        private readonly Dictionary<ZombieController, ZombieController> _sourcePrefabByInstance = new();

        // Membership guard so a double return cannot enqueue the same instance twice.
        private readonly HashSet<ZombieController> _pooledInstances = new();

        // The prefab authored on a ZombieType asset, resolved once per type (GetComponent is not free).
        private readonly Dictionary<ZombieType, ZombieController> _authoredTypePrefabs = new();

        private readonly HashSet<ZombieType> _missingControllerLogged = new();
        private readonly List<ZombieController> _pruneBuffer = new();

        private Dictionary<ZombieType, ZombieController> _overrideLookup;
        private int _overrideLookupCount = -1;
        private bool _loggedTypeResolution;

        /// <summary>
        /// Sets the default prefab, used for typeless spawns and for any type with no prefab of its own.
        /// </summary>
        public void SetZombiePrefab(ZombieController prefab)
        {
            zombiePrefab = prefab;
        }

        /// <summary>
        /// Spawns a zombie of the specified type at the given position, reusing a pooled instance of that
        /// type's prefab when one is available and instantiating a new one otherwise.
        /// </summary>
        public ZombieController SpawnZombie(ZombieType zombieType, Vector3 position)
        {
            // Backstop for callers that have no outbreak guard of their own. Returning null here is safe
            // only because every caller that would cascade on null instantiates from its own prefab - and
            // those entry points (debug tools, region materializer, save load) are gated too.
            if (!OutbreakGate.AllowsSpawning)
            {
                OutbreakGate.LogResolvedStateOnce(this);
                return null;
            }

            var prefab = ResolvePrefabForType(zombieType);
            return SpawnResolved(prefab, zombieType, position, null);
        }

        /// <summary>
        /// Spawns one zombie from an already-resolved prefab. A null <paramref name="yawDegrees" /> keeps the
        /// historical random yaw; callers that resolve a facing pass it in.
        /// </summary>
        private ZombieController SpawnResolved(
            ZombieController prefab,
            ZombieType zombieType,
            Vector3 position,
            float? yawDegrees)
        {
            // Every spawn path ends here (SpawnZombie, SpawnZombieFromPrefab for turns and save loads), so the
            // outbreak backstop lives here too; SpawnZombie keeps its own early check to skip prefab resolution.
            if (!OutbreakGate.AllowsSpawning)
            {
                OutbreakGate.LogResolvedStateOnce(this);
                return null;
            }

            if (prefab == null)
            {
                Debug.LogError(
                    "[ZombieSpawner] Cannot spawn zombie: no prefab is wired. Assign one on the ZombieType asset, " +
                    "add a type override on this spawner, or set the default zombie prefab.", this);
                return null;
            }

            // NO SPAWN INSIDE AN OWNED HOUSE (F11). Returning null makes the population layer retry
            // elsewhere later; a spawn is never moved, because moving it would still be a spawn the
            // player never asked for next to their walls.
            if (IsOwnedHouseExcluded(position)) return null;

            var zombie = TakeFromPool(prefab);

            if (zombie == null) zombie = CreateInstance(prefab);

            // A pooled instance must not keep the previous occupant's population id. Reset it before the
            // caller (e.g. a death turn) can set the new one.
            if (zombie.TryGetComponent(out PopulationPersonId identity)) identity.Value = -1;

            LogTypeResolutionOnce(zombieType, prefab);

            // Use the shared NavMesh-safe placement helper instead of direct transform move. While the
            // session NavMesh is still loading the clone is kept with its agent disabled (activating an
            // enabled agent now floods the console and the preload retries it per tile); it is placed on
            // the readiness edge instead.
            var agent = zombie.GetComponent<UnityEngine.AI.NavMeshAgent>();
            var heldForRuntimeNavMesh = UnitNavUtils.HoldAgentUntilRuntimeNavMeshReady(agent);
            if (heldForRuntimeNavMesh) zombie.transform.position = position;
            else UnitNavUtils.PlaceUnitOnNavMesh(zombie.gameObject, position, 8f);

            zombie.transform.rotation = Quaternion.Euler(0f, yawDegrees ?? Random.Range(0f, 360f), 0f);
            zombie.gameObject.SetActive(true);

            if (heldForRuntimeNavMesh)
                UnitNavUtils.RunWhenRuntimeNavMeshReady(() =>
                {
                    if (zombie == null || !zombie.gameObject.activeInHierarchy) return;
                    UnitNavUtils.PlaceUnitOnNavMesh(zombie.gameObject, zombie.transform.position, 8f);
                });

            // Applied BEFORE Initialize so the spawn starts from the type's health rather than the prefab's,
            // and so Initialize's own ResetHealthToMax lands on the type's value instead of overwriting it.
            if (applyZombieTypeTuning) ApplyZombieTypeTuning(zombie, zombieType);

            if (autoInitializeOnSpawn) zombie.Initialize();

            // Lets ZombieManager (and any other listener) track zombies spawned by
            // callers that bypass it (e.g. region materialization).
            CoreEventBus.PublishGlobal(new ZombieSpawnedEvent
            {
                ZombieTypeId = zombieType != null ? zombieType.name : null,
                Position = zombie.transform.position,
                Zombie = zombie.gameObject
            });

            return zombie;
        }

        /// <summary>
        /// Resolves the prefab that represents <paramref name="zombieType" />: scene override, then the
        /// prefab authored on the type asset, then this spawner's default. Null when nothing is wired.
        /// </summary>
        public ZombieController ResolvePrefabForType(ZombieType zombieType)
        {
            // Typeless spawns take this path too: the UMA pick does not depend on the type.
            if (TryResolveUmaBodyForType(zombieType, out var umaPrefab)) return umaPrefab;

            if (zombieType == null) return zombiePrefab;

            var overridePrefab = ResolveOverridePrefab(zombieType);
            if (overridePrefab != null) return overridePrefab;

            var authoredPrefab = ResolveAuthoredTypePrefab(zombieType);
            return authoredPrefab != null ? authoredPrefab : zombiePrefab;
        }

        /// <summary>
        /// Returns a zombie controller to its own prefab's pool for reuse. Instances this spawner did not
        /// create, and instances with no resolvable prefab, are destroyed rather than pooled.
        /// </summary>
        public void ReturnToPool(ZombieController zombie)
        {
            if (zombie == null) return;

            ZombieReturnedToPool?.Invoke(zombie);

            zombie.SetActive(false);
            zombie.gameObject.SetActive(false);
            zombie.transform.SetParent(poolParent != null ? poolParent : transform);

            var sourcePrefab = ResolveSourcePrefab(zombie);
            if (sourcePrefab == null)
            {
                ReleaseInstance(zombie);
                Destroy(zombie.gameObject);
                return;
            }

            // HashSet membership keeps pool returns O(1) instead of O(n) Queue.Contains.
            if (!_pooledInstances.Add(zombie)) return;

            GetOrCreatePool(sourcePrefab).Enqueue(zombie);
            PruneDestroyedInstances();
        }

        /// <summary>
        /// Incremental prewarm step for the default prefab. Returns true when the target count is reached.
        /// </summary>
        /// <remarks>
        ///     Kept for the default-prefab path. ZombieManager splits its loading-screen target across the
        ///     prefabs ambient waves can resolve to and drives each one through
        ///     <see cref="PrewarmPrefabPoolStep" />, so a typed wave does not start from an empty pool.
        /// </remarks>
        public bool PrewarmPoolStep(int targetCount, int stepCount)
        {
            // Gated: report DONE (true). ZombieManager.RuntimeGateway's deferred prewarm is a
            // `while (!_runtimeSpawnerPrewarmed)` loop, so a false here would spin until shutdown.
            if (!OutbreakGate.AllowsSpawning)
            {
                OutbreakGate.LogResolvedStateOnce(this);
                return true;
            }

            return PrewarmPrefabPoolStep(zombiePrefab, targetCount, stepCount);
        }

        /// <summary>
        /// Incremental prewarm step for one prefab's pool. Returns true when that pool holds the target count.
        /// </summary>
        public bool PrewarmPrefabPoolStep(ZombieController prefab, int targetCount, int stepCount)
        {
            // Same contract as PrewarmPoolStep: while the outbreak is gated report done instead of
            // instantiating. The per-prefab wave plan drives this directly, so the guard cannot live
            // only in the default-prefab wrapper.
            if (!OutbreakGate.AllowsSpawning)
            {
                OutbreakGate.LogResolvedStateOnce(this);
                return true;
            }

            if (prefab == null) return true;

            var pool = GetOrCreatePool(prefab);
            var target = Mathf.Max(0, targetCount);
            var budget = Mathf.Max(0, stepCount);
            var spawnedThisStep = 0;

            while (pool.Count < target && spawnedThisStep < budget)
            {
                var zombie = CreateInstance(prefab);
                zombie.gameObject.SetActive(false);
                _pooledInstances.Add(zombie);
                pool.Enqueue(zombie);
                spawnedThisStep++;
            }

            return pool.Count >= target;
        }

        /// <summary>
        /// Number of instances currently sitting in <paramref name="prefab" />'s pool. Diagnostic only.
        /// </summary>
        public int GetPooledCount(ZombieController prefab)
        {
            if (prefab == null) return 0;

            return _poolsByPrefab.TryGetValue(prefab, out var pool) ? pool.Count : 0;
        }

        // ── Prefab resolution ─────────────────────────────────────────────────

        private ZombieController ResolveOverridePrefab(ZombieType zombieType)
        {
            if (zombieTypePrefabOverrides == null || zombieTypePrefabOverrides.Count == 0) return null;

            // Rebuilt when the list size changes, so an Inspector edit during play is picked up.
            if (_overrideLookup == null || _overrideLookupCount != zombieTypePrefabOverrides.Count)
            {
                _overrideLookup = BuildOverrideLookup();
                _overrideLookupCount = zombieTypePrefabOverrides.Count;
            }

            return _overrideLookup.TryGetValue(zombieType, out var prefab) ? prefab : null;
        }

        private Dictionary<ZombieType, ZombieController> BuildOverrideLookup()
        {
            var lookup = new Dictionary<ZombieType, ZombieController>(zombieTypePrefabOverrides.Count);

            for (var i = 0; i < zombieTypePrefabOverrides.Count; i++)
            {
                var entry = zombieTypePrefabOverrides[i];
                if (entry?.zombieType == null || entry.prefab == null) continue;

                // First entry wins, so a duplicate added at the bottom cannot silently shadow the top.
                if (!lookup.ContainsKey(entry.zombieType)) lookup[entry.zombieType] = entry.prefab;
            }

            return lookup;
        }

        private ZombieController ResolveAuthoredTypePrefab(ZombieType zombieType)
        {
            if (_authoredTypePrefabs.TryGetValue(zombieType, out var cached)) return cached;

            var authoredRoot = zombieType.prefab;
            if (authoredRoot == null) return null;

            if (!authoredRoot.TryGetComponent(out ZombieController controller))
            {
                LogMissingControllerOnce(zombieType, authoredRoot);
                return null;
            }

            _authoredTypePrefabs[zombieType] = controller;
            return controller;
        }

        private void LogMissingControllerOnce(ZombieType zombieType, GameObject authoredRoot)
        {
            if (!_missingControllerLogged.Add(zombieType)) return;

            Debug.LogWarning(
                $"[ZombieSpawner] ZombieType '{zombieType.name}' points at '{authoredRoot.name}', which carries no " +
                "ZombieController. Falling back to the default zombie prefab for this type.", this);
        }

        private ZombieController ResolveSourcePrefab(ZombieController zombie)
        {
            if (_sourcePrefabByInstance.TryGetValue(zombie, out var prefab) && prefab != null) return prefab;

            return zombiePrefab;
        }

        // ── Pool ──────────────────────────────────────────────────────────────

        private ZombieController CreateInstance(ZombieController prefab)
        {
            var zombie = Instantiate(prefab, poolParent != null ? poolParent : transform);
            zombie.gameObject.SetActive(false);
            _sourcePrefabByInstance[zombie] = prefab;
            return zombie;
        }

        private ZombieController TakeFromPool(ZombieController prefab)
        {
            var pool = GetOrCreatePool(prefab);

            while (pool.Count > 0)
            {
                var zombie = pool.Dequeue();
                if (zombie == null) continue;

                _pooledInstances.Remove(zombie);
                return zombie;
            }

            return null;
        }

        private Queue<ZombieController> GetOrCreatePool(ZombieController prefab)
        {
            if (_poolsByPrefab.TryGetValue(prefab, out var pool)) return pool;

            pool = new Queue<ZombieController>();
            _poolsByPrefab[prefab] = pool;
            return pool;
        }

        private void ReleaseInstance(ZombieController zombie)
        {
            _pooledInstances.Remove(zombie);
            _sourcePrefabByInstance.Remove(zombie);
        }

        /// <summary>
        /// Drops bookkeeping for instances destroyed without being returned, so the maps cannot grow for the
        /// lifetime of the session. Only runs once the maps are large enough to be worth a sweep.
        /// </summary>
        private void PruneDestroyedInstances()
        {
            if (_sourcePrefabByInstance.Count < PruneThreshold) return;

            _pruneBuffer.Clear();

            foreach (var pair in _sourcePrefabByInstance)
                if (pair.Key == null) _pruneBuffer.Add(pair.Key);

            for (var i = 0; i < _pruneBuffer.Count; i++)
            {
                var destroyed = _pruneBuffer[i];
                _sourcePrefabByInstance.Remove(destroyed);
                _pooledInstances.Remove(destroyed);
            }

            _pruneBuffer.Clear();
        }

        // ── Type tuning ───────────────────────────────────────────────────────

        private static void ApplyZombieTypeTuning(ZombieController zombie, ZombieType zombieType)
        {
            if (zombieType == null) return;

            var health = zombie.Health;
            if (health != null && zombieType.baseHealth > 0f) health.SetMaxHealth(zombieType.baseHealth, true);

            // SetMoveSpeed propagates to the NavMeshAgent through UnitController.ApplyEffectiveMoveSpeed,
            // so writing the agent directly here would be overwritten on the next speed refresh.
            var controller = zombie.Controller;
            if (controller != null && zombieType.moveSpeed > 0f) controller.SetMoveSpeed(zombieType.moveSpeed);

            var tickInterval = ResolveAiTickInterval(zombieType);
            if (tickInterval > 0f) zombie.SetAITickInterval(tickInterval);

            if (zombieType.perceptionRadius > 0f) zombie.SetDetectionRange(zombieType.perceptionRadius);
        }

        private static float ResolveAiTickInterval(ZombieType zombieType)
        {
            if (zombieType.defaultAiTickInterval <= 0f) return 0f;

            // Aggression shortens the interval: the field documents >1 as faster reactions.
            var aggression = zombieType.aggressionMultiplier > 0f ? zombieType.aggressionMultiplier : 1f;
            return zombieType.defaultAiTickInterval / Mathf.Max(0.1f, aggression);
        }

        // ── Diagnostics ───────────────────────────────────────────────────────

        /// <summary>
        /// Logs the first resolved spawn once per spawner. "Every zombie looks the same" is otherwise
        /// indistinguishable from "the type list only ever rolls one type", and this names which it is.
        /// </summary>
        private void LogTypeResolutionOnce(ZombieType zombieType, ZombieController prefab)
        {
            if (!logTypeResolution || _loggedTypeResolution) return;

            _loggedTypeResolution = true;

            var typeLabel = zombieType != null ? zombieType.name : "(none - default prefab)";
            var source = ResolveResolutionSource(zombieType);
            var overrideCount = _overrideLookup != null ? _overrideLookup.Count : 0;

            Debug.Log(
                $"[ZombieSpawner] First spawn: type '{typeLabel}' -> prefab '{prefab.name}' (via {source}). " +
                $"Scene type overrides wired: {overrideCount} of " +
                $"{zombieTypePrefabOverrides?.Count ?? 0}; every other type uses the prefab authored on its " +
                "ZombieType asset, falling back to the default zombie prefab.", this);
        }

        private string ResolveResolutionSource(ZombieType zombieType)
        {
            if (zombieType == null) return "spawner default";

            if (ResolveOverridePrefab(zombieType) != null) return "scene override";

            return ResolveAuthoredTypePrefab(zombieType) != null ? "ZombieType asset" : "spawner default";
        }
    }
}
