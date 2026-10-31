using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.AI;
using Zombera.Characters;
using Zombera.Systems;
using Zombera.World;
using Zombera.World.Crowd;
using Zombera.World.Interiors;
using Zombera.World.Regions;
using Zombera.World.Riding;
using Zombera.World.Simulation;
using Zombera.World.Spawning;
using Zombera.World.Traffic;
using Zombera.World.Vehicles;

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

        private static bool _loggedZombieManagerBinding;
        private static bool _loggedHouseInteriorView;
        private static bool _loggedHouseDoorRuntime;
        private static bool _loggedVehicleDrivingService;

        /// <summary>
        ///     Adopts a scene-wired <see cref="HouseInteriorViewService"/> when one is already on the runtime root,
        ///     otherwise adds it there. Idempotent: re-provisioning finds the component and does not add a second.
        /// </summary>
        /// <summary>
        ///     Adopts a scene-wired <see cref="HouseDoorRuntimeService"/> when one is already on the runtime root,
        ///     otherwise adds it there. Idempotent: re-provisioning finds the component and does not add a second.
        /// </summary>
        private static HouseDoorRuntimeService FindOrCreateHouseDoorRuntime(ref GameObject runtimeRoot)
        {
            var service = FindOrCreateWorldComponent<HouseDoorRuntimeService>(ref runtimeRoot);

            if (_loggedHouseDoorRuntime) return service;

            _loggedHouseDoorRuntime = true;
            Debug.Log("[WorldRuntimeProvisioner] HouseDoorRuntimeService bound on '" + service.gameObject.name +
                      "' (persistent door blockers).", service);
            return service;
        }

        private static HouseInteriorViewService FindOrCreateHouseInteriorView(ref GameObject runtimeRoot)
        {
            var view = FindOrCreateWorldComponent<HouseInteriorViewService>(ref runtimeRoot);

            if (_loggedHouseInteriorView) return view;

            _loggedHouseInteriorView = true;
            Debug.Log("[WorldRuntimeProvisioner] HouseInteriorViewService bound on '" + view.gameObject.name +
                      "' (roof/storey cutaway).", view);
            return view;
        }

        /// <summary>
        ///     Adopts a scene-wired <see cref="VehicleDrivingService"/> when one is already on the runtime root,
        ///     otherwise adds it there. Idempotent: re-provisioning finds the component and does not add a second.
        /// </summary>
        private static VehicleDrivingService FindOrCreateVehicleDrivingService(ref GameObject runtimeRoot)
        {
            var service = FindOrCreateWorldComponent<VehicleDrivingService>(ref runtimeRoot);

            if (_loggedVehicleDrivingService) return service;

            _loggedVehicleDrivingService = true;
            Debug.Log("[Vehicles] driving service provisioned on '" + service.gameObject.name + "'.", service);
            return service;
        }

        private static bool _loggedWorldManagerBinding;

        /// <summary>Ensures all world runtime systems exist in the given (already validated) world scene.</summary>
        public static void EnsureWorldRuntimeComponentsPresent(Scene activeScene)
        {
            GameObject runtimeRoot = null;

            // F3 OFF -> provision the WorldManager here, in today's position. F3 ON -> defer it until after
            // its siblings (see the call below ProvisionRegionSimulation).
            if (!LoadFlowAb.IsOn("F3"))
                ProvisionWorldManager(ref runtimeRoot);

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

            // Both self-initialise in Awake and gate their Update on GameState.Playing.
            _ = FindOrCreateWorldComponent<TrafficSystem>(ref runtimeRoot);
            _ = FindOrCreateWorldComponent<CivilianCrowdSystem>(ref runtimeRoot);

            // Registers its interaction provider and hotwire UI in Awake, and gates Update on GameState.Playing.
            _ = FindOrCreateVehicleDrivingService(ref runtimeRoot);

            // Registers the horse interaction provider and the E route in Awake, and gates Update on Playing.
            _ = RidingProvisioning.Ensure(ref runtimeRoot);

            // Fence proxying is one component for the whole world rather than a marker on every
            // piece, because 51,510 pieces carrying a script to discover themselves would cost
            // exactly what the system exists to save. Safe to create blind for the same reason
            // AITickManager is: every field is a primitive or discovered at runtime, so
            // AddComponent cannot leave a serialized reference null.
            _ = FindOrCreateWorldComponent<FenceProxyManager>(ref runtimeRoot);

            _ = FindOrCreateHouseInteriorView(ref runtimeRoot);
            _ = FindOrCreateHouseDoorRuntime(ref runtimeRoot);

            var zombieManager = FindOrCreateZombieManager(ref runtimeRoot);

            ProvisionRegionSimulation(simulationManager, zombieManager, ref runtimeRoot);

            // WORLDMANAGER IS PROVISIONED AFTER ITS SIBLINGS, ON PURPOSE. Its Awake resolves ~18 collaborators
            // through ResolveReference, and when it is added first every one of them falls back to a whole-scene
            // FindFirstObjectByType because the siblings on RuntimeWorldSystems do not exist yet - 2,257.5 /
            // 2,028.8 ms of self time (profile cap1/cap2). Provisioned here, GetComponent finds the systems this
            // method just provisioned on the same GameObject instead. Adoption still wins when Boot's
            // [GameManager] root already carries one (GameManager.cs:243, DontDestroyOnLoad); only the
            // no-instance path moves. The PlayerSpawner still comes after it, so its bootstrap sees a
            // WorldManager exactly as it did before.
            //
            // [AB F3]
            if (LoadFlowAb.IsOn("F3"))
                ProvisionWorldManager(ref runtimeRoot);
            // [/AB F3]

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
            ZombieManager zombieManager, ref GameObject runtimeRoot)
        {
            var zombieMaterializer = FindOrCreateWorldComponent<RegionZombieMaterializer>(ref runtimeRoot);
            var survivorSpawner = FindOrCreateWorldComponent<SurvivorSpawner>(ref runtimeRoot);
            var regionManager = FindOrCreateWorldComponent<RegionManager>(ref runtimeRoot);
            var survivorManager = FindOrCreateWorldComponent<SurvivorManager>(ref runtimeRoot);
            var hordeManager = FindOrCreateWorldComponent<HordeManager>(ref runtimeRoot);

            if (regionManager == null) return;

            regionManager.BindMaterializers(zombieMaterializer, survivorSpawner);
            BindRegionPrefabs(zombieMaterializer, survivorSpawner, zombieManager);

            simulationManager?.BindRegionManager(regionManager);
            simulationManager?.BindSurvivorManager(survivorManager);
            simulationManager?.BindHordeManager(hordeManager);
        }

        /// <summary>
        ///     Gives the two materialisers their prefabs from the Resources catalog and binds the live pooled
        ///     zombie spawner.
        /// </summary>
        /// <remarks>
        ///     A runtime component cannot reach <c>AssetDatabase</c>, and the Boot-authored copies that DO hold
        ///     those references are destroyed with Boot.unity. <see cref="RegionRuntimeCatalog" /> documents why
        ///     Resources was chosen over addressables or moving the prefab. A missing catalog is reported rather
        ///     than swallowed, because the failure it causes - two silently inert spawners - is invisible.
        ///     <para>
        ///         The spawner bind happens BEFORE the catalog check: tracking must not depend on the prefab
        ///         catalog loading, and without it every region zombie is an untracked raw Instantiate.
        ///     </para>
        /// </remarks>
        private static void BindRegionPrefabs(RegionZombieMaterializer zombieMaterializer,
            SurvivorSpawner survivorSpawner, ZombieManager zombieManager)
        {
            var zombieSpawner = ResolveLiveZombieSpawner(zombieManager);

            if (zombieSpawner != null)
            {
                zombieMaterializer?.BindRuntimeSpawner(zombieSpawner);
            }
            else
            {
                Debug.LogWarning(
                    "[WorldRuntimeProvisioner] No ZombieSpawner found: region zombies fall back to a raw Instantiate " +
                    "and publish ZombieSpawnedEvent themselves, so they are still counted - but they are neither " +
                    "pooled nor type-tuned.");
            }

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

        /// <summary>
        ///     Adopts the one persistent <see cref="ZombieManager" />; creates one only when none exists.
        /// </summary>
        /// <remarks>
        ///     WHY THE SCAN IS WORTH IT. Boot authors a ZombieManager on the [GameManager] root, which is
        ///     DontDestroyOnLoad, so it survives the Boot-to-world transition and already holds the live
        ///     population. Adding a second one on RuntimeWorldSystems blind - what this provisioner used to do -
        ///     left two managers: the surviving one tracked zombies, while the new one never received
        ///     <c>Initialize()</c>, counted zero and early-returned from Update. One scene traverse at
        ///     provisioning time buys correctness for the whole session.
        ///     <para>
        ///     Preference order: an already initialised manager, then any existing manager (initialised here,
        ///     idempotently), then a new component on the runtime root. The choice is logged once.
        ///     </para>
        /// </remarks>
        private static ZombieManager FindOrCreateZombieManager(ref GameObject runtimeRoot)
        {
            var managers = Object.FindObjectsByType<ZombieManager>(FindObjectsInactive.Include,
                FindObjectsSortMode.None);

            var existing = SelectPreferredZombieManager(managers);

            if (existing != null)
            {
                if (!existing.IsInitialized) existing.Initialize();

                LogZombieManagerBindingOnce(existing, managers.Length);
                return existing;
            }

            EnsureRuntimeRoot(ref runtimeRoot);

            var created = runtimeRoot.AddComponent<ZombieManager>();
            LogZombieManagerBindingOnce(created, managers.Length);
            return created;
        }

        private static ZombieManager SelectPreferredZombieManager(ZombieManager[] managers)
        {
            if (managers == null) return null;

            ZombieManager first = null;

            for (var i = 0; i < managers.Length; i++)
            {
                var manager = managers[i];

                if (manager == null) continue;

                if (manager.IsInitialized) return manager;

                if (first == null) first = manager;
            }

            return first;
        }

        private static void LogZombieManagerBindingOnce(ZombieManager manager, int candidateCount)
        {
            if (_loggedZombieManagerBinding) return;

            _loggedZombieManagerBinding = true;

            Debug.Log("[WorldRuntimeProvisioner] ZombieManager bound: '" + manager.name + "' on '" +
                      manager.transform.root.name + "' (" +
                      (manager.IsInitialized ? "already initialised" : "added on the runtime root") + "; " +
                      candidateCount + " existing candidate(s) found).", manager);
        }

        // [AB F2]
        /// <summary>
        ///     Provisions the <see cref="WorldManager" />: today's find-or-create when F2 is off, adopt-or-add
        ///     when F2 is on.
        /// </summary>
        /// <remarks>
        ///     F2 OFF IS THE PRE-FIX PATH BYTE FOR BYTE: <see cref="FindOrCreateWorldComponent{T}" /> only looks
        ///     on <c>RuntimeWorldSystems</c>, so a live manager on Boot's <c>DontDestroyOnLoad</c> root is not
        ///     adopted and a second one is added. Kept as a guard-clause early return, not a nested branch.
        /// </remarks>
        private static void ProvisionWorldManager(ref GameObject runtimeRoot)
        {
            if (!LoadFlowAb.IsOn("F2"))
            {
                _ = FindOrCreateWorldComponent<WorldManager>(ref runtimeRoot);
                return;
            }

            _ = FindOrCreateWorldManager(ref runtimeRoot);
        }

        /// <summary>
        ///     Adopts the one live <see cref="WorldManager" />; creates one only when none exists.
        /// </summary>
        /// <remarks>
        ///     WHY THE SCAN IS WORTH IT. Boot authors a WorldManager on the [GameManager] root, which is
        ///     DontDestroyOnLoad, so it survives the Boot-to-world transition and owns the world session for the
        ///     whole run. Adding a second one on RuntimeWorldSystems blind - what this provisioner used to do -
        ///     left two managers, the second re-running the whole reference resolve (measured 2,317 / 2,087 ms
        ///     of Awake) and ticking the same world. One scene traverse at provisioning time buys one owner.
        ///     <para>
        ///     Preference order: an active and enabled manager, then any existing manager, then a new component
        ///     on the runtime root. Mirrors <see cref="FindOrCreateZombieManager" />, and logs once.
        ///     </para>
        /// </remarks>
        private static WorldManager FindOrCreateWorldManager(ref GameObject runtimeRoot)
        {
            var managers = Object.FindObjectsByType<WorldManager>(FindObjectsInactive.Include,
                FindObjectsSortMode.None);

            var existing = SelectPreferredWorldManager(managers);

            if (existing != null)
            {
                LogWorldManagerBindingOnce(existing, managers.Length, adopted: true);
                return existing;
            }

            EnsureRuntimeRoot(ref runtimeRoot);

            var created = runtimeRoot.AddComponent<WorldManager>();
            LogWorldManagerBindingOnce(created, managers.Length, adopted: false);
            return created;
        }

        private static WorldManager SelectPreferredWorldManager(WorldManager[] managers)
        {
            if (managers == null) return null;

            WorldManager first = null;

            for (var i = 0; i < managers.Length; i++)
            {
                var manager = managers[i];

                if (manager == null) continue;

                if (manager.isActiveAndEnabled) return manager;

                if (first == null) first = manager;
            }

            return first;
        }

        private static void LogWorldManagerBindingOnce(WorldManager manager, int candidateCount, bool adopted)
        {
            if (_loggedWorldManagerBinding) return;

            _loggedWorldManagerBinding = true;

            Debug.Log("[WorldRuntimeProvisioner] WorldManager bound: '" + manager.name + "' on '" +
                      manager.transform.root.name + "' (" +
                      (adopted ? "already live" : "added on the runtime root") + "; " +
                      candidateCount + " existing candidate(s) found).", manager);
        }
        // [/AB F2]

        /// <summary>
        ///     The pooled spawner region zombies should use: the adopted manager's own, else the scene's.
        /// </summary>
        private static ZombieSpawner ResolveLiveZombieSpawner(ZombieManager zombieManager)
        {
            if (zombieManager != null)
            {
                var owned = zombieManager.GetComponentInChildren<ZombieSpawner>(true);

                if (owned != null) return owned;
            }

            return Object.FindFirstObjectByType<ZombieSpawner>(FindObjectsInactive.Include);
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
        ///     WHAT THE SCAN USED TO PROTECT. It existed so a scene-wired instance would win over a
        ///     runtime-created one. Every component this method provisions is created only on the runtime root,
        ///     so <c>GetComponent</c> on that root answers the same question without a traverse. The one
        ///     exception is <see cref="ZombieManager" />: its Boot copy sits on the <c>DontDestroyOnLoad</c>
        ///     <c>[GameManager]</c> root and survives the Boot unload, so it is provisioned by
        ///     <see cref="FindOrCreateZombieManager" />, which does scan - once - and adopts it.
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
