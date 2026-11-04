// C3/C4 host: the persistent Boot component owns the recipe catalog, the one StationRegistry for its
// lifetime, and one CraftingWorld per JobBoard. Execution lives in the board handlers; this file binds
// lifecycle and the UI-facing seams.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters.Work;
using Zombera.Core;
using Zombera.Crafting;
using Zombera.Jobs;

namespace Zombera.Inventory.Crafting
{
    /// <summary>
    ///     Persistent crafting host. Subscribes to <see cref="WorkManager.BoardReady"/> so every world
    ///     (including a second menu round-trip) gets a fresh <see cref="CraftingWorld"/>; save data that
    ///     arrives before that board is held and applied at bind.
    /// </summary>
    public partial class CraftingService : MonoBehaviour
    {
        public const string RecipesResourcePath = "Zombera/Crafting/recipes";
        public const string SalvageResourcePath = "Zombera/Crafting/salvage";

        private static CraftingService _instance;
        private static bool _loggedSelfCreate;

        /// <summary>Non-creating lookup: found-station hosts and the light bridge must never boot a service.</summary>
        public static CraftingService Existing
        {
            get
            {
                if (_instance == null)
                {
                    _instance = FindFirstObjectByType<CraftingService>();
                }

                return _instance;
            }
        }

        /// <summary>Raised once the persistent host Awakes; a host that enabled first registers on this.</summary>
        public static event Action<CraftingService> Ready;

        /// <summary>C4: raised after a world (and its handlers) binds, so the station light bridge can attach.</summary>
        public static event Action<CraftingWorld> WorldBound;

        public static CraftingService Instance
        {
            get
            {
                var existing = Existing;
                if (existing != null)
                {
                    return existing;
                }

                if (_instance == null)
                {
                    var host = new GameObject("CraftingService");
                    _instance = host.AddComponent<CraftingService>();
                    if (!_loggedSelfCreate)
                    {
                        _loggedSelfCreate = true;
                        Debug.LogWarning(
                            "[CraftingService] Boot host not found; created one DontDestroyOnLoad host. " +
                            "This should only happen in a test or a scene without the Boot persistent root.");
                    }
                }

                return _instance;
            }
        }

        /// <summary>
        ///     Retired queue, kept non-null and empty for the Work folder's
        ///     <c>CraftingWorkTaskProvider</c>/<c>LegacyProviderPoster</c> until Squad Jobs removes them.
        /// </summary>
        [SerializeField] private List<CraftingQueueEntry> queue = new List<CraftingQueueEntry>();

        public IReadOnlyList<CraftingQueueEntry> Queue => queue;

        private RecipeCatalog _catalog;
        [System.NonSerialized] private bool _catalogLoaded;
        [System.NonSerialized] private bool _missingOutputsLogged;
        private SalvageTable _salvage;
        [System.NonSerialized] private bool _salvageLoaded;
        private IRandomSource _random;
        private CraftingWorkerStores _workerStores;
        private CraftingWorld _world;
        [System.NonSerialized] private CraftingWorldState _pendingWorld;
        private TrapDeploymentHost _traps;
        private PropSalvageInteractionProvider _propSalvage;

        // C4: one registry for the service's lifetime. World-scene hosts register/unregister themselves, and
        // every CraftingWorld (including a second menu round-trip) is handed this same instance.
        private readonly StationRegistry _stations = new StationRegistry();
        private BuiltStationRegistryHost _builtStations;

        public StationRegistry Stations => _stations;

        /// <summary>C6: the shipped salvage table, loaded once from the same Resources folder as recipes.</summary>
        public SalvageTable Salvage
        {
            get
            {
                EnsureSalvage();
                return _salvage;
            }
        }

        /// <summary>C6: one random stream for salvage, prop work/noise and trap placement.</summary>
        public IRandomSource Random
        {
            get { return _random; }
        }

        public RecipeCatalog Catalog
        {
            get
            {
                EnsureCatalog();
                return _catalog;
            }
        }

        /// <summary>Null until a world board has been bound; the UI treats that as "no recipes yet".</summary>
        public CraftingWorld World => _world;

        public bool HasWorld => _world != null;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }

