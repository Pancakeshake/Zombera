#region

using System.Collections.Generic;
using UnityEngine;
using Zombera.AI;
using Zombera.Data;
using Zombera.Debugging.DebugLogging;
using Zombera.Inventory;
using Zombera.Systems;
using Zombera.World;

#endregion

namespace Zombera.Debugging.DebugTools
{
    /// <summary>
    ///     Debug spawn helper module.
    ///     Responsibilities:
    ///     - Expose spawn test entry points
    ///     - Hold prefab references for debug spawning
    ///     - Route spawn requests from keybinds and debug menu
    /// </summary>
    public sealed class SpawnDebugTools : MonoBehaviour, IDebugTool
    {
        [Header("Prefabs")] [SerializeField] private GameObject zombiePrefab;

        [SerializeField] private GameObject survivorPrefab;
        [SerializeField] private GameObject lootContainerPrefab;

        [Header("Systems")] [SerializeField] private ZombieManager zombieManager;

        [SerializeField] private ZombieSpawner zombieSpawner;
        [SerializeField] private LootManager lootManager;
        [SerializeField] private LootSpawner worldLootSpawner;
        [SerializeField] private ZombieType debugZombieType;

        [Header("Spawn Context")] [SerializeField]
        private Transform spawnAnchor;

        [SerializeField] private Transform spawnParent;
        [SerializeField] private bool parentDebugSpawns = true;
        [SerializeField] private float hordeSpawnRadius = 8f;
        [SerializeField] private int defaultHordeSize = 10;

        private readonly List<ZombieType> _configuredZombieTypes = new(16);

        private void OnEnable()
        {
            AutoWireRuntimeReferences();
            DebugManager.Instance?.RegisterDebugTool(this);
        }

        private void OnDisable()
        {
            DebugManager.Instance?.UnregisterDebugTool(this);
        }

        public string ToolName => nameof(SpawnDebugTools);
        public bool IsToolEnabled { get; private set; } = true;

        public void SetToolEnabled(bool isEnabled)
        {
            IsToolEnabled = isEnabled;
        }

        public void SpawnZombie()
        {
            if (!IsToolEnabled) return;

            var spawnPosition = ResolveOffsetPosition(1.5f);
            SpawnZombieOfType(debugZombieType, spawnPosition, true);
        }

        /// <summary>
        ///     Spawns one zombie of every type the scene's <see cref="ZombieManager" /> is configured with, on a
        ///     ring around the spawn origin, so all variants can be compared side by side.
        /// </summary>
        /// <remarks>
        ///     The point is to prove the TYPE-to-prefab wiring, not the spawn budget: ambient spawning rolls a
        ///     weighted type per wave, so a mis-wired variant can take minutes to show up on its own.
        /// </remarks>
        public void SpawnEveryZombieType()
        {
            if (!IsToolEnabled) return;

            AutoWireRuntimeReferences();

            _configuredZombieTypes.Clear();
            var collected = zombieManager != null
                ? zombieManager.CollectConfiguredZombieTypes(_configuredZombieTypes)
                : 0;

            if (collected <= 0)
            {
                DebugLogger.LogWarning(LogCategory.World,
                    "SpawnEveryZombieType() found no configured zombie types on ZombieManager", this);
                return;
            }

            var center = ResolveSpawnOrigin();
            var spawned = 0;
            var count = _configuredZombieTypes.Count;

            for (var i = 0; i < count; i++)
            {
                var angle = Mathf.PI * 2f * i / count;
                var ringRadius = Mathf.Max(1f, hordeSpawnRadius);
                var spawnPosition = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * ringRadius;

                if (SpawnZombieOfType(_configuredZombieTypes[i], spawnPosition, false)) spawned++;
            }

            DebugLogger.Log(LogCategory.World,
                $"SpawnEveryZombieType() completed: {spawned}/{count} spawned", this);
        }

        public void SpawnSurvivor()
        {
            if (!IsToolEnabled) return;

            if (survivorPrefab == null)
            {
                DebugLogger.LogWarning(LogCategory.Squad, "SpawnSurvivor() skipped (missing prefab)", this);
                return;
            }

            var spawnPosition = ResolveOffsetPosition(2f);
            var rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
            var parent = ResolveSpawnParent();

            var survivorObject = parent != null
                ? Instantiate(survivorPrefab, spawnPosition, rotation, parent)
                : Instantiate(survivorPrefab, spawnPosition, rotation);

            if (survivorObject != null) DebugLogger.Log(LogCategory.Squad, "SpawnSurvivor() completed", this);
        }

