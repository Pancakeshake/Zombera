// Scope: the vehicle host owner — lifecycle wiring, direct-control routing, game-state gating and public readings.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Core;
using Zombera.Driving;
using Zombera.Interaction;

namespace Zombera.World.Vehicles
{
    /// <summary>
    ///     Provisioned on RuntimeWorldSystems. Owns the parked-car index, the hotwire session, seat/exit and the
    ///     camera profile hand-off. Registers an interaction provider and an E router handler in Awake; Update only
    ///     runs while the game is Playing.
    /// </summary>
    public sealed partial class VehicleDrivingService : MonoBehaviour
    {
        private const string RuntimeRootName = "RuntimeVehicles";
        private const string CameraAnchorName = "CameraAnchor";
        private const string HotwireUiName = "HotwireProgress";
        private const string HotwireVerb = "Hotwiring";
        private const string RepairVerb = "Repairing";
        private const float HotwireCancelDistance = 1f;
        private const float ActionCancelDistance = 1f;
        private const float ActionReachMeters = 2.5f;
        private const float ActionMessageSeconds = 2f;

        public static VehicleDrivingService Instance { get; private set; }

        private readonly DrivingTuning _drivingTuning = new();
        private readonly HotwireSession _hotwireSession = new();
        private readonly HotwireSession _actionSession = new();
        private readonly List<DrivableVehicle> _ownedVehicles = new(8);
        private readonly List<Collider> _unitColliders = new(8);
        private readonly List<bool> _unitColliderEnabled = new(8);
        private readonly List<Renderer> _unitRenderers = new(16);
        private readonly List<bool> _unitRendererEnabled = new(16);

        private VehicleInteractionProvider _provider;
        private SystemRandomSource _rng;
        private Transform _runtimeRoot;
        private VehicleCameraAnchor _cameraAnchor;
        private HotwireProgressWorldUI _hotwireUi;
        private PlayerFollowCamera _camera;
        private Unit _driver;
        private DrivableVehicle _vehicle;
        private UnitController _seatedController;
        private NavMeshAgent _seatedAgent;
        private bool _previousInvulnerable;
        private bool _interactRegistered;

        private Unit _hotwireActor;
        private Transform _hotwireCar;
        private HotwireOutcome _hotwireOutcome;
        private bool _hotwireDamaged;

        private Unit _actionActor;
        private DrivableVehicle _actionVehicle;
        private CarRepairOutcome _repairOutcome;
        private CarArmourFitOutcome _armourOutcome;
        private TimedActionKind _actionKind;
        private bool _actionDamaged;
        private bool _actionHoldMode;
        private bool _repairHoldHeldLastFrame;
        private bool _armourHoldHeldLastFrame;
        private float _actionMessageRemaining;

        private float _alarmRemaining;
        private Transform _alarmCar;
        private NoiseRateGate _alarmGate;

        public bool IsHotwireRunning => _hotwireSession.IsRunning;
        public float HotwireProgress01 => _hotwireSession.Progress01;
        public float HotwireRemainingSeconds => _hotwireSession.RemainingSeconds;
        public bool HotwireAlarmActive => _alarmRemaining > 0f && _alarmCar != null;
        public bool IsRepairRunning => _actionSession.IsRunning && _actionKind == TimedActionKind.Repair;
        public float RepairProgress01 => IsRepairRunning ? _actionSession.Progress01 : 0f;
        public float RepairRemainingSeconds => IsRepairRunning ? _actionSession.RemainingSeconds : 0f;
        public DrivableVehicle SeatedVehicle => _vehicle;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning("[Vehicles] a second VehicleDrivingService was created; the first stays authoritative.", this);
                enabled = false;
                return;
            }

            Instance = this;
            _rng = new SystemRandomSource(System.Environment.TickCount);
            _alarmGate.MinIntervalSeconds = 1f;
            CreateRuntimeRoot();
            CreateHotwireUi();
            ResolveCamera();

