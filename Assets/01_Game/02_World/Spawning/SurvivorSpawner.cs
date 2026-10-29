#region

using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Serialization;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Systems;
using Zombera.World.Regions;
using Zombera.World.Simulation;

#endregion

namespace Zombera.World.Spawning
{
    /// <summary>
    ///     Region materialization bridge for survivors.
    /// </summary>
    public sealed class SurvivorSpawner : MonoBehaviour
    {
        [Header("Runtime Spawn Source")] [SerializeField]
        private SurvivorController survivorPrefab;

        [SerializeField] private Transform runtimeParent;

        [Header("Pooling")] [SerializeField] private bool usePooling = true;

        [SerializeField] private int initialPoolSize = 16;

        [Header("Limits")] [SerializeField] private int maxRuntimeSurvivorsPerRegion = 48;

        [Header("Appearance Variants")] [SerializeField]
        [FormerlySerializedAs("randomizeUmaVisualsOnSpawn")]
        private bool randomizeVisualVariantsOnSpawn = true;

        [Header("Debug")] [SerializeField] private bool logSpawnActions;

        /// <summary>
        ///     Binds the prefab this spawner instantiates, and then prewarms the pool.
        /// </summary>
        /// <remarks>
        ///     WITHOUT THIS THE SPAWNER IS SILENTLY INERT. <see cref="SpawnSingle" /> and the pool prewarm
        ///     both start with <c>if (survivorPrefab == null) return;</c> and neither logs, so an unbound
        ///     spawner produces no survivors, no error and no warning. Private <c>[SerializeField]</c> fields
        ///     cannot be assigned from runtime code because <c>SerializedObject</c> is editor-only, so the
        ///     runtime provisioner needs this entry point.
        ///     <para>
        ///         WHY THE PREWARM HAS TO HAPPEN HERE. <see cref="Awake" /> already calls
        ///         <see cref="PrewarmPool" />, but a runtime <c>AddComponent</c> runs <c>Awake</c> BEFORE the
        ///         provisioner can call this method, so at that moment <c>survivorPrefab</c> is still null and the
        ///         prewarm returns immediately - measured in the Phase 2 run as <c>_survivorPool = count=0</c>.
        ///         The first materialisation then paid 16 full instantiations inside one frame. Binding is the
        ///         first moment a prefab exists, so it is the earliest correct place to prewarm.
        ///     </para>
        ///     <para>
        ///         Idempotent: <see cref="PrewarmPool" /> loops <c>while (_survivorPool.Count &lt; count)</c>, so a
        ///         repeat bind with the same pool size instantiates nothing.
        ///     </para>
        ///     <para>
        ///         WHEN THE WORLD START IS MAIN-CHARACTER-ONLY THE PREWARM IS DEFERRED, NOT PAID. If the owning
        ///         <see cref="PlayerSpawner" /> does not exist yet (the provisioner creates this graph first) the
        ///         count is remembered and <see cref="Start" /> retries once, once the spawner has published.
        ///     </para>
        /// </remarks>
        public void BindPrefab(SurvivorController prefab)
        {
            survivorPrefab = prefab;

            if (!usePooling) return;

            if (!TryPublishWorldStartPopulation(false))
            {
                // The runtime provisioner creates this spawner BEFORE it creates a missing PlayerSpawner, so the
                // owner of the setting does not exist yet. Do not prewarm on a guess: ask again from Start, by
                // which time the spawner exists and has published.
                _deferredPoolPrewarmCount = initialPoolSize;
                return;
            }

            PrewarmPool(initialPoolSize);
        }

        private readonly Queue<SurvivorController> _survivorPool = new();
        private GameObject _poolRoot;

        private PlayerSpawner _worldStartPopulationSource;
        private bool _worldStartPopulationLookupAttempted;
        private bool _worldStartPopulationLookupRetried;
        private bool _loggedMainCharacterOnlySkip;
        private int _deferredPoolPrewarmCount;

        private void Awake()
        {
            if (usePooling) PrewarmPool(initialPoolSize);
        }

