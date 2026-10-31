using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Crowd;
using Zombera.World.Traffic;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Runtime materialiser for the crowd seam. It owns one <see cref="MaterializationPlanner" /> per city,
    ///     runs the planner on the host's zone step, forwards crowd commands to
    ///     <see cref="CivilianCrowdSystem" />, the density target to <see cref="TrafficSystem" /> and the live T1
    ///     set to <see cref="PopulationProxyRenderer" />. Event handlers only copy into a preallocated buffer;
    ///     the next step drains it. It restores the crowd's previous desired count and cap on dispose.
    /// </summary>
    public sealed partial class CrowdPopulationMaterializer : IPopulationMaterializer
    {
        public const int RuntimeMaxCivilians = 40;
        private const int BufferedEventCapacity = 512;
        private const int ZombieEventCapacity = 256;

        private enum BufferedEventKind : byte
        {
            Despawned = 0,
            Cancelled = 1
        }

        private struct BufferedEvent
        {
            public int PersonId;
            public float X;
            public float Z;
            public bool Alive;
            public BufferedEventKind Kind;
        }

        private readonly CivilianCrowdSystem _crowd;
        private readonly TrafficSystem _traffic;
        private readonly IPopulationCityViewProvider _cities;
        private readonly IPopulationBodyCatalog _bodies;
        private readonly PopulationProxyRenderer _proxy;
        private readonly IPopulationZombieMaterializer _zombies;
        private readonly int _seed;
        private readonly List<MaterializationPlanner> _planners = new();
        private readonly BufferedEvent[] _events = new BufferedEvent[BufferedEventCapacity];
        private readonly PopulationZombieEvent[] _zombieEvents = new PopulationZombieEvent[ZombieEventCapacity];
        private int[] _reportT0 = Array.Empty<int>();
        private int[] _reportT1 = Array.Empty<int>();
        private int[] _reportT2Civilians = Array.Empty<int>();
        private int[] _reportT2Zombies = Array.Empty<int>();
        private float[] _progress = Array.Empty<float>();
        private int _eventCount;
        private int _eventOverflow;
        private bool _releasingBodies;
        private int _activeCity = -1;
        private double _now;
        private float _focusX;
        private float _focusZ;
        private float _hour;
        private int? _previousDesiredCount;
        private int _previousMaxCivilians;
        private int? _previousTrafficDesired;
        private bool _defaultsApplied;

        public CrowdPopulationMaterializer(CivilianCrowdSystem crowd, TrafficSystem traffic,
            IPopulationCityViewProvider cities, IPopulationBodyCatalog bodies, int seed,
            PopulationProxyRenderer proxy, IPopulationZombieMaterializer zombies)
        {
            _crowd = crowd;
            _traffic = traffic;
            _cities = cities;
            _bodies = bodies;
            _seed = seed;
            _proxy = proxy;
            _zombies = zombies;
            if (_crowd != null)
            {
                _crowd.PersonDespawned += OnPersonDespawned;
                _crowd.SpawnRequestCancelled += OnSpawnRequestCancelled;
            }
        }

        public PopulationTierCounts TierCounts { get; private set; }
        public int ActiveCity => _activeCity;
        public long SpawnsAccepted { get; private set; }
        public long SpawnsRefused { get; private set; }
        public long EventOverflows => _eventOverflow;

        public void BeginUpdate(in PopulationUpdateContext context)
        {
            ApplyDefaultsOnce();
            EnsureCityCapacity(context.CityCount);
            _now = context.Time;
            _focusX = context.FocusX;
            _focusZ = context.FocusZ;
            _hour = context.HourOfDay;
            _activeCity = FindContainingCity(context.FocusX, context.FocusZ);
            DrainCrowdEvents();
            if (!TryGetView(_activeCity, out var view))
            {
                if (_crowd != null) _crowd.DesiredCount = 0;
                if (_proxy != null) _proxy.SetSource(null, null);
                if (_traffic != null) _traffic.DesiredCount = null;
                return;
            }

            var planner = _planners[_activeCity];
            DrainZombieEvents(view, planner);
            planner.Plan(context.Time, view.Zones.Tier, context.FocusX, context.FocusZ,
                _zombies != null && _zombies.IsAvailable, true);
            ProcessCommands(planner, view);
            if (_crowd != null) _crowd.DesiredCount = Math.Min(RuntimeMaxCivilians, planner.T2Civilians);
            if (_proxy != null) _proxy.SetSource(planner, view.Store);
        }

        public void Apply(in PopulationZoneReport report)
        {
            var index = report.CityIndex;
            if (index < 0 || index >= _reportT0.Length) return;
            _reportT0[index] = report.T0Civilians;
            _reportT1[index] = report.T1Proxies;
            _reportT2Civilians[index] = report.T2Civilians;
            _reportT2Zombies[index] = report.T2Zombies;
            _progress[index] = report.OutbreakProgress;
        }

        public void EndUpdate()
        {
            var t0 = 0;
            var t1 = 0;
            var t2Civilians = 0;
            var t2Zombies = 0;
            for (var i = 0; i < _reportT0.Length; i++)
            {
                if (i == _activeCity && i < _planners.Count && _planners[i] != null)
                {
                    var planner = _planners[i];
                    t1 += planner.T1Proxies;
                    t2Civilians += planner.T2Civilians;
                    t2Zombies += planner.T2Zombies;
                    t0 += CountPersons(i) - planner.MaterializedCount;
                }
                else
                {
                    t0 += _reportT0[i];
                    t1 += _reportT1[i];
                    t2Civilians += _reportT2Civilians[i];
                    t2Zombies += _reportT2Zombies[i];
                }
            }

            if (t0 < 0) t0 = 0;
            TierCounts = new PopulationTierCounts(t0, t1, t2Civilians, t2Zombies);
            if (TryGetView(_activeCity, out var view)) SetTrafficDesired(view);
            else if (_traffic != null) _traffic.DesiredCount = null;
        }

        public void Dispose()
        {
            if (_crowd != null)
            {
                _crowd.PersonDespawned -= OnPersonDespawned;
                _crowd.SpawnRequestCancelled -= OnSpawnRequestCancelled;
            }

            if (_defaultsApplied && _crowd != null)
            {
                _crowd.DesiredCount = _previousDesiredCount;
                _crowd.MaxCivilians = _previousMaxCivilians;
            }

            if (_traffic != null) _traffic.DesiredCount = _previousTrafficDesired;
            _zombies?.Dispose();
            if (_proxy != null) _proxy.SetSource(null, null);
        }

        private void ApplyDefaultsOnce()
        {
            if (_defaultsApplied || _crowd == null) return;
            _defaultsApplied = true;
            _previousDesiredCount = _crowd.DesiredCount;
            _previousMaxCivilians = _crowd.MaxCivilians;
            _crowd.MaxCivilians = RuntimeMaxCivilians;
            if (_traffic != null) _previousTrafficDesired = _traffic.DesiredCount;
        }

        private void ProcessCommands(MaterializationPlanner planner, in PopulationCityView view)
        {
            for (var i = 0; i < planner.CommandCount; i++)
            {
                var command = planner.CommandAt(i);
                switch (command.Kind)
                {
                    case MaterializationCommandKind.SpawnCrowd:
                        EnqueueCrowd(command, planner, view);
                        break;
                    case MaterializationCommandKind.SpawnZombie:
                        SpawnZombie(command, planner, view);
                        break;
                    case MaterializationCommandKind.SpawnDormant:
                        SpawnDormant(command, planner, view);
                        break;
                    case MaterializationCommandKind.DespawnZombie:
                        DespawnZombie(command, planner, view);
                        break;
                    case MaterializationCommandKind.CancelCrowd:
                        _crowd?.CancelSpawn(view.Store.PersonId[command.Person]);
                        break;
                }
            }
        }

        private void EnqueueCrowd(in MaterializationCommand command, MaterializationPlanner planner,
            in PopulationCityView view)
        {
            var personId = view.Store.PersonId[command.Person];
            var bodyId = planner.BodyIdFor(command.Person);
            if (_crowd == null || bodyId == null)
            {
                SpawnsRefused++;
                planner.NotifyRefused(command.Person, _now);
                return;
            }

            var position = new Vector2(view.Store.X[command.Person], view.Store.Z[command.Person]);
            if (_crowd.EnqueueSpawn(personId, bodyId, position))
            {
                SpawnsAccepted++;
                return;
            }

            SpawnsRefused++;
            planner.NotifyRefused(command.Person, _now);
        }

        private void SpawnZombie(in MaterializationCommand command, MaterializationPlanner planner,
            in PopulationCityView view)
        {
            var bodyId = planner.BodyIdFor(command.Person);
            if (_zombies == null || !_zombies.IsAvailable || bodyId == null
                || !_zombies.TrySpawnTurned(command.Person, bodyId, view.Store.X[command.Person],
                    view.Store.Z[command.Person]))
            {
                SpawnsRefused++;
                planner.NotifyRefused(command.Person, _now);
                return;
            }

            SpawnsAccepted++;
            planner.NotifySpawned(command.Person);
        }

        private void SpawnDormant(in MaterializationCommand command, MaterializationPlanner planner,
            in PopulationCityView view)
        {
            var bodyId = planner.BodyIdFor(command.Person);
            var seed = view.Store.PersonId[command.Person] * 397 ^ _seed;
            if (_zombies == null || !_zombies.IsAvailable || bodyId == null
                || !_zombies.TrySpawnDormant(command.Person, bodyId, view.Store.X[command.Person],
                    view.Store.Z[command.Person], seed))
            {
                planner.NotifyDormantRefused(command.Person, _now);
                return;
            }

            planner.NotifyDormantSpawned(command.Person);
        }

        private void DrainCrowdEvents()
        {
            for (var i = 0; i < _eventCount; i++)
            {
                var buffered = _events[i];
                if (!_cities.TryFindPerson(buffered.PersonId, out var view, out var person)) continue;
                var city = IndexOfView(view);
                if (city < 0 || city >= _planners.Count) continue;
                var planner = _planners[city];
                if (!planner.IsBoundTo(view.Store)) continue;
                if (buffered.Kind == BufferedEventKind.Cancelled)
                    planner.NotifyCancelled(person, _now);
                else
                    planner.NotifyDespawned(person, _now, buffered.X, buffered.Z, buffered.Alive);
            }

            _eventCount = 0;
        }

        private void DrainZombieEvents(in PopulationCityView view, MaterializationPlanner planner)
        {
            if (_zombies == null || !_zombies.IsAvailable) return;
            _zombies.BeginStep(_now, view);
            var count = _zombies.DrainEvents(_zombieEvents);
            for (var i = 0; i < count; i++)
            {
                var zombieEvent = _zombieEvents[i];
                if (!_cities.TryFindPerson(zombieEvent.PersonId, out var found, out var person)) continue;
                if (!ReferenceEquals(found.Store, view.Store)) continue;
                if (!planner.IsBoundTo(view.Store)) continue;
                switch (zombieEvent.Kind)
                {
                    case PopulationZombieEventKind.Turned:
                        planner.NotifyTurned(person, _now);
                        break;
                    case PopulationZombieEventKind.Collapsed:
                        planner.NotifyCollapsed(person, _now);
                        break;
                    default:
                        planner.NotifyDead(person, _now);
                        break;
                }
            }
        }

        private void OnPersonDespawned(int personId, Vector2 position, bool alive)
        {
            BufferEvent(personId, position.x, position.y, alive, BufferedEventKind.Despawned);
        }

        private void OnSpawnRequestCancelled(int personId)
        {
            BufferEvent(personId, 0f, 0f, true, BufferedEventKind.Cancelled);
        }

        private void BufferEvent(int personId, float x, float z, bool alive, BufferedEventKind kind)
        {
            // The old store's callbacks are expected while it is released and must not reach the new planner.
            if (_releasingBodies) return;
            if (_eventCount >= _events.Length)
            {
                _eventOverflow++;
                return;
            }

            _events[_eventCount++] = new BufferedEvent
            {
                PersonId = personId,
                X = x,
                Z = z,
                Alive = alive,
                Kind = kind
            };
        }

        /// <summary>
        ///     City whose padded rectangle contains the focus, nearest centre winning on overlap (the assembler's
        ///     rule). A focus outside every padded rectangle is not in a city: it gets no active city, no crowd and
        ///     a null traffic target, so nothing is spawned from a city the player is not in.
        /// </summary>
        private int FindContainingCity(float x, float z)
        {
            var best = -1;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < _cities.CityCount; i++)
            {
                if (!_cities.TryGetCity(i, out var view) || !view.IsValid) continue;
                if (!CityOutbreakLookup.ContainsPadded(x, z, view.CenterX, view.CenterZ, view.HalfExtentX,
                        view.HalfExtentZ)) continue;
                var dx = view.CenterX - x;
                var dz = view.CenterZ - z;
                var distance = dx * dx + dz * dz;
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                best = i;
            }

            return best;
        }

        private bool TryGetView(int index, out PopulationCityView view)
        {
            view = default;
            return index >= 0 && _cities.TryGetCity(index, out view) && view.IsValid;
        }

        private int IndexOfView(in PopulationCityView view)
        {
            for (var i = 0; i < _cities.CityCount; i++)
            {
                if (!_cities.TryGetCity(i, out var candidate) || !candidate.IsValid) continue;
                if (ReferenceEquals(candidate.Store, view.Store)) return i;
            }

            return -1;
        }

        private int CountPersons(int city)
        {
            return _cities.TryGetCity(city, out var view) && view.Store != null ? view.Store.PersonCount : 0;
        }

        /// <summary>
        ///     Traffic target from living people near the focus, scaled to the active city's size (a 45-resident
        ///     village shows a few cars, not the 10 a town edge gets). Null when the store/field is not ready or the
        ///     focus is outside every padded city rectangle - null means "use Traffic's own default", so an
        ///     out-of-city focus must not leave a stale or fabricated count behind.
        /// </summary>
        private void SetTrafficDesired(in PopulationCityView view)
        {
            if (_traffic == null) return;
            var store = view.Store;
            var field = store?.Field;
            var dataReady = store != null && field != null && store.PeopleByCell != null
                            && store.PeopleByCell.Length >= field.CellCount;
            var insideCity = _activeCity >= 0
                             && CityOutbreakLookup.ContainsPadded(_focusX, _focusZ, view.CenterX, view.CenterZ,
                                 view.HalfExtentX, view.HalfExtentZ);
            if (!dataReady)
            {
                _traffic.DesiredCount = null;
                return;
            }

            var living = TrafficTargetPolicy.CountLivingInRadius(store, _focusX, _focusZ, 160f);
            // Residents, not persons: daytime occupants are extra records with no home of their own. CountFlag is a
            // walk of the city's flags, run on the zone step (twice a second), not per frame.
            var residents = store.CountFlag((int)PersonFlags.Resident);
            var progress = _activeCity >= 0 && _activeCity < _progress.Length ? _progress[_activeCity] : 0f;
            // TODO(population): pass _traffic.MaxActiveCars once Traffic's property lands
            _traffic.DesiredCount = TrafficTargetPolicy.Resolve(living, _hour, progress,
                TrafficTargetPolicy.DefaultMaxCars, true, insideCity, residents);
        }

        private void EnsureCityCapacity(int cityCount)
        {
            if (cityCount < 0) cityCount = 0;
            while (_planners.Count < cityCount) _planners.Add(null);
            if (_reportT0.Length < cityCount)
            {
                var capacity = Math.Max(4, cityCount);
                Array.Resize(ref _reportT0, capacity);
                Array.Resize(ref _reportT1, capacity);
                Array.Resize(ref _reportT2Civilians, capacity);
                Array.Resize(ref _reportT2Zombies, capacity);
                Array.Resize(ref _progress, capacity);
            }

            for (var i = 0; i < cityCount; i++)
            {
                if (!_cities.TryGetCity(i, out var view) || !view.IsValid) continue;
                var planner = _planners[i];
                if (planner != null && planner.IsBoundTo(view.Store)) continue;
                if (planner != null) ReleasePlannerBodies(planner);
                _planners[i] = new MaterializationPlanner(view.Store, _bodies, view.PlanSeed);
            }
        }

        /// <summary>
        ///     A load replaced this city's store. Drop everything indexed against the old one before the new
        ///     planner exists: live/requested civilians and zombies, the T1 proxy source, and any buffered event
        ///     that still carries an old person id.
        /// </summary>
        private void ReleasePlannerBodies(MaterializationPlanner planner)
        {
            var store = planner.Store;
            _proxy?.SetSource(null, null);
            if (_zombies is IPopulationZombieStoreCleanup cleanup) cleanup.DespawnFor(store);
            _releasingBodies = true;
            try
            {
                if (_crowd != null && store != null)
                {
                    for (var person = 0; person < store.PersonCount; person++)
                    {
                        var personId = store.PersonId[person];
                        if (personId < 0) continue;
                        _crowd.CancelSpawn(personId);
                        _crowd.MarkDead(personId);
                    }
                }
            }
            finally
            {
                _releasingBodies = false;
            }

            // Those calls raise despawn/cancel callbacks for the old store; they must not reach the new planner.
            _eventCount = 0;
            DiscardZombieEvents();
        }

        private void DiscardZombieEvents()
        {
            if (_zombies == null || !_zombies.IsAvailable) return;
            while (_zombies.DrainEvents(_zombieEvents) == _zombieEvents.Length)
            {
            }
        }
    }
}
