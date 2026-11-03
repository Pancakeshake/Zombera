// Scope: the riding host owner — lifecycle wiring, direct-control routing, game-state gating and camera hand-off.
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Characters.Riding;
using Zombera.Core;
using Zombera.Interaction;
using Zombera.Riding;

namespace Zombera.World.Riding
{
    /// <summary>
    ///     Provisioned on RuntimeWorldSystems. Owns one active rider (the direct-controlled unit), one horse per
    ///     rider, the E dismount route, and the camera profile hand-off. Registers an interaction provider and an
    ///     E router handler in Awake; Update only ticks the mount blend while the game is Playing.
    /// </summary>
    public sealed partial class RidingService : MonoBehaviour
    {
        /// <summary>Resources path of the pack horse prefab; the placeholder stays in the repo but is unused.</summary>
        public const string HorsePrefabResourcePath = "Riding/Horse_LP";

        private const string RuntimeRootName = "RuntimeRiding";
        private const string CameraAnchorName = "CameraAnchor";
        private const float CameraDistance = 11f;
        private const float CameraSmoothSpeed = 9f;
        private const float CameraFocusSmoothTime = 0.04f;
        private const float ExitSpeedLimit = 3f;

        private static readonly int _speedHash = Animator.StringToHash("Speed");

        [Header("Persistence")]
        [Tooltip("Prefab HorseSaveProvider instantiates when restoring saved horses.")]
        [SerializeField] private GameObject _horsePrefab;

        public static RidingService Instance { get; private set; }

        private HorseInteractionProvider _provider;
        private HorseStraySpawner _strays;
        private Transform _runtimeRoot;
        private HorseCameraAnchor _cameraAnchor;
        private PlayerFollowCamera _camera;
        private Unit _rider;
        private RideableHorse _horse;
        private SaddlePoseRig _poseRig;
        private UnitController _seatedController;
        private NavMeshAgent _seatedAgent;
        private bool _interactRegistered;
        private bool _mounting;
        private float _mountElapsed;
        private float _mountSeconds;
        private Vector3 _mountFromLocalPosition;
        private Quaternion _mountFromLocalRotation;
        private bool _horsePrefabLookupDone;

        public bool IsMounted => _rider != null;
        public Unit Rider => _rider;
        public RideableHorse SeatedHorse => _horse;
        public HorseStraySpawner Strays => _strays;
        public GameObject HorsePrefab => ResolveHorsePrefab();

        /// <summary>Probe seam: supplies the prefab when the scene did not author one.</summary>
        public void SetHorsePrefab(GameObject prefab)
        {
            _horsePrefab = prefab;
            _horsePrefabLookupDone = true;
        }

        /// <summary>
        ///     The service is added at runtime by <see cref="RidingProvisioning" />, so a scene can never author
        ///     the field: fall back once to the placeholder the prefab builder writes under Resources.
        /// </summary>
        private GameObject ResolveHorsePrefab()
        {
            if (_horsePrefab != null || _horsePrefabLookupDone) return _horsePrefab;

            _horsePrefabLookupDone = true;
            _horsePrefab = Resources.Load<GameObject>(HorsePrefabResourcePath);
            return _horsePrefab;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning("[Riding] a second RidingService was created; the first stays authoritative.", this);
                enabled = false;
                return;
            }

            Instance = this;
            CreateRuntimeRoot();
            EnsureStraySpawner();
            ResolveCamera();

            _provider = new HorseInteractionProvider(this);
            DirectControlInteractRouter.Register(this, HandleInteract);
            _interactRegistered = true;
            InteractionTargetRegistry.Register(_provider);
            DirectControlRegistry.Changed += OnControlChanged;

            var bus = CoreEventBus.Instance;
            if (bus != null) bus.Subscribe<GameStateChangedEvent>(OnGameStateChanged);
        }

        private void OnDisable()
        {
            // A disabled host must never leave the rider parented or its agent off.
            ForceExitAll(false);
        }

