using UnityEngine;
using Zombera.AI.Turning;
using Zombera.Core;
using Zombera.Environment;
using Zombera.Interiors;

namespace Zombera.Audio
{
    /// <summary>
    ///     Event bridge for the gameplay cues implemented in v1. Subscribes in <see cref="OnEnable" /> and
    ///     unsubscribes in <see cref="OnDisable" />; every handler drops events outside a world session.
    /// </summary>
    [AddComponentMenu("Zombera/Audio/Sfx Gameplay Bridge")]
    public sealed partial class SfxGameplayBridge : MonoBehaviour
    {
        private const string TagWindup = "combat.windup";
        private const string TagHit = "combat.hit";
        private const string TagZombieDeath = "zombie.death";
        private const string TagBodyFall = "body.fall";
        private const string TagZombieRise = "zombie.rise";
        private const string TagCommand = "squad.command";
        private const string TagDoor = "door";

        [SerializeField] private SfxCueLibrary _library;
        [SerializeField] private SfxService _service;
        [SerializeField] private SfxAmbientController _ambient;

        private CoreEventBus _bus;
        private DayNightController _clock;
        private bool _busSubscribed;
        private bool _worldSubscribed;
        private float _nextResolveTime;

        private void OnEnable()
        {
            CreateWeatherLayer();
            Subscribe();
            RegisterImpactSink();
        }

        private void Start()
        {
            Subscribe();
        }

        /// <summary>The bus or DayNightController may Awake after this bridge; retry at most once per second.</summary>
        private void Update()
        {
            TickWeather();
            TickUiClick();
            TickCityZone();
            if (_busSubscribed && _clock != null) return;
            if (Time.time < _nextResolveTime) return;
            _nextResolveTime = Time.time + 1f;
            Subscribe();
            AttachClock();
        }

        private void OnDisable()
        {
            UnregisterImpactSink();
            DisposeWeatherLayer();
            Unsubscribe();
        }

        private void Subscribe()
        {
            if (!_worldSubscribed)
            {
                if (_ambient == null) _ambient = FindFirstObjectByType<SfxAmbientController>();
                HouseRegistry.DoorChanged += OnDoorChanged;
                AttachClock();
                AttachAmbience();
                _worldSubscribed = true;
            }

            if (_busSubscribed) return;
            _bus = CoreEventBus.Instance;
            if (_bus == null) return;
            _bus.Subscribe<CombatAttackWindupEvent>(OnWindup);
            _bus.Subscribe<CombatTickResolvedEvent>(OnTickResolved);
            _bus.Subscribe<UnitDeathEvent>(OnDeath);
            _bus.Subscribe<UnitCollapsedEvent>(OnCollapsed);
            _bus.Subscribe<UnitTurnedEvent>(OnTurned);
            _bus.Subscribe<SquadCommandIssuedEvent>(OnCommand);
            SubscribeDirectControl(_bus);
            SubscribeStealth(_bus);
            SubscribeWeapons(_bus);
            SubscribeCasings(_bus);
            SubscribeUiLootBuild(_bus);
            SubscribeBuildPlace(_bus);
            _busSubscribed = true;
        }

        private void AttachClock()
        {
            if (_clock != null) return;
            _clock = DayNightController.Instance;
            if (_clock == null) return;
            _clock.OnPhaseChanged += OnPhaseChanged;
            ApplyPhase(_clock.CurrentPhase);
        }

        private void Unsubscribe()
        {
            if (_busSubscribed && _bus != null)
            {
                _bus.Unsubscribe<CombatAttackWindupEvent>(OnWindup);
                _bus.Unsubscribe<CombatTickResolvedEvent>(OnTickResolved);
                _bus.Unsubscribe<UnitDeathEvent>(OnDeath);
                _bus.Unsubscribe<UnitCollapsedEvent>(OnCollapsed);
                _bus.Unsubscribe<UnitTurnedEvent>(OnTurned);
                _bus.Unsubscribe<SquadCommandIssuedEvent>(OnCommand);
                UnsubscribeDirectControl(_bus);
                UnsubscribeStealth(_bus);
                UnsubscribeWeapons(_bus);
                UnsubscribeCasings(_bus);
                UnsubscribeUiLootBuild(_bus);
                UnsubscribeBuildPlace(_bus);
            }

            if (_worldSubscribed)
            {
                HouseRegistry.DoorChanged -= OnDoorChanged;
                if (_clock != null) _clock.OnPhaseChanged -= OnPhaseChanged;
                DetachAmbience();
            }

            _bus = null;
            _clock = null;
            _busSubscribed = false;
            _worldSubscribed = false;
        }

