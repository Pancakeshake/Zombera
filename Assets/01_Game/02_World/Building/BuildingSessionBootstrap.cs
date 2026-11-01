// BuildingSessionBootstrap.cs
// Scope: bring the B3 building hosts up exactly once per world session, and make sure they go away with it.
//
// HOW THE SESSION ENDS. GameManager.QuitToMainMenu loads the MainMenu scene in Single mode, which unloads the
// world scene; WorldManager is a component of that scene (it is never DontDestroyOnLoad). The root built here
// is parented under WorldManager, so the session's own teardown destroys the hosts; nothing survives into the
// menu. There is no separate teardown call to forget.
//
// GATING. Only LoadingWorld / Playing / Paused may create the root. MainMenu and Booting never do, matching
// AGENTS.md §3. The catalog resource is optional: without it the bootstrap logs once and simply does not add
// the placement host, so build mode stays unavailable and nothing null-references.
//
// TWO TRIGGERS, NO POLLING. A world scene can load while the state is still Booting/MainMenu and only then
// switch to LoadingWorld, so sceneLoaded alone is not enough. The bootstrap also listens to the project's
// existing GameStateChangedEvent (the same CoreEventBus subscription pattern WorldHUDController and
// VehicleDrivingService use) and re-runs the same idempotent TryCreate from that handler.
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Core;
using Zombera.World.Building.Construction;
using Zombera.World.Building.Navigation;
using Zombera.World.Building.Streaming;
using Zombera.World.Placement;

namespace Zombera.World.Building
{
    /// <summary>The session root's component: creates the hosts and owns their lifetime.</summary>
    [DisallowMultipleComponent]
    public sealed class BuildingSessionRoot : MonoBehaviour
    {
        private void Awake()
        {
            Ensure<StructureRegistryHost>();
            Ensure<GateLinkHost>();
            Ensure<StructureNavMeshHost>();
            var stream = Ensure<StructureTileStreamHost>();
            Ensure<ConstructionWorkHost>();
            Ensure<SoloConstructionHost>();

            var catalog = Resources.Load<PlacementPieceVisualCatalog>(
                BuildingSessionBootstrap.CatalogResourceName);
            if (catalog == null)
            {
                BuildingSessionBootstrap.LogMissingCatalogOnce();
                return;
            }

            stream.SetPrefabResolver(catalog);

            var placement = Ensure<PlayerPlacementHost>();
            var entries = catalog.Entries;
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry != null && !string.IsNullOrEmpty(entry.DefId) && entry.Prefab != null)
                {
                    placement.RegisterPieceVisual(entry.DefId, entry.Prefab);
                }
            }

            placement.SetGhostMaterialAsset(catalog.GhostMaterial);
        }

        private void OnDestroy()
        {
            StructureRegistryHost.ClearAll();
            BuildingSessionBootstrap.NotifyRootDestroyed(gameObject);
        }

        private T Ensure<T>() where T : Component
        {
            var existing = GetComponent<T>();
            return existing != null ? existing : gameObject.AddComponent<T>();
        }
    }

    /// <summary>Idempotent per-session installer for <see cref="BuildingSessionRoot"/>.</summary>
    internal static class BuildingSessionBootstrap
    {
        internal const string CatalogResourceName = "PlacementPieceVisualCatalog";

        private const string RootName = "[BuildingSession]";

        private static GameObject _root;
        private static bool _loggedCreated;
        private static bool _loggedMissingCatalog;
        private static CoreEventBus _stateBus;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            SceneManager.sceneLoaded += HandleSceneLoaded;
            EnsureStateSubscription();
            TryCreate();
        }

        private static void HandleSceneLoaded(Scene scene, LoadSceneMode mode) => TryCreate();

        /// <summary>
        ///     Subscribes once to the project's game-state event, so a scene that loaded before the state
        ///     became a world state still gets its hosts when the state changes. Follows the existing
        ///     <c>CoreEventBus.Instance?.Subscribe&lt;GameStateChangedEvent&gt;</c> pattern.
        /// </summary>
        private static void EnsureStateSubscription()
        {
            var bus = CoreEventBus.Instance;
            if (bus == null) return;
            if (ReferenceEquals(_stateBus, bus)) return;

            _stateBus?.Unsubscribe<GameStateChangedEvent>(HandleGameStateChanged);
            bus.Subscribe<GameStateChangedEvent>(HandleGameStateChanged);
            _stateBus = bus;
        }

        private static void HandleGameStateChanged(GameStateChangedEvent evt) => TryCreate();

        private static void TryCreate()
        {
            if (!Application.isPlaying) return;
            if (_root != null) return;
            EnsureStateSubscription();
            if (!GameManager.HasInstance) return;

            var state = GameManager.Instance.CurrentState;
            if (state != GameState.LoadingWorld && state != GameState.Playing && state != GameState.Paused)
            {
                return;
            }

            // WorldManager is this session's owner in the scene. Its destruction is the teardown hook.
            var worldManager = Object.FindFirstObjectByType<WorldManager>(FindObjectsInactive.Include);
            if (worldManager == null) return;

            var root = new GameObject(RootName);
            root.transform.SetParent(worldManager.transform, false);
            _root = root;
            root.AddComponent<BuildingSessionRoot>();

            if (_loggedCreated) return;

            _loggedCreated = true;
            Debug.Log("[Building] session hosts created under '" + worldManager.name +
                      "' (placement, construction, streaming, NavMesh, registry).", root);
        }

        internal static void NotifyRootDestroyed(GameObject root)
        {
            if (!ReferenceEquals(_root, root)) return;

            _root = null;
            _loggedCreated = false;
            _loggedMissingCatalog = false;
        }

        internal static void LogMissingCatalogOnce()
        {
            if (_loggedMissingCatalog) return;

            _loggedMissingCatalog = true;
            Debug.LogWarning(
                "[Building] no '" + CatalogResourceName + "' resource; build mode stays unavailable until the " +
                "B3 slot builder creates the prefab/visual catalog asset.");
        }
    }
}