        private void Start()
        {
            if (_deferredPoolPrewarmCount <= 0) return;

            var count = _deferredPoolPrewarmCount;
            _deferredPoolPrewarmCount = 0;

            TryPublishWorldStartPopulation(true);
            PrewarmPool(count);
        }

        /// <summary>
        ///     Resolves the <see cref="PlayerSpawner" /> that owns the world-start decision at most twice (once here,
        ///     once as a retry from <see cref="Start" />) and publishes through it.
        /// </summary>
        /// <returns>True when the owner was found and the decision is published.</returns>
        /// <remarks>
        ///     The published static is the answer the spawner reads; the lookup exists because a runtime-provisioned
        ///     spawner graph can be created before the spawner that owns the setting, and this is the earliest
        ///     consumer that must know whether to prewarm its pool. It is never called per frame or per spawn, and
        ///     the result is cached, so the scene-wide search this needs happens at most once per session.
        /// </remarks>
        private bool TryPublishWorldStartPopulation(bool retry)
        {
            if (_worldStartPopulationSource != null)
            {
                _worldStartPopulationSource.PublishWorldStartPopulation();
                return true;
            }

            if (_worldStartPopulationLookupAttempted && (!retry || _worldStartPopulationLookupRetried)) return false;

            _worldStartPopulationLookupAttempted = true;

            if (retry) _worldStartPopulationLookupRetried = true;

            _worldStartPopulationSource = FindFirstObjectByType<PlayerSpawner>();

            if (_worldStartPopulationSource == null) return false;

            _worldStartPopulationSource.PublishWorldStartPopulation();
            return true;
        }

        private void LogMainCharacterOnlySkipOnce()
        {
            if (_loggedMainCharacterOnlySkip) return;

            _loggedMainCharacterOnlySkip = true;
            Debug.Log(
                "[SurvivorSpawner] World start population is main character only: region survivor spawning and " +
                "pool prewarm are skipped. Runtime recruitment is unaffected.",
                this);
        }

        public void SpawnForRegion(Region region, List<SurvivorGroup> groups, List<SurvivorController> runtimeBuffer)
        {
            if (region == null || runtimeBuffer == null) return;

            TryPublishWorldStartPopulation(false);

            if (WorldStartPopulation.OnlyMainCharacter)
            {
                LogMainCharacterOnlySkipOnce();
                return;
            }

            var desiredCount = groups?
                .Where(group => group != null)
                .Sum(group => Mathf.Max(0, group.memberCount)) ?? 0;

            var targetCount = Mathf.Clamp(desiredCount, 0, Mathf.Max(0, maxRuntimeSurvivorsPerRegion));

            while (runtimeBuffer.Count < targetCount)
            {
                var survivor = SpawnSingle(GetRandomPointInBounds(region.bounds));

                if (survivor == null) break;

                runtimeBuffer.Add(survivor);
            }

            for (var i = runtimeBuffer.Count - 1; i >= targetCount; i--)
            {
                ReturnToPool(runtimeBuffer[i]);
                runtimeBuffer.RemoveAt(i);
            }

            if (logSpawnActions)
                Debug.Log($"[SurvivorSpawner] Region {region.regionId} materialized {runtimeBuffer.Count} survivors.",
                    this);
        }

        public void ConvertRegionRuntimeToData(Region region)
        {
            if (region == null) return;

            var aliveCount = 0;
            var weightedCenter = Vector3.zero;

            for (var i = region.RuntimeSurvivors.Count - 1; i >= 0; i--)
            {
                var survivor = region.RuntimeSurvivors[i];

                if (survivor == null) continue;

                var alive = true;
                var health = survivor.GetComponent<UnitHealth>();

                if (health != null) alive = !health.IsDead;

                if (alive)
                {
                    aliveCount++;
                    weightedCenter += survivor.transform.position;
                }

                ReturnToPool(survivor);
            }

            region.survivorGroups.Clear();

            if (aliveCount <= 0)
            {
                if (logSpawnActions)
                    Debug.Log(
                        $"[SurvivorSpawner] Region {region.regionId} de-materialized to {aliveCount} abstract survivors.",
                        this);
                return;
            }

            var center = weightedCenter / aliveCount;

            region.survivorGroups.Add(new SurvivorGroup
            {
                groupId = 0,
                regionId = region.regionId,
                memberCount = aliveCount,
                supplies = Mathf.Clamp01(region.lootLevel),
                worldPosition = center
            });

            if (logSpawnActions)
                Debug.Log(
                    $"[SurvivorSpawner] Region {region.regionId} de-materialized to {aliveCount} abstract survivors.",
                    this);
        }

