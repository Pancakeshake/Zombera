// WantedService: the Unity host for the pure wanted core. It lives in Zombera.World because the partners it
// calls (Population, Perception, Traffic, Save) are reachable from there directly; the Gameplay-side read
// seam is WantedStars.
//
// Installed once per play session (HideAndDontSave + DontDestroyOnLoad, like PopulationServiceBootstrap),
// idempotent, logged once. It follows Stealth's PerceptionService.GameTime whenever that host exists (the
// scaled frame delta is only the no-Perception fallback, used in LoadingWorld / Playing), drains the witness
// ledger on a 0.25 s UNSCALED tick in all three world states (so a report can never complete during the
// pause menu, yet ledger records are still consumed), publishes the core's drained events on CoreEventBus,
// owns the law-standing side effects and implements IWantedReader for WantedStars. Nothing is spawned here:
// w3b adds police dispatch/officers.
using System;
using UnityEngine;
using Zombera.AI.Perception;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Wanted;
using Zombera.World.Population;

namespace Zombera.Wanted.Host
{
    public sealed partial class WantedService : MonoBehaviour, IWantedReader
    {
        public const float TickSeconds = 0.25f;

        private const int EventBufferCapacity = 64;
        private const float PartnerGraceSeconds = 10f;

        private static readonly int SessionId = Guid.NewGuid().GetHashCode();
        private static bool _installed;
        private static WantedSaveData _pendingRestore;

        public static WantedService Instance { get; private set; }

        private WantedTuning _tuning;
        private WantedClock _clock;
        private WantedUnitRegistry _registry;
        private UnityWantedWorld _world;
        private StealthWitnessSource _source;
        private WantedSystem _system;
        private WantedSnapshot _snapshot;
        private WantedEvent[] _events;
        private PoliceDispatchService _dispatch;
        private Action<UnitDeathEvent> _deathHandler;
        private bool _subscribed;
        private bool _inWorld;
        private bool _partnersChecked;
        private float _playingStartedAt = -1f;
        private int _worldGeneration;
        private float _nextTick;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Application.quitting -= OnApplicationQuitting;
            _quittingSubscribed = false;
            _installed = false;
            _pendingRestore = null;
            Instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (_installed) return;
            _installed = true;
            // A HideAndDontSave root survives the Editor's play-mode exit. Destroy it before the Find check,
            // otherwise the leaked host would satisfy FindFirstObjectByType and block this fresh install.
            WantedRootSweep.DestroyLeftovers();
            SubscribeQuitting();
            if (FindFirstObjectByType<WantedService>() != null) return;

            var host = new GameObject(WantedRootSweepRule.ServiceRootName) { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(host);
            host.AddComponent<WantedService>();
            Debug.Log("[Wanted] host installed; it waits for a world state and Stealth's witness ledger.", host);
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                enabled = false;
                return;
            }

            Instance = this;
            _tuning = WantedTuning.CreateDefault();
            _clock = new WantedClock();
            _registry = new WantedUnitRegistry();
            _world = new UnityWantedWorld(_registry);
            _world.Routes = new WantedTrafficRouteSource();
            _source = new StealthWitnessSource(_world, _clock);
            _system = new WantedSystem(_tuning, _source, _world);
            _snapshot = new WantedSnapshot(_tuning);
            _events = new WantedEvent[EventBufferCapacity];
            _dispatch = new PoliceDispatchService(_world, _tuning);
            _dispatch.InstallCarSource(new WantedTrafficPoliceCarSource());
            _dispatch.InstallStopPresenter(new DialoguePoliceStopPresenter());
            _dispatch.InstallConfiscator(new InventoryStolenGoodsConfiscator(null));
            _deathHandler = OnUnitDeath;
            WantedStars.Register(this);
        }

