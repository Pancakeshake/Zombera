// Player placement host (B3). Wraps the pure core: camera ray -> snap -> validate -> ghost -> confirm ->
// site commit + build job. The ghost is the only collider-disabled view; the committed site is a real piece.
using System;
using UnityEngine;
using Zombera.Building;
using Zombera.BuildingSystem;
using Zombera.Core;
using Zombera.Systems;
using Zombera.World.Building.Streaming;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.Placement
{
    /// <summary>
    /// The player's own build ghost: it follows the cursor, snaps through the core
    /// <see cref="PlacementGrid"/>/<see cref="SocketModel"/>, validates with <see cref="PlacementValidator"/>
    /// and commits a construction site when the player confirms.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Build mode is the host's own state and its ONLY writer is <see cref="BuildModeState.SetActive"/>: the
    /// existing suspended-input/HUD/cursor paths already read that type, so enabling placement needs no second
    /// flag anywhere else. The host exits the mode when disabled or when the session leaves an allowed state.
    /// </para>
    /// <para>
    /// Partial layout: ghost instance/material/tint (.Ghost), rebindable input + wheel + hotkeys (.Input),
    /// camera ray/snap/socket mating (.Snap), validator call + result publishing (.Validate), and the site
    /// commit path (.Commit).
    /// </para>
    /// </remarks>
    [AddComponentMenu("Zombera/Building/Player Placement Host")]
    [DisallowMultipleComponent]
    public sealed partial class PlayerPlacementHost : MonoBehaviour
    {
        /// <summary>How often a missing terrain scan / camera may be re-attempted (unscaled seconds).</summary>
        private const float ReferenceRetrySeconds = 1f;

        [Header("Enable")]
        [Tooltip("ON by default in B3: the Easy Build bridge that owned B was deleted in B-1b, so this host is " +
                 "the only build mode. Turn off only to park placement in a scene.")]
        [SerializeField]
        private bool _enablePlayerPlacement = true;

        [SerializeField] [Tooltip("Catalogue id selected when build mode opens.")]
        private string _defaultPieceId = "wall";

        [Header("Scene References")]
        [SerializeField]
        private Camera _worldCamera;

        [SerializeField] private PlayerInputController _playerInput;
        [SerializeField] private WorldTileCatalog _worldTileCatalog;

        [Tooltip("Parent for ghost instances. Null parents them under this component's transform.")]
        [SerializeField]
        private Transform _ghostRoot;

        [Header("Piece Visuals")]
        [Tooltip("Catalogue id -> standalone piece visual. The ghost is an instance of it; B2b replaces this " +
                 "row list with PiecePrefabPlan.")]
        [SerializeField]
        private PlacementPieceVisualEntry[] _pieceVisuals = Array.Empty<PlacementPieceVisualEntry>();

        [Header("Raycast / Layers")]
        [Tooltip("Terrain + structure layers the placement ray may hit.")]
        [SerializeField]
        private LayerMask _groundMask = (1 << 0) | (1 << StreamingNavMeshTileService.NavMeshBlockerLayer);

        [Tooltip("Layers counted as a blocking unit/prop/house by the overlap test.")]
        [SerializeField]
        private LayerMask _blockingMask = (1 << 0) | (1 << StreamingNavMeshTileService.NavMeshBlockerLayer);

        [SerializeField] [Min(1f)] private float _maxRayDistanceMeters = 500f;

        [Tooltip("Horizontal plane used when the ray hits nothing, so the ghost does not drop over a hole.")]
        [SerializeField]
        private float _fallbackGroundPlaneY;

        [Header("Validation")]
        [SerializeField] [Min(0f)] private float _overlapLiftMeters = 0.03f;
        [SerializeField] [Min(0.1f)] private float _defaultOverlapHeightMeters = 3f;
        [SerializeField] [Min(0f)] private float _navMeshSampleRadiusMeters = 0.5f;
        [SerializeField] [Min(0.01f)] private float _navMeshMaxDistanceMeters = 1.2f;
        [SerializeField] [Min(0f)] private float _entranceBlockRadiusMeters = 1f;

        [Header("Snapping")]
        [Tooltip("How far around the candidate a placed piece with a matching SnapSocket_* is searched.")]
        [SerializeField]
        [Min(0f)]
        private float _socketSearchRadiusMeters = 4f;

        [Header("Ghost")]
        [Tooltip("Ghost layer: 6 Socket or 2 Ignore Raycast. Layer 7 is the NavMesh blocker and is refused.")]
        [SerializeField]
        private int _ghostLayer = 6;

        [Tooltip("URP/Lit transparent ghost material. Leave empty only until B3 authors the asset; the host then " +
                 "builds a runtime fallback and logs once.")]
        [SerializeField]
        private Material _ghostMaterialAsset;

        [SerializeField] private Color _validTint = new(0.20f, 0.95f, 0.25f, 0.42f);
        [SerializeField] private Color _invalidTint = new(0.95f, 0.15f, 0.15f, 0.42f);

        private readonly PlacementPieceVisualLibrary _visuals = new();

        private UnityPlacementWorld _placementWorld;
        private IMaterialQuery _materials;

        private BuildPieceDef _selectedDef;
        private int _selectedTier;
        private float _yawDegrees;

        private PiecePose _currentPose;
        private bool _hasPose;
        private PlacementReason _firstFailure = PlacementReason.None;
        private PlacementWarning _warning = PlacementWarning.None;

        private bool _buildModeActive;
        private GameState _observedState;
        private bool _hasObservedState;
        private float _nextCameraLookupTime;
        private float _nextInputLookupTime;
        private float _nextCatalogLookupTime;
        private bool _loggedMissingVisual;
        private bool _loggedGhostLayerFixup;

        /// <summary>Raised on confirm. B2b listens and creates the site + posts the build job.</summary>
        public event Action<PlacementConfirmed> PlacementConfirmed;

        /// <summary>Raised when build mode opens/closes so HUD/cursor state can follow without polling.</summary>
        public event Action<bool> BuildModeChanged;

        /// <summary>Raised only when the first failing reason changes; a reason, not a per-frame poll.</summary>
        public event Action<PlacementReason> PlacementStateChanged;

        public bool IsBuildModeActive => _buildModeActive;

        public bool IsEnabledForPlacement => _enablePlayerPlacement;

        public BuildPieceDef SelectedDef => _selectedDef;

        public int SelectedTier => _selectedTier;

        /// <summary>
        /// The first failing <see cref="PlacementReason"/> for the current pose; None when valid, and also
        /// when there is no pose at all (check <see cref="HasPose"/>).
        /// </summary>
        public PlacementReason FirstFailure => _firstFailure;

        /// <summary>Non-fatal warning for the current pose (Vandalism is the only one today).</summary>
        public PlacementWarning Warning => _warning;

        public PiecePose CurrentPose => _currentPose;

        public bool HasPose => _hasPose;

        private void Awake()
        {
            ResolveReferences();
            _visuals.Rebuild(_pieceVisuals);
            _placementWorld = new UnityPlacementWorld(_worldTileCatalog, BuildWorldSettings());
            _materials = new DefaultMaterialQuery();
            RebuildGhostLayer();

            if (!_enablePlayerPlacement)
            {
                _buildModeActive = false;
                // Must not consume B (or anything else) while the legacy bridge still owns it.
                enabled = false;
                return;
            }

            TrySelectPiece(_defaultPieceId);
        }

        private void OnEnable()
        {
            if (!_enablePlayerPlacement)
            {
                return;
            }

            _placementWorld?.AttachOccupancyTracking();
            _placementWorld?.InvalidateTerrain();
        }

        private void OnDisable()
        {
            ExitBuildMode();
            _placementWorld?.DetachOccupancyTracking();
        }

        private void OnDestroy()
        {
            DestroyGhost();
            DestroyRuntimeGhostMaterial();
        }

        private void OnValidate()
        {
            if (_pieceVisuals == null)
            {
                _pieceVisuals = Array.Empty<PlacementPieceVisualEntry>();
            }

            _visuals.Rebuild(_pieceVisuals);
            RebuildGhostLayer();
        }

        private void Update()
        {
            if (!_enablePlayerPlacement || _placementWorld == null)
            {
                return;
            }

            if (!GameManager.HasInstance || !UnityPlacementWorld.IsStateAllowed(GameManager.Instance.CurrentState))
            {
                ExitBuildMode();
                return;
            }

            ObserveWorldState();
            EnsureWorldTileCatalog();
            HandleBuildInput();

            if (!_buildModeActive)
            {
                return;
            }

            TickGhost();
        }

        /// <summary>Opens build mode. Returns false when the host is off, disabled, or has no selection.</summary>
        public bool EnterBuildMode()
        {
            if (!_enablePlayerPlacement || !isActiveAndEnabled || _buildModeActive)
            {
                return _buildModeActive;
            }

            if (!EnsureSelectedPiece())
            {
                return false;
            }

            _buildModeActive = true;
            BuildModeState.SetActive(true);
            RebuildGhost();
            BuildModeChanged?.Invoke(true);
            CoreEventBus.Instance?.Publish(new BuildModeChangedEvent(true, this));
            return true;
        }

        public void ExitBuildMode()
        {
            if (!_buildModeActive)
            {
                return;
            }

            _buildModeActive = false;
            BuildModeState.SetActive(false);
            DestroyGhost();
            ClearPose();
            BuildModeChanged?.Invoke(false);
            CoreEventBus.Instance?.Publish(new BuildModeChangedEvent(false, this));
        }

        public void ToggleBuildMode()
        {
            if (_buildModeActive)
            {
                ExitBuildMode();
            }
            else
            {
                EnterBuildMode();
            }
        }

        /// <summary>Selects the catalogue row the ghost places. Tier 0 means the row's lowest tier.</summary>
        public bool TrySelectPiece(string defId, int tier = 0)
        {
            if (!BuildCatalog.TryGet(defId, out var def))
            {
                Debug.LogWarning("[PlayerPlacementHost] Unknown build piece id '" + defId + "'.", this);
                return false;
            }

            var resolvedTier = tier <= 0 ? def.MinTier : tier;
            if (!def.SupportsTier(resolvedTier))
            {
                Debug.LogWarning(
                    "[PlayerPlacementHost] Piece '" + defId + "' does not support tier " + resolvedTier + ".",
                    this);
                return false;
            }

            if (ReferenceEquals(def, _selectedDef) && resolvedTier == _selectedTier)
            {
                return true;
            }

            _selectedDef = def;
            _selectedTier = resolvedTier;
            ClearPose();
            if (_buildModeActive)
            {
                RebuildGhost();
            }

            return true;
        }

        /// <summary>Changes the tier of the current piece (the cost the validator checks).</summary>
        public bool TrySelectTier(int tier)
        {
            if (_selectedDef == null || !_selectedDef.SupportsTier(tier))
            {
                return false;
            }

            if (tier == _selectedTier)
            {
                return true;
            }

            _selectedTier = tier;
            ClearPose();
            return true;
        }

        /// <summary>Steps the ghost yaw by the selection's snap step (90° structural, 15° free).</summary>
        public void RotateByStep(int steps)
        {
            if (_selectedDef == null || steps == 0)
            {
                return;
            }

            var step = PlacementGrid.Default.YawStepFor(_selectedDef.SnapKind);
            _yawDegrees = PlacementGrid.NormalizeYaw(_yawDegrees + steps * step);
        }

        /// <summary>Binds a piece visual at runtime (B2b's PiecePrefabPlan can fill the map this way).</summary>
        public void RegisterPieceVisual(string defId, GameObject prefab)
        {
            _visuals.Set(defId, prefab);
            if (_buildModeActive && _selectedDef != null && string.Equals(_selectedDef.Id, defId, StringComparison.Ordinal))
            {
                RebuildGhost();
            }
        }

        public void SetWorldCamera(Camera worldCamera)
        {
            if (worldCamera != null)
            {
                _worldCamera = worldCamera;
            }
        }

        private void ResolveReferences()
        {
            TryAdoptActivePlayerInput();

            if (_worldTileCatalog == null)
            {
                _worldTileCatalog = StructureStreamResolver.FindPreferredCatalog();
                _nextCatalogLookupTime = Time.unscaledTime + ReferenceRetrySeconds;
            }

            if (_worldCamera == null)
            {
                _worldCamera = Camera.main;
                _nextCameraLookupTime = Time.unscaledTime + ReferenceRetrySeconds;
            }
        }

        /// <summary>
        /// Adopts a live input controller. Retried on a 1 s throttle because this host may awake before the
        /// player prefab does; it walks the controller's own static list, never the scene.
        /// </summary>
        private void EnsurePlayerInput()
        {
            if (_playerInput != null || Time.unscaledTime < _nextInputLookupTime)
            {
                return;
            }

            _nextInputLookupTime = Time.unscaledTime + ReferenceRetrySeconds;
            TryAdoptActivePlayerInput();
        }

        private void TryAdoptActivePlayerInput()
        {
            if (_playerInput != null)
            {
                return;
            }

            var instances = PlayerInputController.ActiveInstances;
            for (var i = 0; i < instances.Count; i++)
            {
                if (instances[i] != null)
                {
                    _playerInput = instances[i];
                    return;
                }
            }
        }

        private UnityPlacementWorldSettings BuildWorldSettings() =>
            new UnityPlacementWorldSettings(
                _blockingMask,
                _overlapLiftMeters,
                _defaultOverlapHeightMeters,
                _navMeshSampleRadiusMeters,
                _navMeshMaxDistanceMeters,
                _entranceBlockRadiusMeters);

        private bool EnsureSelectedPiece()
        {
            if (_selectedDef != null && _selectedDef.SupportsTier(_selectedTier))
            {
                return true;
            }

            if (BuildCatalog.TryGet(_defaultPieceId, out var def))
            {
                _selectedDef = def;
                _selectedTier = def.MinTier;
                return true;
            }

            Debug.LogWarning("[PlayerPlacementHost] No selectable build piece ('" + _defaultPieceId + "').", this);
            return false;
        }

        private void ClearPose()
        {
            _hasPose = false;
            SetFailure(PlacementReason.None);
            _warning = PlacementWarning.None;
        }

        private void SetFailure(PlacementReason reason)
        {
            if (_firstFailure == reason)
            {
                return;
            }

            _firstFailure = reason;
            PlacementStateChanged?.Invoke(reason);
        }

        /// <summary>Re-subscribes on every world-state edge: a new session resets HouseRegistry's static events.</summary>
        private void ObserveWorldState()
        {
            var state = GameManager.Instance.CurrentState;
            if (_hasObservedState && state == _observedState)
            {
                return;
            }

            _hasObservedState = true;
            _observedState = state;
            _placementWorld.AttachOccupancyTracking();
            _placementWorld.InvalidateTerrain();
        }

        private void EnsureWorldCamera()
        {
            if (_worldCamera != null || Time.unscaledTime < _nextCameraLookupTime)
            {
                return;
            }

            _nextCameraLookupTime = Time.unscaledTime + ReferenceRetrySeconds;
            _worldCamera = Camera.main;
        }

        /// <summary>
        ///     Re-resolves the tile catalog when the one adopted in Awake turned out to be the empty duplicate.
        ///     World carries two catalogs, so the first one found is not necessarily the live one. Throttled,
        ///     and it stops as soon as a configured catalog with tiles answers.
        /// </summary>
        private void EnsureWorldTileCatalog()
        {
            if (_worldTileCatalog != null &&
                StructureStreamResolver.HasConfiguredSession(_worldTileCatalog) &&
                _worldTileCatalog.Count > 0)
            {
                return;
            }

            if (Time.unscaledTime < _nextCatalogLookupTime)
            {
                return;
            }

            _nextCatalogLookupTime = Time.unscaledTime + ReferenceRetrySeconds;
            var candidate = StructureStreamResolver.FindPreferredCatalog();
            if (candidate == null || ReferenceEquals(candidate, _worldTileCatalog))
            {
                return;
            }

            _worldTileCatalog = candidate;
            _placementWorld?.DetachOccupancyTracking();
            _placementWorld = new UnityPlacementWorld(candidate, BuildWorldSettings());
            _placementWorld.AttachOccupancyTracking();
            _placementWorld.InvalidateTerrain();
        }
    }
}