        private void OnDestroy()
        {
            ForceExitAll(false);

            if (_interactRegistered) DirectControlInteractRouter.Unregister(this);
            if (_provider != null) InteractionTargetRegistry.Unregister(_provider);
            DirectControlRegistry.Changed -= OnControlChanged;
            DirectControlRegistry.Resume(this);

            var bus = CoreEventBus.Instance;
            if (bus != null) bus.Unsubscribe<GameStateChangedEvent>(OnGameStateChanged);

            if (Instance == this) Instance = null;
            if (_runtimeRoot != null) Destroy(_runtimeRoot.gameObject);
        }

        private void Update()
        {
            var manager = GameManager.Instance;
            if (manager == null || manager.CurrentState != GameState.Playing) return;

            var deltaSeconds = Time.deltaTime;
            TickMount(deltaSeconds);
            TickLance(deltaSeconds);
            TickZombieHorseContact(deltaSeconds);
        }

        /// <summary>E while mounted: consumed at or above 3 m/s without dismounting, otherwise dismounts.</summary>
        private bool HandleInteract(Unit actor)
        {
            var rider = _rider;
            if (rider == null || actor == null || !ReferenceEquals(actor, rider)) return false;

            var horse = _horse;
            if (horse != null && horse.Speed >= ExitSpeedLimit) return true;

            Exit(false, true);
            return true;
        }

        private void OnControlChanged(Unit current)
        {
            if (_rider == null) return;
            if (ReferenceEquals(current, _rider)) return;

            Exit(true, true);
        }

        private void OnDriverDied()
        {
            Exit(true, true);
        }

        private void OnGameStateChanged(GameStateChangedEvent gameEvent)
        {
            if (gameEvent.NewState == GameState.Playing) return;
            if (gameEvent.NewState == GameState.Paused) return;

            ForceExitAll(false);
        }

        /// <summary>Called by a horse that is being destroyed; restores the rider before the body disappears.</summary>
        public void NotifyHorseDestroyed(RideableHorse horse)
        {
            if (horse == null || !ReferenceEquals(horse, _horse)) return;

            Exit(true, false);
        }

        /// <summary>Probe and provider entry point; false when another rider is seated or the request is invalid.</summary>
        public bool TryEnter(Unit actor, RideableHorse horse)
        {
            return Enter(actor, horse);
        }

        /// <summary>Probe entry point; a non-forced request at or above 3 m/s is refused.</summary>
        public bool TryExit(bool forced)
        {
            return _rider != null && Exit(forced, true);
        }

        private void CreateRuntimeRoot()
        {
            var existingRoot = GameObject.Find(RuntimeRootName);
            var rootObject = existingRoot != null ? existingRoot : new GameObject(RuntimeRootName);
            _runtimeRoot = rootObject.transform;

            var existingAnchor = _runtimeRoot.Find(CameraAnchorName);
            var anchorObject = existingAnchor != null
                ? existingAnchor.gameObject
                : new GameObject(CameraAnchorName);
            if (existingAnchor == null) anchorObject.transform.SetParent(_runtimeRoot, false);

            _cameraAnchor = anchorObject.GetComponent<HorseCameraAnchor>();
            if (_cameraAnchor == null) _cameraAnchor = anchorObject.AddComponent<HorseCameraAnchor>();
        }

        /// <summary>Find-or-add the stray spawner; the service owns it and supplies the runtime root.</summary>
        private void EnsureStraySpawner()
        {
            _strays = GetComponent<HorseStraySpawner>();
            if (_strays == null) _strays = gameObject.AddComponent<HorseStraySpawner>();

            _strays.SetRoot(_runtimeRoot);
        }

        private void ResolveCamera()
        {
            if (_camera != null) return;

            var mainCamera = Camera.main;
            if (mainCamera != null) _camera = mainCamera.GetComponent<PlayerFollowCamera>();
            if (_camera == null) _camera = FindFirstObjectByType<PlayerFollowCamera>(FindObjectsInactive.Include);
        }
    }
}