        private void OnWindup(CombatAttackWindupEvent gameEvent)
        {
            if (!GameplayActive() || gameEvent.Attacker == null) return;
            Play(SfxRouting.ForWindup(gameEvent.Attacker.Role), gameEvent.Attacker.transform.position, TagWindup);
        }

        private void OnTickResolved(CombatTickResolvedEvent gameEvent)
        {
            if (!GameplayActive() || gameEvent.Defender == null) return;

            // A graze is DidHit=false with damage applied, so it plays the hit cue at half volume; a plain
            // miss resolves to None and stays silent. IsTakedown is not consulted (SfxRouting.ForTick).
            var decision = SfxRouting.ForTick(gameEvent);
            if (decision.Kind == SfxCueKind.None) return;

            // Deferred to LateUpdate: a blocked hit also resolves as DidHit=true (and a blocked graze as
            // DidHit=false/IsGraze=true), and the block event's order relative to this one is a publisher
            // detail. Holding the cue for the rest of the frame makes the suppression hold whichever arrives
            // first (see SfxGameplayBridge.DirectControl.cs).
            _hitSuppression.TryDeferHit(gameEvent.Defender.GetHashCode(), Time.frameCount,
                gameEvent.Defender.transform.position, decision.VolumeScale);
        }

        private void OnDeath(UnitDeathEvent gameEvent)
        {
            if (!GameplayActive()) return;
            Play(SfxRouting.ForDeath(gameEvent.Role), gameEvent.Position, TagZombieDeath);
        }

        private void OnCollapsed(UnitCollapsedEvent gameEvent)
        {
            if (!GameplayActive()) return;
            Play(SfxCueKind.BodyFall, gameEvent.Position, TagBodyFall);
        }

        private void OnTurned(UnitTurnedEvent gameEvent)
        {
            if (!GameplayActive()) return;
            Play(SfxCueKind.ZombieRise, gameEvent.Position, TagZombieRise);
        }

        private void OnCommand(SquadCommandIssuedEvent gameEvent)
        {
            if (!GameplayActive()) return;
            var cue = Resolve(SfxRouting.ForCommand(gameEvent.CommandType));
            if (cue == null) return;
            var service = ResolveService();
            if (service != null) service.Play2D(cue, TagCommand);
        }

        private void OnDoorChanged(int houseId, int doorIndex, bool isOpen)
        {
            if (!GameplayActive()) return;
            if (!HouseRegistry.TryGetHouse(houseId, out var house) || house.Instance == null) return;
            if (!house.Instance.TryGetDoorWorld(doorIndex, out var center, out _)) return;
            Play(SfxRouting.ForDoor(isOpen), center, TagDoor);
        }

        private void OnPhaseChanged(TimeOfDayPhase phase)
        {
            if (!GameplayActive()) return;
            ApplyPhase(phase);
        }

        private void ApplyPhase(TimeOfDayPhase phase)
        {
            if (_ambient == null) return;
            _ambient.SetNight(phase == TimeOfDayPhase.Night || phase == TimeOfDayPhase.Dusk);
        }

        private void Play(SfxCueKind kind, Vector3 position, string sourceTag)
        {
            Play(kind, position, sourceTag, 1f);
        }

        private void Play(SfxCueKind kind, Vector3 position, string sourceTag, float volumeScale)
        {
            var cue = Resolve(kind);
            if (cue == null) return;
            var service = ResolveService();
            if (service != null) service.Play(cue, position, sourceTag, volumeScale);
        }

        private SfxCue Resolve(SfxCueKind kind)
        {
            if (_library == null || kind == SfxCueKind.None) return null;
            return _library.Get(kind);
        }

        private SfxService ResolveService()
        {
            return _service != null ? _service : SfxService.Instance;
        }

        private static bool GameplayActive()
        {
            if (!GameManagerGateway.HasInstance) return false;
            var state = GameManagerGateway.Instance.CurrentState;
            return state == GameState.LoadingWorld || state == GameState.Playing || state == GameState.Paused;
        }
    }
}
