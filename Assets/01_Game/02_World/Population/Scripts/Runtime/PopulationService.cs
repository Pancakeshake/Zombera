using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Zombera.Core;
using Zombera.Core.Simulation;
using Zombera.Environment;
using Zombera.Systems;
using Debug = UnityEngine.Debug;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Unity host for the city population data layer. It waits for the world session to be playing and the
    ///     registered house count to stop moving, builds one seeded city record store per assembled city, then
    ///     ticks the outbreak in bounded slices and refreshes the materialisation rings twice a second. Phase 1
    ///     spawns nothing: tier decisions go to an <see cref="IPopulationMaterializer" />.
    /// </summary>
    public sealed partial class PopulationService : MonoBehaviour
    {
        public const float FallbackDayLengthSeconds = 1200f;

        private const float BootstrapPollSeconds = 0.25f;

        [SerializeField] private float _bootstrapStableSeconds = 2f;
        [SerializeField] private float _zoneIntervalSeconds = 0.5f;
        [SerializeField] private float _outbreakIntervalSeconds = 10f;
        [SerializeField] private int _maxPersonsPerFrame = 2000;
        [SerializeField] private int _seedOverride;
        [SerializeField] private float _materializerLogSeconds = 30f;

        /// <summary>Stray attachment radius passed to the assembler; 0 disables attachment.</summary>
        [SerializeField] private float _strayAttachMaxMeters =
            PopulationCityAssemblerOptions.DefaultStrayAttachMaxMeters;

        private sealed class CityRuntime
        {
            public string Id;
            public SettlementRecord Settlement;
            public DensityField Field;
            public PopulationStore Store;
            public PopulationStore Baseline;
            public OutbreakStep Outbreak;
            public MaterializationZones Zones;
            public List<HouseRecord> Houses;
            public int[] GenerationOwned;

            /// <summary>House -> residents and household -> wealth, built at bootstrap and rebuilt on eviction/restore.</summary>
            public HouseResidentIndex HouseIndex;

            /// <summary>Stable city ordinal packed into every <see cref="PopulationStore.PersonId" /> of this store.</summary>
            public int Ordinal;

            /// <summary>Seed handed to this city's <see cref="MaterializationPlanner" />; reused by the read API.</summary>
            public int PlannerSeed;

            /// <summary>Derived stations and officer count; the read API's police cache and the popsim map use it.</summary>
            public PoliceCityReport Police;
        }

        private readonly List<CityRuntime> _cities = new(24);
        private readonly CityRuntime[] _cityByOrdinal = new CityRuntime[PopulationIds.CityOrdinalLimit];
        private readonly PopulationTickScheduler _scheduler = new();
        private IPopulationMaterializer _materializer;
        private IPopulationBodyCatalog _bodies;
        private bool _loggedIdOverflow;
        private IPopulationHouseSource _source;
        private HouseBedroomTable _bedrooms;
        private string _pendingRestore;
        private Camera _camera;
        private int _seed;
        private bool _bootstrapped;
        private bool _bootstrapFailed;
        private bool _loggedNoHouses;
        private bool _loggedNoHouseSource;
        private int _lastHouseCount = -1;
        private float _houseStableSince;
        private float _nextBootstrapPollAt;
        private float _nowSeconds;
        private float _nextOutbreakAt;
        private float _nextZoneAt;

        public static PopulationService Instance { get; private set; }

        public int CityCount => _cities.Count;
        public int Persons { get; private set; }
        public float LastTickMs { get; private set; }
        public float MaxTickMs { get; private set; }
        public PopulationTierCounts TierCounts { get; private set; }
        public bool IsBootstrapped => _bootstrapped;
        public string ClockSource { get; private set; } = "none";
        public int Seed => _seed;

        /// <summary>Houses no padded rectangle covered and the attach limit could not take, from the last bootstrap.</summary>
        public StrayReport Strays { get; private set; }

        private void Update()
        {
            if (!GameManager.HasInstance) return;
            var state = GameManager.Instance.CurrentState;
            if (state == GameState.MainMenu || state == GameState.Booting)
            {
                if (_bootstrapped || _pendingRestore != null) ResetSession();
                return;
            }

            if (state != GameState.Playing && state != GameState.Paused && state != GameState.LoadingWorld) return;
            if (!_bootstrapped)
            {
                TryBootstrap(state == GameState.Playing);
                return;
            }

            if (state == GameState.Paused) return;
            _nowSeconds += Time.deltaTime;
            _scheduler.MaxPersonsPerFrame = _maxPersonsPerFrame;
            AdvanceOutbreak();
            if (_nowSeconds >= _nextZoneAt) UpdateZones();
            RefreshPersons();
        }

        private void TryBootstrap(bool playing)
        {
            if (!playing || _bootstrapFailed) return;
            if (Time.unscaledTime < _nextBootstrapPollAt) return;
            _nextBootstrapPollAt = Time.unscaledTime + BootstrapPollSeconds;

            if (_source == null) _source = PopulationHouseSourceFactory.Create();
            if (_source == null)
            {
                LogNoHouseSourceOnce();
                _bootstrapFailed = true;
                return;
            }

            var count = _source.HouseCount;
            if (count != _lastHouseCount)
            {
                _lastHouseCount = count;
                _houseStableSince = Time.unscaledTime;
                return;
            }

            if (count <= 0 || Time.unscaledTime - _houseStableSince < _bootstrapStableSeconds) return;
            try
            {
                Bootstrap();
            }
            catch (Exception ex)
            {
                _bootstrapFailed = true;
                Debug.LogError("[Population] bootstrap failed; the data layer stays idle this session. " + ex, this);
            }
        }

        private void Bootstrap()
        {
            _source.Load();
            _bedrooms = _source is IPopulationBedroomSource provider ? provider.Bedrooms : null;
            var houses = new List<HouseRecord>(_source.Houses);
            var settlements = new List<SettlementRecord>(_source.Settlements);
            if (houses.Count == 0)
            {
                LogNoHousesOnce();
                return;
            }

            var options = new PopulationCityAssemblerOptions
            {
                StrayAttachMaxMeters = Mathf.Max(0f, _strayAttachMaxMeters)
            };
            Strays = PopulationCityAssembler.Assign(settlements, houses, options);
            AttachOwnership(houses);
            var housesByCity = GroupHouses(houses);
            _seed = ResolveSeed();
            _cities.Clear();
            ClearCityOrdinals();
            ResetPoliceReport();
            _loggedIdOverflow = false;
            var cityIds = new List<string>(settlements.Count);
            for (var i = 0; i < settlements.Count; i++) cityIds.Add(settlements[i].Id);
            var ordinals = PopulationIds.AssignCityOrdinals(cityIds);
            for (var i = 0; i < settlements.Count; i++)
            {
                var settlement = settlements[i];
                if (!housesByCity.TryGetValue(settlement.Id, out var cityHouses) || cityHouses.Count == 0) continue;
                AddCityToWorld(settlement, cityHouses, _bedrooms, ordinals[i]);
            }

            if (_cities.Count == 0)
            {
                Debug.LogWarning("[Population] no city has houses; population host stays idle.");
                return;
            }

            LogCitiesWithoutStation();
            _materializer = CreateMaterializer();
            _bootstrapped = true;
            _nowSeconds = 0f;
            _nextOutbreakAt = _outbreakIntervalSeconds;
            _nextZoneAt = 0f;
            Persons = 0;
            RefreshPersons();
            if (!string.IsNullOrEmpty(_pendingRestore))
            {
                var restore = _pendingRestore;
                _pendingRestore = null;
                ApplyRestore(restore);
            }

            Debug.Log("[Population] bootstrapped " + _cities.Count + " cities, " + Persons +
                      " records, seed " + _seed + ".");
            Debug.Log("[Population] strays: " + Strays.Describe(), this);
        }

        private void AdvanceOutbreak()
        {
            if (_nowSeconds >= _nextOutbreakAt)
            {
                ResolveClock(out var day, out var fraction);
                for (var i = 0; i < _cities.Count; i++)
                    _scheduler.Request(_cities[i].Outbreak, day, fraction, _nowSeconds);
                _nextOutbreakAt += _outbreakIntervalSeconds;
                if (_nowSeconds >= _nextOutbreakAt) _nextOutbreakAt = _nowSeconds + _outbreakIntervalSeconds;
            }

            if (_scheduler.PendingCount == 0) return;
            var started = Stopwatch.GetTimestamp();
            _scheduler.Advance();
            var elapsed = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
            LastTickMs = (float)elapsed;
            if (LastTickMs > MaxTickMs) MaxTickMs = LastTickMs;
            // A city's tick can span several frames; the read API's snapshot is refreshed on the first read
            // after the whole cycle drains, so it always describes a completed tick.
            if (_scheduler.PendingCount == 0) OnOutbreakTickCompleted();
        }

        private void UpdateZones()
        {
            _nextZoneAt = _nowSeconds + Mathf.Max(0.05f, _zoneIntervalSeconds);
            ApplyPendingOwnership();
            var focus = SimulationLod.FocusPosition;
            ResolveFacing(out var facingX, out var facingZ, out var hasFacing);
            var context = BuildUpdateContext(focus.x, focus.z, facingX, facingZ, hasFacing);
            if (_materializer == null) _materializer = new LoggingPopulationMaterializer();

            // Assign every city's tier grid BEFORE the planner runs. The planner reads view.Zones.Tier in
            // BeginUpdate; planning first handed it the PREVIOUS step's grid, so the first step at a new focus
            // (e.g. spawning inside the player's home, where every tier starts at 0) requested nothing.
            for (var i = 0; i < _cities.Count; i++)
                _cities[i].Zones.Update(_nowSeconds, focus.x, focus.z, facingX, facingZ);

            _materializer.BeginUpdate(context);
            for (var i = 0; i < _cities.Count; i++)
            {
                var city = _cities[i];
                var zones = city.Zones;
                var t0 = city.Store.PersonCount - zones.MaterializedCount;
                if (t0 < 0) t0 = 0;
                _materializer.Apply(new PopulationZoneReport(i, t0, zones.T1Count, zones.T2CivilianCount,
                    zones.T2ZombieCount, zones.LastSpawnsT2 + zones.LastPromotionsT1,
                    zones.LastDemotionsT2 + zones.LastDemotionsT1, city.Outbreak.LastProgress));
            }

            _materializer.EndUpdate();
            TierCounts = _materializer.TierCounts;
        }

        private void RefreshPersons()
        {
            var total = 0;
            for (var i = 0; i < _cities.Count; i++) total += _cities[i].Store.PersonCount;
            Persons = total;
        }

        public string CaptureSavePayload()
        {
            if (!_bootstrapped || _cities.Count == 0) return string.Empty;
            var deltas = new List<PopulationCityDelta>(_cities.Count);
            for (var i = 0; i < _cities.Count; i++)
            {
                var city = _cities[i];
                deltas.Add(new PopulationCityDelta
                {
                    CityId = city.Id,
                    DeltaJson = PopulationDeltaCodec.Save(city.Store, city.Baseline, _seed, city.Id,
                        city.GenerationOwned)
                });
            }

            return PopulationSavePayload.Save(_seed, _nowSeconds, deltas);
        }

        public void QueueRestore(string payload)
        {
            if (string.IsNullOrEmpty(payload)) return;
            if (!_bootstrapped)
            {
                _pendingRestore = payload;
                return;
            }

            ApplyRestore(payload);
        }

        private void ApplyRestore(string payload)
        {
            if (!PopulationSavePayload.TryLoad(payload, out var data))
            {
                Debug.LogWarning("[Population] restore payload could not be parsed; keeping the seeded cities.");
                return;
            }

            if (data.Seed != _seed)
            {
                Debug.LogWarning("[Population] restore seed " + data.Seed + " does not match world seed " + _seed +
                                 "; ignoring the population deltas.");
                return;
            }

            _scheduler.Clear();
            var applied = 0;
            for (var i = 0; i < data.Cities.Count; i++)
            {
                var city = FindCity(data.Cities[i].CityId);
                if (city == null) continue;
                if (RebuildCityFromDelta(city, data.Cities[i].DeltaJson)) applied++;
            }

            if (data.WorldTime > _nowSeconds) _nowSeconds = data.WorldTime;
            OnOutbreakCountsChanged();
            RefreshPersons();
            Debug.Log("[Population] restored " + applied + " cities from deltas at world time " +
                      _nowSeconds.ToString("0") + " s.");
        }

        private CityRuntime FindCity(string id)
        {
            for (var i = 0; i < _cities.Count; i++)
                if (string.Equals(_cities[i].Id, id, StringComparison.Ordinal)) return _cities[i];
            return null;
        }

        private void ResolveClock(out int day, out float fraction)
        {
            var clock = DayNightController.Instance;
            if (clock != null)
            {
                day = OutbreakGate.CurrentDay;
                fraction = Mathf.Clamp01(clock.NormalizedTime);
                ClockSource = "DayNightController";
                return;
            }

            day = 1 + (int)(_nowSeconds / FallbackDayLengthSeconds);
            fraction = (_nowSeconds % FallbackDayLengthSeconds) / FallbackDayLengthSeconds;
            ClockSource = "fallback-1200s";
        }

        private void ResolveFacing(out float x, out float z, out bool hasFacing)
        {
            if (_camera == null) _camera = Camera.main;
            if (_camera == null)
            {
                x = 1f;
                z = 0f;
                hasFacing = false;
                return;
            }

            var forward = _camera.transform.forward;
            x = forward.x;
            z = forward.z;
            hasFacing = true;
        }

        private int ResolveSeed()
        {
            if (_seedOverride != 0) return _seedOverride;
            if (ProceduralWorldSession.IsActive && ProceduralWorldSession.WorldSeed != 0)
                return ProceduralWorldSession.WorldSeed;
            if (WorldSeedFallback.RegisteredSeed != 0) return WorldSeedFallback.RegisteredSeed;
            var generator = FindFirstObjectByType<ChunkGenerator>();
            if (generator != null) return generator.WorldSeed;
            return 12345;
        }

        private static Dictionary<string, List<HouseRecord>> GroupHouses(List<HouseRecord> houses)
        {
            var byCity = new Dictionary<string, List<HouseRecord>>(24);
            for (var i = 0; i < houses.Count; i++)
            {
                var id = houses[i].SettlementId;
                if (string.IsNullOrEmpty(id)) continue;
                if (!byCity.TryGetValue(id, out var list))
                {
                    list = new List<HouseRecord>(64);
                    byCity[id] = list;
                }

                list.Add(houses[i]);
            }

            return byCity;
        }

        private int CitySeed(string cityId)
        {
            var hash = 2166136261u;
            for (var i = 0; i < cityId.Length; i++)
            {
                hash ^= cityId[i];
                hash *= 16777619u;
            }

            return _seed + (int)(hash & 0x7FFFFFFF);
        }

        private void LogNoHousesOnce()
        {
            if (_loggedNoHouses) return;
            _loggedNoHouses = true;
            Debug.LogWarning("[Population] the house registry has no houses; population host waits for a world build.");
        }

        private void LogNoHouseSourceOnce()
        {
            if (_loggedNoHouseSource) return;
            _loggedNoHouseSource = true;
            Debug.LogWarning("[Population] no house source registered; the data layer stays idle this session.");
        }
    }
}