        private void Update()
        {
            GameState state = GameManagerGateway.Instance != null
                ? GameManagerGateway.Instance.CurrentState
                : GameState.Booting;
            bool inWorld = state is GameState.LoadingWorld or GameState.Playing or GameState.Paused;

            if (!inWorld)
            {
                if (_inWorld) ExitWorld();
                return;
            }

            if (!_inWorld) EnterWorld();
            EnsureSubscribed();

            // Stealth's GameTime is the single game clock while it exists (scaled, held while paused, restarted
            // per world session). Without it, scaled frame deltas are the fallback, and only while the world runs.
            PerceptionService perception = PerceptionService.Instance;
            if (perception != null) _clock.SyncTo(perception.GameTime);
            else if (state is GameState.LoadingWorld or GameState.Playing) _clock.Advance(Time.deltaTime);
            if (state == GameState.Playing) CheckPartners();

            float unscaledNow = Time.unscaledTime;
            if (unscaledNow < _nextTick) return;
            _nextTick = unscaledNow + TickSeconds;
            Tick(_clock.Now);
        }

        private void Tick(float now)
        {
            _world.RefreshUnits();
            _system.Tick(now);
            DrainEvents();
            _dispatch.Tick(now);
        }

        private void EnterWorld()
        {
            _inWorld = true;
            _worldGeneration++;
            _nextTick = 0f;
            _playingStartedAt = -1f;
            _partnersChecked = false;
            _system.ResetAll();
            _world.ResetCaches();
            _dispatch.Reset();
            WantedLaw.EnsureStanding();
            if (_pendingRestore == null) return;

            ImportSave(_pendingRestore);
            _pendingRestore = null;
        }

        private void ExitWorld()
        {
            _inWorld = false;
            _playingStartedAt = -1f;
            _system.ResetAll();
            _world.ResetCaches();
            _dispatch.Reset();
        }

        private void EnsureSubscribed()
        {
            if (_subscribed) return;
            CoreEventBus bus = CoreEventBus.Instance;
            if (bus == null) return;
            bus.Subscribe(_deathHandler);
            _subscribed = true;
        }

        /// <summary>Logs once per partner when it is still absent 10 s of game time into Playing.</summary>
        private void CheckPartners()
        {
            if (_partnersChecked) return;

            float now = _clock.Now;
            if (_playingStartedAt < 0f)
            {
                _playingStartedAt = now;
                return;
            }
            if (now - _playingStartedAt < PartnerGraceSeconds) return;

            _partnersChecked = true;
            if (PerceptionService.Instance == null)
            {
                Debug.Log("[Wanted] no PerceptionService after 10 s — crimes will not be reported");
            }
            if (PopulationService.Instance == null)
            {
                Debug.Log("[Wanted] no PopulationService after 10 s — city context will not resolve");
            }
        }

        private void OnDestroy()
        {
            if (_subscribed)
            {
                CoreEventBus.Instance?.Unsubscribe(_deathHandler);
                _subscribed = false;
            }
            // A leaked host is swept after ResetStatics has cleared Instance, so treat "no Instance" as ours
            // too: its dispatch still has to release partner events and any deferred officer objects.
            if (Instance != this && Instance != null) return;
            WantedStars.Unregister(this);
            _dispatch?.Dispose();
            if (Instance == this) Instance = null;
        }

        // ── IWantedReader (the WantedStars facade) ───────────────────────────────────────────────────

        public int StarsFor(Unit unit)
        {
            return unit == null ? 0 : _system.GetStars(WantedUnitRegistry.KeyOf(unit));
        }

        public bool TryGetStatus(Unit unit, out WantedStatus status)
        {
            status = default;
            return unit != null && _system.TryGetStatus(WantedUnitRegistry.KeyOf(unit), out status);
        }

        /// <summary>Applies a resolved police-stop outcome (dialogue's consequences are the host's).</summary>
        public bool ApplyStopResult(Unit unit, in StopResult result)
        {
            if (unit == null) return false;

            _system.ApplyStopResult(WantedUnitRegistry.KeyOf(unit), result);
            if (result.LawDelta != 0) ApplyLawDelta(result.LawDelta, "Police stop");
            DrainEvents();
            return true;
        }

