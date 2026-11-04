// World-side owner of the pure FarmWorld: clock catch-up, bodies, the poster, structures, taps and noise.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Core.Environment;
using Zombera.Farming;
using Zombera.Interiors;
using Zombera.Needs;
using Zombera.Social;
using Zombera.Systems;

namespace Zombera.World.Farming
{
    /// <summary>
    ///     Installs once per world session, never in the main menu. Drives FarmWorld, SquadBodyService and
    ///     FarmJobPoster from the game clock; all work is event-driven, with no per-frame scan.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed partial class FarmWorldHost : MonoBehaviour
    {
        private const double MaxBodyCatchUpHours = 240d;
        private const float GeneratorNoiseRadiusMeters = 25f;

        // The only authored copy of the master switch; NeedsSwitch.Enabled is the runtime copy.
        [SerializeField] private bool _needsEnabled;

        private static FarmWorldHost _instance;
        private static bool _loggedCappedBodyCatchUp;

        private CropCatalog _catalog;
        private ButcheryTable _butchery;
        private LivestockCatalog _livestockCatalog;
        private FarmJobBridge _bridge;
        private FarmJobPoster _poster;
        private FarmWorld _noiseWorld;
        private int _lastSeed;
        private double _lastClockHours;
        private int _lastWholeHour;
        private bool _clockSubscribed;

        public static FarmWorldHost Instance
        {
            get { return _instance; }
            private set { _instance = value; }
        }

        public FarmWorld World { get; private set; }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }

            _instance = this;
            NeedsSwitch.Enabled = _needsEnabled;
            _catalog = LoadCatalog();
            _butchery = LoadButchery();
            _livestockCatalog = LoadLivestock();
            HouseRegistry.HouseRegistered += OnHouseRegistered;
            EnsureWorld();
            SubscribeClock();
            InstallDialogueHungerProvider();
        }

        private void OnDestroy()
        {
            UnsubscribeClock();
            if (_noiseWorld != null)
            {
                _noiseWorld.Generator.PumpRan -= OnGeneratorPumpRan;
                _noiseWorld = null;
            }

            HouseRegistry.HouseRegistered -= OnHouseRegistered;
            _bridge?.Dispose();
            if (ReferenceEquals(World, FarmWorldAccess.World))
            {
                FarmWorldAccess.Unbind(World);
            }

            if (ReferenceEquals(_instance, this))
            {
                _instance = null;
            }
        }

        /// <summary>
        ///     Creates the world from the current session seed, preserving the one already built. A menu
        ///     return clears <see cref="World" /> and the seed, so the next world state builds a fresh one.
        /// </summary>
        public FarmWorld EnsureWorld()
        {
            if (!IsWorldAllowed())
            {
                return null;
            }

            var seed = ResolveWorldSeed();
            if (World != null && seed == _lastSeed)
            {
                return World;
            }

            if (World != null)
            {
                _bridge?.Dispose();
                _bridge = null;
                _poster = null;
                FarmStructureBridge.Reset();
            }

            World = new FarmWorld(_catalog, seed, _livestockCatalog);
            _lastSeed = seed;
            FarmWorldAccess.Bind(World);
            FarmStructureBridge.RefreshHouseKeys();
            FarmStructureBridge.ReplayInto(World, CurrentHours());
            BindGeneratorEvents(World);
            EnsureBridge();
            RebaseClock();
            CropPlotVisual.RefreshAll(World);
            return World;
        }

        /// <summary>Save-provider entry point: restores and then re-applies structures that loaded before it.</summary>
        public int Restore(FarmWorldSaveData data, List<string> warnings)
        {
            var world = EnsureWorld();
            if (world == null)
            {
                return 0;
            }

            var restored = world.Restore(data, warnings);
            // Restore(null) replaces the field, orders and pump, so the handlers and noise must re-bind.
            if (data == null)
            {
                RebuildBridge();
            }

            RebindGeneratorEvents(world);
            FarmStructureBridge.ReplayInto(world, CurrentHours());
            RebaseClock();
            CropPlotVisual.RefreshAll(world);
            return restored;
        }

        public int Restore(FarmWorldSaveData data)
        {
            return Restore(data, new List<string>());
        }

        public void OnStructurePlaced(long id, string defId, string houseKey, double nowHours)
        {
            // The host survives the menu; a late placed event must not build a world outside a session.
            if (!IsWorldAllowed())
            {
                return;
            }

            var world = EnsureWorld();
            if (world == null)
            {
                return;
            }

            world.OnStructurePlaced(id, defId, houseKey, nowHours);
        }

        public void OnStructureRemoved(long id)
        {
            World?.OnStructureRemoved(id);
            _bridge?.ForgetPlot(id);
        }

        public void RefreshPlot(long plotId)
        {
            if (World != null)
            {
                CropPlotVisual.RefreshFor(World, plotId);
            }
        }

        private static void OnHouseRegistered(int houseId)
        {
            FarmStructureBridge.RefreshHouseKeys();
        }

        private void EnsureBridge()
        {
            if (_bridge == null)
            {
                _bridge = new FarmJobBridge(this, _catalog, _butchery);
                _poster = new FarmJobPoster(_bridge);
            }

            _bridge.TryAttach();
        }

        private void RebuildBridge()
        {
            _bridge?.Dispose();
            _bridge = null;
            _poster = null;
            EnsureBridge();
        }

        private void SubscribeClock()
        {
            if (_clockSubscribed)
            {
                return;
            }

            GameEnvironment.GameHoursAdvanced += OnGameHoursAdvanced;
            GameEnvironment.ClockJumped += OnClockJumped;
            _clockSubscribed = true;
            RebaseClock();
        }

        private void UnsubscribeClock()
        {
            if (!_clockSubscribed)
            {
                return;
            }

            GameEnvironment.GameHoursAdvanced -= OnGameHoursAdvanced;
            GameEnvironment.ClockJumped -= OnClockJumped;
            _clockSubscribed = false;
        }

        private void OnGameHoursAdvanced(float hours)
        {
            if (!IsWorldAllowed())
            {
                return;
            }

            var world = EnsureWorld();
            var now = CurrentHours();
            if (now < _lastClockHours)
            {
                RebaseClock(now);
                return;
            }

            var whole = (int)Math.Floor(now);
            if (whole <= _lastWholeHour)
            {
                _lastClockHours = now;
                return;
            }

            for (var hour = _lastWholeHour + 1; hour <= whole; hour++)
            {
                AdvanceWholeHour(world, hour);
            }

            _lastWholeHour = whole;
            _lastClockHours = now;
        }

        private void OnClockJumped()
        {
            if (!IsWorldAllowed())
            {
                return;
            }

            var world = EnsureWorld();
            var now = CurrentHours();
            var gap = now - _lastClockHours;
            if (!(gap > 0d))
            {
                // A backward or zero jump carries no catch-up; it only re-bases the stored clock.
                RebaseClock(now);
                return;
            }

            _bridge.TryAttach();
            world.AdvanceTo(now, GameEnvironment.Rain01);
            var bodyHours = gap;
            if (bodyHours > MaxBodyCatchUpHours)
            {
                bodyHours = MaxBodyCatchUpHours;
                if (!_loggedCappedBodyCatchUp)
                {
                    _loggedCappedBodyCatchUp = true;
                    Debug.LogWarning("[FarmWorldHost] Clock jump exceeded " + MaxBodyCatchUpHours +
                                     " game hours; body catch-up capped at that value.");
                }
            }

            SquadBodyService.EnsureInstalled().AdvanceHours(bodyHours);
            _poster.Tick(now, world.Field, world.Orders, _bridge, world.Catalog);
            RebaseClock(now);
        }

        private void AdvanceWholeHour(FarmWorld world, int absoluteHour)
        {
            _bridge.TryAttach();
            world.AdvanceTo(absoluteHour, GameEnvironment.Rain01);
            SquadBodyService.EnsureInstalled().AdvanceHours(1d);
            _poster.Tick(absoluteHour, world.Field, world.Orders, _bridge, world.Catalog);
        }

        private void RebaseClock()
        {
            RebaseClock(CurrentHours());
        }

        private void RebaseClock(double now)
        {
            _lastClockHours = now;
            _lastWholeHour = (int)Math.Floor(now);
        }

        private static double CurrentHours()
        {
            return FarmRules.TotalHours(GameEnvironment.DayNumber, GameEnvironment.Hour);
        }

        private static int ResolveWorldSeed()
        {
            if (ProceduralWorldSession.IsActive && ProceduralWorldSession.WorldSeed != 0)
            {
                return ProceduralWorldSession.WorldSeed;
            }

            if (WorldSeedFallback.RegisteredSeed != 0)
            {
                return WorldSeedFallback.RegisteredSeed;
            }

            return WorldSeedDefaults.Pinned;
        }

        private static CropCatalog LoadCatalog()
        {
            var errors = new List<string>();
            var asset = Resources.Load<TextAsset>("Farming/crops");
            var catalog = CropCatalog.Parse(asset != null ? asset.text : "[]", errors);
            LogLoadErrors("crops", errors);
            return catalog;
        }

        private static ButcheryTable LoadButchery()
        {
            var errors = new List<string>();
            var asset = Resources.Load<TextAsset>("Farming/butchery");
            var table = ButcheryTable.Parse(asset != null ? asset.text : "[]", errors);
            LogLoadErrors("butchery", errors);
            return table;
        }

        private static LivestockCatalog LoadLivestock()
        {
            var errors = new List<string>();
            var asset = Resources.Load<TextAsset>("Farming/livestock");
            var catalog = LivestockCatalog.Parse(asset != null ? asset.text : "[]", errors);
            LogLoadErrors("livestock", errors);
            return catalog;
        }

        private static void LogLoadErrors(string source, List<string> errors)
        {
            for (var i = 0; i < errors.Count; i++)
            {
                Debug.LogWarning("[FarmWorldHost] " + source + ": " + errors[i]);
            }
        }

        private void InstallDialogueHungerProvider()
        {
            var service = NpcDialogueService.EnsureInstalled();
            if (service?.Profiles == null)
            {
                Debug.LogWarning("[FarmWorldHost] NpcProfileRegistry is unavailable; recruit hunger uses the authored fallback.");
                return;
            }

            SquadBodyService.DialogueHungerProvider = unit =>
            {
                if (unit == null)
                {
                    return null;
                }

                var talkable = unit.GetComponent<NpcTalkable>();
                var profiles = NpcDialogueService.Instance?.Profiles;
                if (talkable == null || profiles == null || !talkable.Key.IsValid)
                {
                    return null;
                }

                var profile = profiles.Get(talkable.Key, talkable.AuthoredProfile);
                if (profile == null)
                {
                    return null;
                }

                var days = OutbreakGate.CurrentDay - OutbreakGate.OutbreakStartDay + 1;
                return SocialTuning.HungerAtDay(profile.BaseStats.Hunger, days < 0 ? 0 : days);
            };
        }

        private void BindGeneratorEvents(FarmWorld world)
        {
            if (ReferenceEquals(_noiseWorld, world))
            {
                return;
            }

            RebindGeneratorEvents(world);
        }

        private void RebindGeneratorEvents(FarmWorld world)
        {
            if (_noiseWorld != null)
            {
                _noiseWorld.Generator.PumpRan -= OnGeneratorPumpRan;
            }

            _noiseWorld = world;
            if (world != null)
            {
                world.Generator.PumpRan += OnGeneratorPumpRan;
            }
        }

        private void OnGeneratorPumpRan(string houseKey, float litres)
        {
            if (!IsWorldAllowed() || !FarmStructureBridge.TryGetGeneratorPosition(houseKey, out var position))
            {
                return;
            }

            CoreEventBus.PublishGlobal(new NoiseEvent
            {
                Position = position,
                Radius = GeneratorNoiseRadiusMeters,
                NoiseType = NoiseType.Engine
            });
        }
    }
}
