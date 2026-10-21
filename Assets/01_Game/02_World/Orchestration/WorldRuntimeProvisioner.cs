using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.AI;
using Zombera.Characters;
using Zombera.Systems;
using Zombera.World;
using Zombera.World.Regions;
using Zombera.World.Simulation;
using Zombera.World.Spawning;

namespace Zombera.Core
{
    /// <summary>
    ///     Find-or-create provisioning of the world runtime systems for a world scene.
    ///     Extracted from GameManager so it stays a thin state machine. Idempotent: existing
    ///     scene-wired components are always preferred over runtime-created ones.
    /// </summary>
    internal static class WorldRuntimeProvisioner
    {
        private const string RuntimeRootName = "RuntimeWorldSystems";

        /// <summary>Ensures all world runtime systems exist in the given (already validated) world scene.</summary>
        public static void EnsureWorldRuntimeComponentsPresent(Scene activeScene)
        {
            GameObject runtimeRoot = null;

            _ = FindOrCreateWorldComponent<WorldManager>(ref runtimeRoot);
            _ = FindOrCreateWorldComponent<RegionSystem>(ref runtimeRoot);
            _ = FindOrCreateWorldComponent<ChunkLoader>(ref runtimeRoot);
            _ = FindOrCreateWorldComponent<ChunkGenerator>(ref runtimeRoot);
            _ = FindOrCreateWorldComponent<ChunkCache>(ref runtimeRoot);
            _ = FindOrCreateWorldComponent<MapSpawner>(ref runtimeRoot);
            _ = FindOrCreateWorldComponent<LootSpawner>(ref runtimeRoot);
            _ = FindOrCreateWorldComponent<WorldEventSystem>(ref runtimeRoot);
            var simulationManager = FindOrCreateWorldComponent<WorldSimulationManager>(ref runtimeRoot);

            // AITickManager is what ZombieController hunts for on a one-second timer and, before this line
            // existed, could never find: it was in no scene and nothing created it. Every zombie therefore
            // paid a failed scene-wide FindFirstObjectByType over the 1.78 GB World scene ONCE PER SECOND for
            // the whole session, and separately re-paid it on every spawn - measured at 8.2 ms per
            // ZombieController.OnEnable. Creating it both removes that search and turns on the frame-spreading
            // AI tick budget (ticksPerFrame) that ZombieController was already written to defer to.
            //
            // Unlike RegionManager, this component is safe to create blind: 'ticksPerFrame' is its only field
            // and it has no serialized references that an AddComponent would leave null.
            _ = FindOrCreateWorldComponent<AITickManager>(ref runtimeRoot);

            // Fence proxying is one component for the whole world rather than a marker on every
            // piece, because 51,510 pieces carrying a script to discover themselves would cost
            // exactly what the system exists to save. Safe to create blind for the same reason
            // AITickManager is: every field is a primitive or discovered at runtime, so
            // AddComponent cannot leave a serialized reference null.
            _ = FindOrCreateWorldComponent<FenceProxyManager>(ref runtimeRoot);

            _ = FindOrCreateWorldComponent<ZombieManager>(ref runtimeRoot);

            ProvisionRegionSimulation(simulationManager, ref runtimeRoot);

            EnsureSceneLevelPlayerSpawner(activeScene, ref runtimeRoot);
        }

        /// <summary>
        ///     Creates the region/civilian simulation graph for the world session and binds it to the simulation
        ///     manager.
        /// </summary>
        /// <remarks>
        ///     WHY THE GRAPH IS CREATED AS A WHOLE. <see cref="RegionManager" /> is only safe to create together
        ///     with its two materialisers: its references are private <c>[SerializeField]</c> values, every hop
        ///     below them is null-conditional, and a RegionManager created alone does nothing at all - no
        ///     materialisation, no error, no log. That is exactly why this provisioner used to skip it. Created as
        ///     a graph and bound through <see cref="RegionManager.BindMaterializers" />, it is safe.
        ///     <para>
        ///         <see cref="SurvivorManager" /> and <see cref="HordeManager" /> existed in NO scene and nothing
        ///         created them, so the abstract simulation those two own never ran either. Both carry only
        ///         primitives and collection seeds, so unlike RegionManager they are safe to create blind.
        ///     </para>
        /// </remarks>
        private static void ProvisionRegionSimulation(WorldSimulationManager simulationManager,
            ref GameObject runtimeRoot)
        {
            var zombieMaterializer = FindOrCreateWorldComponent<RegionZombieMaterializer>(ref runtimeRoot);
            var survivorSpawner = FindOrCreateWorldComponent<SurvivorSpawner>(ref runtimeRoot);
            var regionManager = FindOrCreateWorldComponent<RegionManager>(ref runtimeRoot);
            var survivorManager = FindOrCreateWorldComponent<SurvivorManager>(ref runtimeRoot);
            var hordeManager = FindOrCreateWorldComponent<HordeManager>(ref runtimeRoot);

            if (regionManager == null) return;

            regionManager.BindMaterializers(zombieMaterializer, survivorSpawner);
            BindRegionPrefabs(zombieMaterializer, survivorSpawner);

            simulationManager?.BindRegionManager(regionManager);
            simulationManager?.BindSurvivorManager(survivorManager);
            simulationManager?.BindHordeManager(hordeManager);
        }