        public void SpawnLootContainer()
        {
            if (!IsToolEnabled) return;

            var spawnPosition = ResolveOffsetPosition(2.5f);

            if (worldLootSpawner != null)
            {
                worldLootSpawner.SpawnLootAt(spawnPosition);
                DebugLogger.Log(LogCategory.Inventory, "SpawnLootContainer() routed through LootSpawner", this);
                return;
            }

            if (lootContainerPrefab == null)
            {
                DebugLogger.LogWarning(LogCategory.Inventory, "SpawnLootContainer() skipped (missing prefab)", this);
                return;
            }

            var parent = ResolveSpawnParent();
            var rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);

            var lootObject = parent != null
                ? Instantiate(lootContainerPrefab, spawnPosition, rotation, parent)
                : Instantiate(lootContainerPrefab, spawnPosition, rotation);

            if (lootManager != null && lootObject != null && lootObject.TryGetComponent(out LootContainer container))
                lootManager.RegisterContainer(container);

            DebugLogger.Log(LogCategory.Inventory, "SpawnLootContainer() completed", this);
        }

        public void SpawnZombieHorde()
        {
            SpawnZombieHorde(defaultHordeSize);
        }

        public void SpawnZombieHorde(int count)
        {
            if (!IsToolEnabled) return;

            var hordeCount = Mathf.Max(1, count);
            var center = ResolveSpawnOrigin();
            var successCount = 0;

            for (var i = 0; i < hordeCount; i++)
            {
                var offset = Random.insideUnitCircle * Mathf.Max(0.1f, hordeSpawnRadius);
                var spawnPosition = center + new Vector3(offset.x, 0f, offset.y);

                if (SpawnZombieOfType(debugZombieType, spawnPosition, false)) successCount++;
            }

            DebugLogger.Log(LogCategory.World, $"SpawnZombieHorde({hordeCount}) completed: {successCount} spawned",
                this);
        }

        private bool SpawnZombieOfType(ZombieType zombieType, Vector3 spawnPosition, bool logOutcome)
        {
            // Guarded BEFORE the null-cascade below: this method instantiates zombiePrefab when the
            // manager/spawner return null, so a null-only gate would spawn more, not less.
            if (!OutbreakGate.AllowsSpawning)
            {
                OutbreakGate.LogResolvedStateOnce(this);
                return false;
            }

            AutoWireRuntimeReferences();

            ZombieController zombie = null;

            if (zombieManager != null) zombie = zombieManager.SpawnZombie(zombieType, spawnPosition);

            if (zombie == null && zombieSpawner != null)
                zombie = zombieSpawner.SpawnZombie(zombieType, spawnPosition);

            // Only when no pooled spawner exists at all: a raw prefab here would bypass the spawner's body
            // resolution (UMA) and its OutbreakGate, which is the whole point of the two calls above.
            if (zombie == null && zombieSpawner == null && zombiePrefab != null)
            {
                var parent = ResolveSpawnParent();
                var rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);

                var zombieObject = parent != null
                    ? Instantiate(zombiePrefab, spawnPosition, rotation, parent)
                    : Instantiate(zombiePrefab, spawnPosition, rotation);

                zombie = zombieObject != null ? zombieObject.GetComponent<ZombieController>() : null;
                zombie?.Initialize();
            }

            if (!logOutcome) return zombie != null;

            if (zombie != null)
                DebugLogger.Log(LogCategory.World, "SpawnZombie() completed", this);
            else
                DebugLogger.LogWarning(LogCategory.World,
                    "SpawnZombie() failed (no manager/spawner/prefab path succeeded)", this);

            return zombie != null;
        }

        private void AutoWireRuntimeReferences()
        {
            if (zombieManager == null) zombieManager = FindFirstObjectByType<ZombieManager>();

            if (zombieSpawner == null) zombieSpawner = FindFirstObjectByType<ZombieSpawner>();

            if (lootManager == null) lootManager = FindFirstObjectByType<LootManager>();

            if (worldLootSpawner == null) worldLootSpawner = FindFirstObjectByType<LootSpawner>();
        }

        private Vector3 ResolveSpawnOrigin()
        {
            return spawnAnchor != null ? spawnAnchor.position : transform.position;
        }

        private Vector3 ResolveOffsetPosition(float radius)
        {
            var origin = ResolveSpawnOrigin();
            var offset = Random.insideUnitCircle * Mathf.Max(0f, radius);
            return origin + new Vector3(offset.x, 0f, offset.y);
        }

        private Transform ResolveSpawnParent()
        {
            if (!parentDebugSpawns) return null;

            return spawnParent != null ? spawnParent : transform;
        }
    }
}