        /// <summary>
        ///     The live shoot-on-sight threshold, exposed through WantedStars so the permission gate reads the
        ///     same tuning object this host (and its dispatch service) was built with.
        /// </summary>
        public int ShootOnSightStars => _tuning.OfficerShootOnSightStars;

        // ── w3b partner installation (each real adapter ships as its own diff) ───────────────────────

        public void InstallPoliceCarSource(IPoliceCarSource source)
        {
            _dispatch.InstallCarSource(source);
        }

        public void InstallPoliceStopPresenter(IPoliceStopPresenter presenter)
        {
            _dispatch.InstallStopPresenter(presenter);
        }

        public void InstallStolenGoodsConfiscator(IStolenGoodsConfiscator confiscator)
        {
            _dispatch.InstallConfiscator(confiscator);
        }

        /// <summary>Optional scene override; with none the dispatch service uses RegionRuntimeCatalog's survivor.</summary>
        public void BindOfficerPrefab(Unit prefab)
        {
            _dispatch.OfficerPrefab = prefab;
        }

        // ── Save ─────────────────────────────────────────────────────────────────────────────────────

        public void WriteSave(WantedSaveData data)
        {
            if (data == null) return;
            _system.Capture(_snapshot);
            data.ReadFrom(_snapshot, _source.PerceptionHostInstanceId, SessionId, _worldGeneration);
        }

        public void ImportSave(WantedSaveData data)
        {
            if (data == null || !data.hasData) return;
            WantedSnapshot snapshot = data.ToSnapshot(_tuning);
            int hostInstanceId = _source.PerceptionHostInstanceId;
            bool sameWorld = data.sessionId == SessionId
                             && data.worldGeneration == _worldGeneration
                             && data.perceptionHostInstanceId == hostInstanceId;
            if (!sameWorld) WantedSnapshotClock.ClampCursor(snapshot, _source.CursorFloor());
            WantedSnapshotClock.Shift(snapshot, _clock.Now);
            _system.Restore(snapshot);
        }

        /// <summary>Provider entry point: restore now, or on world entry when the host does not exist yet.</summary>
        public static void ApplyOrQueueLoad(WantedSaveData data)
        {
            if (data == null || !data.hasData) return;
            WantedService service = Instance;
            if (service == null)
            {
                _pendingRestore = data;
                return;
            }
            service.ImportSave(data);
        }

        // ── Events ───────────────────────────────────────────────────────────────────────────────────

        private void DrainEvents()
        {
            int count = _system.DrainEvents(_events);
            for (int i = 0; i < count; i++) PublishEvent(_events[i]);
        }

        private void PublishEvent(in WantedEvent e)
        {
            switch (e.Kind)
            {
                case WantedEventKind.StarsChanged:
                    Publish(new WantedStarsChangedEvent
                    {
                        PerpetratorKey = e.TargetKey, Perpetrator = ResolveUnit(e.TargetKey),
                        Stars = e.Stars, PreviousStars = e.PreviousStars
                    });
                    break;
                case WantedEventKind.ReportStarted:
                case WantedEventKind.ReportCancelled:
                case WantedEventKind.ReportAbsorbed:
                    PublishReport(in e);
                    break;
                case WantedEventKind.ReportCompleted:
                    PublishReport(in e);
                    ApplyLaw(e.Crime);
                    break;
                default:
                    PublishPhaseEvent(in e);
                    break;
            }
        }