        /// <summary>
        ///     Gives the two materialisers their prefabs from the Resources catalog.
        /// </summary>
        /// <remarks>
        ///     A runtime component cannot reach <c>AssetDatabase</c>, and the Boot-authored copies that DO hold
        ///     those references are destroyed with Boot.unity. <see cref="RegionRuntimeCatalog" /> documents why
        ///     Resources was chosen over addressables or moving the prefab. A missing catalog is reported rather
        ///     than swallowed, because the failure it causes - two silently inert spawners - is invisible.
        /// </remarks>
        private static void BindRegionPrefabs(RegionZombieMaterializer zombieMaterializer,
            SurvivorSpawner survivorSpawner)
        {
            var catalog = RegionRuntimeCatalog.Load();

            if (catalog == null)
            {
                Debug.LogWarning("[WorldRuntimeProvisioner] No " + RegionRuntimeCatalog.ResourcesPath +
                                 " in a Resources folder: region materialisers have no prefabs and will spawn nothing.");
                return;
            }

            zombieMaterializer?.BindFallbackPrefab(catalog.ZombiePrefab);
            survivorSpawner?.BindPrefab(catalog.SurvivorPrefab);
        }

        public static bool IsSpawnerAttachedToUnit(PlayerSpawner spawner)
        {
            return spawner != null
                   && (spawner.GetComponent<Unit>() != null
                       || spawner.GetComponentInParent<Unit>() != null
                       || spawner.GetComponentInChildren<Unit>(true) != null);
        }

        /// <summary>
        ///     Gets the component from the runtime root, or adds it there. Deliberately does not scan the scene.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     WHY THERE IS NO SCENE SEARCH. This method used to begin with
        ///     <c>Object.FindFirstObjectByType&lt;T&gt;()</c> and is called eighteen times, so provisioning
        ///     performed eighteen whole-scene type scans. Measured on a cold, freshly rebuilt World scene
        ///     (1.78 GB), that stalled the load with the editor main thread pinned at 100% of one core,
        ///     ZERO bytes written to Editor.log in 12 seconds, and Windows reporting <c>Responding=False</c>:
        ///     a load that never finishes and never says why. Every one of these components belongs on
        ///     <see cref="RuntimeRootName" />, so <c>GetComponent</c> on that root answers the same question
        ///     in O(components on one object) instead of O(objects in the world).
        ///     </para>
        ///     <para>
        ///     WHAT THE SCAN USED TO PROTECT, AND WHY IT NO LONGER APPLIES. It existed so a scene-wired
        ///     instance would win over a runtime-created one, which mattered for
        ///     <see cref="ZombieManager" />: authored in Boot.unity so its default prefab travelled. But
        ///     Boot.unity is loaded with <c>LoadSceneMode.Single</c> and unloaded at the Boot-to-MainMenu
        ///     transition - verified in play mode, where the scene count at world-join is 1 and the authored
        ///     graph is already destroyed. On the World scene there is nothing for the scan to find, so it
        ///     cost a full traverse per type and bought nothing. A component authored ON the runtime root is
        ///     still honoured: it is the same GameObject, reached the same way.
        ///     </para>
        /// </remarks>
        private static T FindOrCreateWorldComponent<T>(ref GameObject runtimeRoot) where T : Component
        {
            EnsureRuntimeRoot(ref runtimeRoot);

            var existing = runtimeRoot.GetComponent<T>();

            if (existing != null) return existing;

            return runtimeRoot.AddComponent<T>();
        }

        private static void EnsureSceneLevelPlayerSpawner(Scene activeScene, ref GameObject runtimeRoot)
        {
            var spawners = Object.FindObjectsByType<PlayerSpawner>(FindObjectsInactive.Include, FindObjectsSortMode.None);

            // If this scene already has any spawner, keep it instead of adding a duplicate runtime spawner.
            if (spawners.Any(spawner =>
                    spawner != null
                    && spawner.gameObject.scene == activeScene))
            {
                return;
            }

            if (spawners.Any(spawner =>
                    spawner != null
                    && spawner.gameObject.scene == activeScene
                    && IsSpawnerAttachedToUnit(spawner)))
                return;

            EnsureRuntimeRoot(ref runtimeRoot);

            runtimeRoot.AddComponent<PlayerSpawner>();
        }

        private static void EnsureRuntimeRoot(ref GameObject runtimeRoot)
        {
            if (runtimeRoot != null) return;

            runtimeRoot = GameObject.Find(RuntimeRootName);

            if (runtimeRoot == null) runtimeRoot = new GameObject(RuntimeRootName);
        }
    }
}