            _instance = this;
            DontDestroyOnLoad(gameObject);
            // The old save shape is imported, never replayed; no path adds to this list any more.
            queue.Clear();
            _random = new SystemRandomSource(System.Environment.TickCount);
            _workerStores = new CraftingWorkerStores();
            EnsureCatalog();
            EnsureSalvage();
            _builtStations = gameObject.AddComponent<BuiltStationRegistryHost>();
            _builtStations.Bind(this);
            _traps = gameObject.AddComponent<TrapDeploymentHost>();
            _propSalvage = gameObject.AddComponent<PropSalvageInteractionProvider>();
            _propSalvage.Bind(this);
            Ready?.Invoke(this);
        }

        private void OnEnable()
        {
            WorkManager.BoardReady += OnBoardReady;
            if (_propSalvage != null)
            {
                _propSalvage.enabled = true;
            }

            var host = WorkManager.Instance;
            if (host != null && host.Board != null)
            {
                BindWorld(host.Board);
            }
        }

        private void OnDisable()
        {
            WorkManager.BoardReady -= OnBoardReady;
            if (_propSalvage != null)
            {
                _propSalvage.enabled = false;
            }
        }

        private void OnBoardReady(JobBoard board)
        {
            BindWorld(board);
        }

        private void BindWorld(JobBoard board)
        {
            if (board == null)
            {
                return;
            }

            EnsureCatalog();
            _workerStores.Clear();
            var world = new CraftingWorld(
                board,
                _catalog,
                _workerStores.StoresFor,
                _workerStores.ToolsFor,
                _random,
                null,
                HasItemDefinition,
                _stations);

            RegisterHandlers(board, world);
            _world = world;
            ApplyPendingWorld();
            _world.Rebind();
            if (_traps != null)
            {
                _traps.OnWorldBound(_world);
            }

            if (_propSalvage != null)
            {
                _propSalvage.OnWorldBound(_world);
            }

            WorldBound?.Invoke(_world);
        }

        private void RegisterHandlers(JobBoard board, CraftingWorld world)
        {
            var host = WorkManager.Instance;
            if (host != null)
            {
                host.RegisterOwnerHandler(CraftBillBook.CraftTypeId, world.CraftHandler);
                host.RegisterOwnerHandler(CraftBillBook.CookTypeId, world.CookHandler);
                return;
            }

            // BoardReady runs from WorkManager.Awake after _instance is set, so this is a guard only.
            board.RegisterHandler(CraftBillBook.CraftTypeId, world.CraftHandler);
            board.RegisterHandler(CraftBillBook.CookTypeId, world.CookHandler);
        }

        private void ApplyPendingWorld()
        {
            if (_pendingWorld == null)
            {
                return;
            }

            var state = _pendingWorld;
            _pendingWorld = null;
            _world.Load(state);
        }

        private void EnsureCatalog()
        {
            if (_catalogLoaded)
            {
                return;
            }

            _catalogLoaded = true;
            var asset = Resources.Load<TextAsset>(RecipesResourcePath);
            if (asset == null)
            {
                Debug.LogError(
                    "[CraftingService] Missing Resources TextAsset '" + RecipesResourcePath +
                    "' (expected Assets/Resources/Zombera/Crafting/recipes.json). Crafting is disabled.");
                _catalog = new RecipeCatalog();
                return;
            }

            var errors = new List<string>();
            _catalog = RecipeCatalog.Parse(asset.text, out errors);
            for (var i = 0; i < errors.Count; i++)
            {
                Debug.LogError("[CraftingService] recipes.json: " + errors[i]);
            }

            LogMissingOutputsOnce();
        }

        /// <summary>One line per catalog load; never per frame or per row.</summary>
        private void LogMissingOutputsOnce()
        {
            if (_missingOutputsLogged || _catalog == null)
            {
                return;
            }

            _missingOutputsLogged = true;
            var missing = CraftOutputGuard.MissingOutputRecipes(_catalog, HasItemDefinition);
            if (missing.Count == 0)
            {
                return;
            }

            Debug.LogWarning(
                "[CraftingService] " + missing.Count + " recipe(s) have outputs with no ItemDefinition; " +
                "they are hidden from F3 and AddBill/QueueCraft refuse them: " + string.Join("; ", missing));
        }

        private static bool HasItemDefinition(string defId)
        {
            return InventoryRuntime.TryGetDefinition(defId, out _);
        }

        /// <summary>One parse per service lifetime; errors are logged once and an empty table is kept.</summary>
        private void EnsureSalvage()
        {
            if (_salvageLoaded)
            {
                return;
            }

            _salvageLoaded = true;
            var asset = Resources.Load<TextAsset>(SalvageResourcePath);
            if (asset == null)
            {
                Debug.LogWarning(
                    "[CraftingService] Missing Resources TextAsset '" + SalvageResourcePath +
                    "'; item salvage is disabled until it ships.");
                _salvage = new SalvageTable();
                return;
            }

            var errors = new List<string>();
            _salvage = SalvageTable.Parse(asset.text, out errors);
            for (var i = 0; i < errors.Count; i++)
            {
                Debug.LogError("[CraftingService] salvage.json: " + errors[i]);
            }
        }
    }
}