        private void PublishPhaseEvent(in WantedEvent e)
        {
            switch (e.Kind)
            {
                case WantedEventKind.PoliceDispatched:
                    PublishDispatch(in e);
                    break;
                case WantedEventKind.PoliceArrived:
                    _dispatch.OnPoliceArrived(e.TargetKey, _clock.Now);
                    break;
                case WantedEventKind.NoResponse:
                    Publish(new WantedNoResponseEvent
                    {
                        PerpetratorKey = e.TargetKey, Perpetrator = ResolveUnit(e.TargetKey),
                        Stars = e.Stars, Reason = e.Reason
                    });
                    _dispatch.OnCleared(e.TargetKey);
                    break;
                case WantedEventKind.PursuitStarted:
                    Publish(new WantedPursuitEvent
                    {
                        PerpetratorKey = e.TargetKey, Perpetrator = ResolveUnit(e.TargetKey), Stars = e.Stars
                    });
                    break;
                case WantedEventKind.SearchStarted:
                    Publish(new WantedSearchEvent
                    {
                        PerpetratorKey = e.TargetKey, Perpetrator = ResolveUnit(e.TargetKey),
                        Stars = e.Stars, Seconds = e.Seconds
                    });
                    break;
                case WantedEventKind.CooldownStep:
                    Publish(new WantedCooldownEvent
                    {
                        PerpetratorKey = e.TargetKey, Perpetrator = ResolveUnit(e.TargetKey),
                        Stars = e.Stars, PreviousStars = e.PreviousStars, Seconds = e.Seconds
                    });
                    break;
                case WantedEventKind.Cleared:
                    Publish(new WantedClearedEvent
                    {
                        PerpetratorKey = e.TargetKey, Perpetrator = ResolveUnit(e.TargetKey),
                        PreviousStars = e.PreviousStars
                    });
                    _dispatch.OnCleared(e.TargetKey);
                    break;
                case WantedEventKind.TrespassWarning:
                    Publish(new WantedTrespassWarningEvent
                    {
                        PerpetratorKey = e.TargetKey, Perpetrator = ResolveUnit(e.TargetKey),
                        Crime = e.Crime, Seconds = e.Seconds
                    });
                    break;
                case WantedEventKind.LedgerGap:
                    Publish(new WantedLedgerGapEvent { Sequence = e.Sequence, MissingRecords = (int)e.Seconds });
                    break;
            }
        }

        private void PublishReport(in WantedEvent e)
        {
            Publish(new WantedReportEvent
            {
                PerpetratorKey = e.TargetKey, Perpetrator = ResolveUnit(e.TargetKey),
                ObserverKey = e.ObserverKey, Kind = e.Kind, Crime = e.Crime,
                Sequence = e.Sequence, Seconds = e.Seconds
            });
        }

        private void PublishDispatch(in WantedEvent e)
        {
            _dispatch.OnDispatched(in e, _clock.Now);
            Publish(new WantedDispatchEvent
            {
                PerpetratorKey = e.TargetKey, Perpetrator = ResolveUnit(e.TargetKey),
                Stars = e.Stars, Cars = e.Cars, Officers = e.Officers, ArrivalSeconds = e.Seconds
            });
        }

        private Unit ResolveUnit(long key)
        {
            return _world.TryGetUnit(key, out Unit unit) ? unit : null;
        }

        private static void Publish<T>(T gameEvent) where T : struct, IGameEvent
        {
            CoreEventBus.Instance?.Publish(gameEvent);
        }

        // ── Law ──────────────────────────────────────────────────────────────────────────────────────

        private void ApplyLaw(CrimeKind crime)
        {
            int delta = CrimeCatalog.LawStandingDelta(crime, _tuning);
            if (delta != 0) ApplyLawDelta(delta, "Police report: " + crime);
        }

        private void ApplyLawDelta(int delta, string reason)
        {
            int standing = WantedLaw.Apply(delta, reason);
            Publish(new WantedLawStandingEvent
            {
                FactionId = WantedLaw.FactionId, Delta = delta, Standing = standing, Reason = reason
            });
        }

        // ── Death ────────────────────────────────────────────────────────────────────────────────────

        private void OnUnitDeath(UnitDeathEvent e)
        {
            Unit victim = e.UnitObject != null ? e.UnitObject.GetComponent<Unit>() : null;
            if (victim == null) return;

            long key = WantedUnitRegistry.KeyOf(victim);
            int stars = _system.GetStars(key);
            bool player = key == WantedKeys.PlayerUnit;
            if (!player && stars <= 0 && _system.GetHeat(key) <= 0) return;

            _system.RemovePerpetrator(key);
            if (stars > 0)
            {
                Publish(new WantedClearedEvent
                {
                    PerpetratorKey = key, Perpetrator = victim, PreviousStars = stars
                });
            }
        }
    }
}