            _provider = new VehicleInteractionProvider(this);
            DirectControlInteractRouter.Register(this, HandleInteract);
            _interactRegistered = true;
            InteractionTargetRegistry.Register(_provider);
            DirectControlRegistry.Changed += OnControlChanged;
            RegisterCombatGate();

            var bus = CoreEventBus.Instance;
            if (bus != null) bus.Subscribe<GameStateChangedEvent>(OnGameStateChanged);
        }

        private void OnDestroy()
        {
            ForceExitAll();
            CancelHotwire();
            CancelTimedAction();

            if (_interactRegistered) DirectControlInteractRouter.Unregister(this);
            if (_provider != null) InteractionTargetRegistry.Unregister(_provider);
            DirectControlRegistry.Changed -= OnControlChanged;
            DirectControlRegistry.Resume(this);
            UnregisterCombatGate();

            var bus = CoreEventBus.Instance;
            if (bus != null) bus.Unsubscribe<GameStateChangedEvent>(OnGameStateChanged);

            if (Instance == this) Instance = null;
            if (_runtimeRoot != null) Destroy(_runtimeRoot.gameObject);
        }

        private void Update()
        {
            var manager = GameManager.Instance;
            if (manager == null || manager.CurrentState != GameState.Playing) return;

            var dt = Time.deltaTime;
            TickTimedActionInput();
            TickHotwire(dt);
            TickTimedAction(dt);
            TickTimedActionMessage(dt);
            TickAlarm(dt);
            TickZombieCarContact(dt);
        }

        /// <summary>E while seated: exits below 3 m/s, otherwise consumes the press and does nothing.</summary>
        private bool HandleInteract(Unit actor)
        {
            var driver = _driver;
            if (driver == null || actor == null || !ReferenceEquals(actor, driver)) return false;

            var car = _vehicle;
            if (car != null && car.Speed >= DrivableVehicle.ExitSpeedLimitMetersPerSecond) return true;

            ExitVehicle(false);
            return true;
        }

        private void OnControlChanged(Unit current)
        {
            if (_actionSession.IsRunning) CancelTimedAction();
            if (_driver == null) return;
            if (ReferenceEquals(current, _driver)) return;

            ExitVehicle(true);
        }

        private void OnDriverDied()
        {
            ExitVehicle(true);
        }

        private void OnGameStateChanged(GameStateChangedEvent gameEvent)
        {
            if (gameEvent.NewState == GameState.Playing)
            {
                MarkIndexDirty();
                return;
            }

            if (gameEvent.NewState == GameState.Paused) return;

            CancelHotwire();
            CancelTimedAction();
            ForceExitAll();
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

            _cameraAnchor = anchorObject.GetComponent<VehicleCameraAnchor>();
            if (_cameraAnchor == null) _cameraAnchor = anchorObject.AddComponent<VehicleCameraAnchor>();
        }

        private void CreateHotwireUi()
        {
            var existing = _runtimeRoot.Find(HotwireUiName);
            if (existing != null)
            {
                _hotwireUi = existing.GetComponent<HotwireProgressWorldUI>();
                if (_hotwireUi != null)
                {
                    _hotwireUi.EnsureCreated();
                    return;
                }
            }

            var uiObject = new GameObject(HotwireUiName);
            uiObject.transform.SetParent(_runtimeRoot, false);
            _hotwireUi = uiObject.AddComponent<HotwireProgressWorldUI>();
            _hotwireUi.EnsureCreated();
        }

        private void ResolveCamera()
        {
            if (_camera != null) return;

            var mainCamera = Camera.main;
            if (mainCamera != null) _camera = mainCamera.GetComponent<PlayerFollowCamera>();
            if (_camera == null) _camera = FindFirstObjectByType<PlayerFollowCamera>(FindObjectsInactive.Include);
        }

        private void EnsureOwnedListContains(DrivableVehicle vehicle)
        {
            if (vehicle == null) return;
            if (_ownedVehicles.Contains(vehicle)) return;

            _ownedVehicles.Add(vehicle);
        }
    }
}
