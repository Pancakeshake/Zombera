using UnityEngine;
using Zombera.AI.Turning;
using Zombera.Characters.Vehicles;
using Zombera.Core;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Bridges
{
    /// <summary>
    ///     Gameplay-to-VFX bridge. It owns the settings gore push, RTS order marker pulses and corpse flies, and
    ///     subscribes to gameplay events the VFX assembly cannot reference. Modelled on the Audio bridges: subscribe
    ///     in OnEnable/Start, retry once per second until the bus exists, unsubscribe in OnDisable.
    /// </summary>
    [AddComponentMenu("Zombera/VFX/Gameplay Bridge")]
    [DisallowMultipleComponent]
    public sealed partial class VfxGameplayBridge : MonoBehaviour, IVfxCorpseFliesSink
    {
        private const float GameplayTickInterval = 0.25f;
        private const float ResolveRetryInterval = 1f;
        private const float GorePushInterval = 1f;
        private const float CameraRefreshInterval = 1f;
        private const float FlyReleaseFadeSeconds = 1f;

        [SerializeField] private VfxCorpseFliesConfig _corpseFliesConfig = new VfxCorpseFliesConfig();

        private static VfxGameplayBridge _instance;
        private static bool _readyLogged;

        private CoreEventBus _bus;
        private bool _busSubscribed;
        private float _nextResolveTime;
        private float _nextGameplayTick;
        private float _nextGorePush;
        private int _lastGoreLevel = int.MinValue;
        private VfxCorpseFliesTable _flies;
        private Camera _camera;
        private float _cameraRefreshAt;
        private float _cameraRefreshLast;
        private VfxDirector _director;
        private bool _wasGameplayActive;

        /// <summary>
        ///     Creates one persistent bridge root, never a director: the menu must not initialize world VFX systems.
        ///     The static instance check keeps this idempotent and the ready line once per play session.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance == null)
            {
                var root = new GameObject("[VfxGameplayBridge]");
                Object.DontDestroyOnLoad(root);
                root.AddComponent<VfxGameplayBridge>();
            }

            if (_readyLogged) return;
            _readyLogged = true;
            Debug.Log("[Vfx] Gameplay bridge ready.");
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _instance = null;
            _readyLogged = false;
            AmbientVfxFlyBudget.Reset();
        }

        private void Awake()
        {
            _instance = this;
            _flies = new VfxCorpseFliesTable(_corpseFliesConfig);
        }

        private void OnEnable()
        {
            _instance = this;
            if (_flies == null) _flies = new VfxCorpseFliesTable(_corpseFliesConfig);
            Subscribe();
            PushGore();
            _nextGorePush = Time.unscaledTime + GorePushInterval;
        }

        private void Start()
        {
            Subscribe();
            PushGore();
        }

        private void OnDisable()
        {
            Unsubscribe();
            ClearFlies();
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        private void Update()
        {
            PushGoreIfDue(Time.unscaledTime);

            if (!_busSubscribed && Time.time >= _nextResolveTime)
            {
                _nextResolveTime = Time.time + ResolveRetryInterval;
                Subscribe();
            }

            var isActive = GameplayActive();
            if (VfxBridgeWorldGate.ShouldEnsureDirector(_wasGameplayActive, isActive))
            {
                _director = VfxDirector.EnsureCreated();
                _orderKeysCached = false;
                _fliesKeyCached = false;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                _devDirectorEnsuredCount++;
#endif
            }

            _wasGameplayActive = isActive;
            if (!isActive)
            {
                if (_flies != null && _flies.Count > 0) ClearFlies();
                return;
            }

            if (Time.time < _nextGameplayTick) return;
            _nextGameplayTick = Time.time + GameplayTickInterval;
            TickGameplay(Time.time);
        }

        private void Subscribe()
        {
            if (_busSubscribed) return;
            _bus = CoreEventBus.Instance;
            if (_bus == null) return;

            _bus.Subscribe<UnitDeathEvent>(OnUnitDeath);
            _bus.Subscribe<SquadCommandIssuedEvent>(OnSquadCommand);
            _bus.Subscribe<UnitTurnedEvent>(OnUnitTurned);
            _bus.Subscribe<VehicleHitEvent>(OnVehicleHit);
            _busSubscribed = true;
            CacheOrderKeys();
        }

        private void Unsubscribe()
        {
            if (_busSubscribed && _bus != null)
            {
                _bus.Unsubscribe<UnitDeathEvent>(OnUnitDeath);
                _bus.Unsubscribe<SquadCommandIssuedEvent>(OnSquadCommand);
                _bus.Unsubscribe<UnitTurnedEvent>(OnUnitTurned);
                _bus.Unsubscribe<VehicleHitEvent>(OnVehicleHit);
            }

            _bus = null;
            _busSubscribed = false;
        }

        /// <summary>True only in a world session; the gore push deliberately ignores this gate.</summary>
        private static bool GameplayActive()
        {
            if (!GameManager.HasInstance) return false;
            var state = GameManager.Instance.CurrentState;
            return state == GameState.LoadingWorld || state == GameState.Playing || state == GameState.Paused;
        }
    }
}
