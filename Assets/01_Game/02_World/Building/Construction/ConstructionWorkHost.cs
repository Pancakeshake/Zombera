// ConstructionWorkHost.cs
// Scope: the scene-side owner of the four construction job handlers (PLAN §6.1-§6.3, §6.5-§6.6).
// It registers `build`, `upgrade`, `deconstruct` and `repair` with WorkManager through the existing
// public owner-handler API and implements IConstructionJobContext: the record lookup, the atomic
// material take across the builder bag and nearby base storage, the refund, and the completion
// effects (NavMesh, inventory container, perception lights/occluder, station port).
//
// OFF BY DEFAULT. Nothing in a scene or a prefab references this component, and B3 is what adds it.
// While it is absent no construction handler is registered and no construction job can run.
//
// The handler itself is Unity-free (Core/Building/Jobs); all engine work stays in the three partials:
//   .Context.cs    record/pose lookup + material stores + refunds
//   .Completion.cs work noise, NavMesh/container/perception/station registration, removal
//   .Posting.cs    the B3 post/cancel entry points and the deduping poster
using System.Collections.Generic;
using UnityEngine;
using Zombera.Building;
using Zombera.Characters.Work;
using Zombera.Inventory;

namespace Zombera.World.Building.Construction
{
    [AddComponentMenu("Zombera/World/Building/Construction Work Host")]
    [DisallowMultipleComponent]
    public sealed partial class ConstructionWorkHost : MonoBehaviour, IConstructionJobContext
    {
        private const float RegisterRetrySeconds = 2f;
        private const float FallbackContainerVolumeLiters = 100f;

        [Header("Inventory")]
        [Tooltip("Radius searched around the piece for base storage when the record has no base id.")]
        [SerializeField]
        [Min(0f)]
        private float _materialSearchRadiusMeters = 25f;

        [Header("Diagnostics")]
        [SerializeField]
        private bool _logLifecycle;

        private readonly Dictionary<long, StructureRecord> _records = new();
        private readonly List<IItemStore> _stores = new(8);
        private readonly List<ItemRequest> _requests = new(8);
        private readonly List<ItemInstance> _taken = new(8);
        private readonly List<ContainerCandidate> _candidates = new(8);
        private readonly List<ContainerRecord> _nearbyContainers = new(8);
        private readonly ContainerKindCatalog _containerKinds = ContainerKindCatalog.CreateDefault();

        private WorkManager _workManager;
        private ConstructionJobPoster _poster;
        private BuildJobHandler _buildHandler;
        private UpgradeJobHandler _upgradeHandler;
        private DeconstructJobHandler _deconstructHandler;
        private RepairJobHandler _repairHandler;
        private BaseStorageNetwork _baseStorage;
        private IStructureStationPort _stationPort;
        private float _nextRegisterAttemptAt;
        private bool _registered;

        private static ConstructionWorkHost _instance;

        /// <summary>The session's live construction host; null before a world session creates one.</summary>
        public static ConstructionWorkHost Instance => _instance;

        /// <summary>True once all four handlers are registered on the live board.</summary>
        public bool IsRegistered => _registered;

        /// <summary>The deduping poster this host owns (B3 posts through <see cref="TryPost" />).</summary>
        public ConstructionJobPoster Poster => _poster;

        private void OnEnable()
        {
            _instance = this;
            _baseStorage ??= new BaseStorageNetwork(InventoryRuntime.Registry);
            _stationPort ??= NullStructureStationPort.Instance;
            TryRegisterHandlers();
        }

        private void OnDisable()
        {
            if (_instance == this) _instance = null;
            UnregisterHandlers();
        }

        private void Update()
        {
            if (_registered || !BuildingHostState.IsWorldLive())
            {
                return;
            }

            if (Time.unscaledTime < _nextRegisterAttemptAt)
            {
                return;
            }

            _nextRegisterAttemptAt = Time.unscaledTime + RegisterRetrySeconds;
            TryRegisterHandlers();
        }

        /// <summary>B3 seam: swaps the no-op port for Crafting's StationRegistry adapter.</summary>
        public void SetStationPort(IStructureStationPort port) => _stationPort = port ?? NullStation();

        /// <summary>
        /// Tracks a live record this host cannot find in the save cache yet (a piece just placed by the
        /// placement host). B3 calls this from the commit path; a streamed piece is found by itself.
        /// </summary>
        public void Track(StructureRecord record)
        {
            if (record != null && !record.StructureId.IsNone)
            {
                _records[record.StructureId.Value] = record;
            }
        }

        private static IStructureStationPort NullStation() => NullStructureStationPort.Instance;

        private bool TryRegisterHandlers()
        {
            if (_registered)
            {
                return true;
            }

            if (!BuildingHostState.IsWorldLive())
            {
                return false;
            }

            _workManager = WorkManager.Instance;
            if (_workManager == null || _workManager.Board == null)
            {
                return false;
            }

            _poster ??= new ConstructionJobPoster();
            _buildHandler ??= new BuildJobHandler(this, _poster);
            _upgradeHandler ??= new UpgradeJobHandler(this, _poster);
            _deconstructHandler ??= new DeconstructJobHandler(this, _poster);
            _repairHandler ??= new RepairJobHandler(this, _poster);

            _workManager.RegisterOwnerHandler(ConstructionJobSpec.BuildTypeId, _buildHandler);
            _workManager.RegisterOwnerHandler(ConstructionJobSpec.UpgradeTypeId, _upgradeHandler);
            _workManager.RegisterOwnerHandler(ConstructionJobSpec.DeconstructTypeId, _deconstructHandler);
            _workManager.RegisterOwnerHandler(ConstructionJobSpec.RepairTypeId, _repairHandler);

            // Adopt the jobs the board already restored, and again on every post because the restore
            // can land after this component enabled.
            ReseedPosterFromBoard();

            _registered = true;

            // A tile may have spawned its saved sites before this component enabled; post their
            // missing build jobs now that a board and the handlers exist.
            FlushPendingSpawnedSites();

            if (_logLifecycle)
            {
                Debug.Log("[ConstructionWork] build/upgrade/deconstruct/repair handlers registered.", this);
            }

            return true;
        }

        private void UnregisterHandlers()
        {
            if (!_registered)
            {
                return;
            }

            _registered = false;
            _poster?.Clear();

            if (_workManager == null)
            {
                return;
            }

            _workManager.UnregisterOwnerHandler(ConstructionJobSpec.BuildTypeId);
            _workManager.UnregisterOwnerHandler(ConstructionJobSpec.UpgradeTypeId);
            _workManager.UnregisterOwnerHandler(ConstructionJobSpec.DeconstructTypeId);
            _workManager.UnregisterOwnerHandler(ConstructionJobSpec.RepairTypeId);
        }
    }
}