        private void PrewarmPool(int count)
        {
            if (survivorPrefab == null || count <= 0) return;

            if (WorldStartPopulation.OnlyMainCharacter)
            {
                LogMainCharacterOnlySkipOnce();
                return;
            }

            while (_survivorPool.Count < count)
            {
                var survivor = Instantiate(survivorPrefab, ResolvePoolRoot());
                survivor.gameObject.SetActive(false);
                _survivorPool.Enqueue(survivor);
            }
        }

        /// <summary>
        ///     Inactive parent for pooled clones. A prefab's enabled NavMeshAgent only creates itself on
        ///     activation, so instantiating under an inactive root keeps the 16-clone prewarm from warning
        ///     against a world whose NavMesh does not exist yet.
        /// </summary>
        private Transform ResolvePoolRoot()
        {
            if (_poolRoot != null) return _poolRoot.transform;

            _poolRoot = new GameObject("SurvivorPool");
            _poolRoot.transform.SetParent(transform, false);
            _poolRoot.SetActive(false);
            return _poolRoot.transform;
        }

        private SurvivorController SpawnSingle(Vector3 position)
        {
            var survivor = GetOrCreateSurvivor();

            if (survivor == null) return null;

            survivor.gameObject.SetActive(false);

            var controller = survivor.GetComponent<UnitController>();
            if (controller != null) controller.HoldAgentBeforeActivation();

            survivor.transform.SetPositionAndRotation(position, Quaternion.identity);
            survivor.transform.SetParent(runtimeParent != null ? runtimeParent : transform);
            survivor.gameObject.SetActive(true);

            // Activation is where the clone's Awake/OnEnable finally run, and they can leave the prefab
            // agent enabled; re-run the hold decision now that every activation callback has finished.
            if (controller != null) controller.ConfirmAgentHoldAfterActivation();

            if (randomizeVisualVariantsOnSpawn) ApplyRandomizedVisualVariant(survivor.gameObject);

            var health = survivor.GetComponent<UnitHealth>();
            health?.ResetHealthToMax();

            return survivor;
        }

        private SurvivorController GetOrCreateSurvivor()
        {
            if (usePooling && _survivorPool.Count > 0) return _survivorPool.Dequeue();

            return survivorPrefab == null
                ? null
                : Instantiate(survivorPrefab, ResolvePoolRoot());
        }

        private void ReturnToPool(SurvivorController survivor)
        {
            if (survivor == null) return;

            if (!usePooling)
            {
                Destroy(survivor.gameObject);
                return;
            }

            survivor.gameObject.SetActive(false);
            survivor.transform.SetParent(ResolvePoolRoot(), false);
            _survivorPool.Enqueue(survivor);
        }

        private static Vector3 GetRandomPointInBounds(Bounds bounds)
        {
            return new Vector3(
                Random.Range(bounds.min.x, bounds.max.x),
                bounds.center.y,
                Random.Range(bounds.min.z, bounds.max.z));
        }

        private static void ApplyRandomizedVisualVariant(GameObject survivorObject)
        {
            if (survivorObject == null) return;

            var visualSpawner = survivorObject.GetComponent<NpcAppearanceVariantSpawner>();
            if (visualSpawner == null) visualSpawner = survivorObject.AddComponent<NpcAppearanceVariantSpawner>();

            visualSpawner.ApplyRandomAppearanceNow(true);
        }
    }
}