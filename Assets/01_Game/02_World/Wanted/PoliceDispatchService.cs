// PoliceDispatchService: consumes PoliceDispatched / PoliceArrived, spawns officers on foot with no Traffic
// partner (40-60 m away, out of the perpetrator's sight), pools them, ticks their brains on a staggered
// interval, and retires them on Cleared / Gone / out of range. Traffic, Dialogue and Inventory plug in through
// the seams in PolicePartnerSeams.cs; each real adapter is a separate diff.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Data;
using Zombera.Factions;
using Zombera.Systems;
using Zombera.Wanted;
using Zombera.World.Regions;

namespace Zombera.Wanted.Host
{
    public sealed partial class PoliceDispatchService : IDisposable
    {
        private const int SightHitCapacity = 8;
        private const float CarFallbackSeconds = 5f;

        private sealed class Ticket
        {
            public long TargetKey;
            public Unit Perpetrator;
            public int Stars;
            public int Cars;
            public int Officers;
            public int Spawned;
            public int OfficersPerCar;
            public float SpawnAt;
            public float CarsRequestedAt;
            public bool CarsRequested;
            public bool FootFallback;
            public string StationHouseId = string.Empty;
        }

        private sealed class CarRequest
        {
            public int CarId;
            public Ticket Ticket;
        }

        private readonly UnityWantedWorld _world;
        private readonly WantedTuning _tuning;
        private readonly List<Ticket> _tickets = new(8);
        private readonly List<PoliceOfficerBrain> _active = new(16);
        private readonly Queue<PoliceOfficerBrain> _pool = new(16);
        private readonly List<CarRequest> _carRequests = new(8);
        private readonly List<Unit> _zombies = new(64);
        private readonly List<Unit> _allUnits = new(512);
        private readonly RaycastHit[] _sightHits = new RaycastHit[SightHitCapacity];
        private readonly WeaponData[] _weapons = new WeaponData[4];

        private IPoliceCarSource _carSource;
        private IPoliceStopPresenter _stopPresenter = NullPoliceStopPresenter.Instance;
        private IStolenGoodsConfiscator _confiscator = NullStolenGoodsConfiscator.Instance;
        private GameObject _poolRoot;
        private GameObject _activeRoot;
        private Unit _officerPrefab;
        private float _now;
        private int _spawnCounter;
        private bool _loggedNoPrefab;
        private bool _loggedCap;

        public PoliceDispatchService(UnityWantedWorld world, WantedTuning tuning)
        {
            _world = world;
            _tuning = tuning ?? WantedTuning.CreateDefault();
        }

        public WantedTuning Tuning => _tuning;

        public Unit OfficerPrefab
        {
            get => _officerPrefab;
            set => _officerPrefab = value;
        }

        public int ActiveOfficerCount => _active.Count;

        public void InstallCarSource(IPoliceCarSource source)
        {
            if (ReferenceEquals(_carSource, source)) return;
            DetachCarSource();
            _carSource = source;
            if (_carSource == null) return;
            _carSource.CarArrived += OnCarArrived;
            _carSource.CarFailed += OnCarFailed;
        }

        public void InstallStopPresenter(IPoliceStopPresenter presenter)
        {
            _stopPresenter = presenter ?? NullPoliceStopPresenter.Instance;
        }

        public void InstallConfiscator(IStolenGoodsConfiscator confiscator)
        {
            _confiscator = confiscator ?? NullStolenGoodsConfiscator.Instance;
        }

        // ── WantedService events ────────────────────────────────────────────────────────────────────

        public void OnDispatched(in WantedEvent e, float now)
        {
            if (!DispatchPlanner.TryPlan(in e, _tuning, out DispatchPlan plan)) return;
            _now = now;
            Ticket ticket = FindTicket(e.TargetKey);
            if (ticket == null)
            {
                ticket = new Ticket
                {
                    TargetKey = e.TargetKey,
                    Perpetrator = ResolveUnit(e.TargetKey),
                    SpawnAt = now + plan.ArrivalSeconds
                };
                _tickets.Add(ticket);
            }
            ticket.Stars = Mathf.Max(ticket.Stars, e.Stars);
            ticket.Cars += plan.Cars;
            ticket.Officers += plan.Officers;
            ticket.OfficersPerCar = ticket.Cars > 0
                ? Mathf.CeilToInt((float)ticket.Officers / ticket.Cars)
                : Mathf.Max(1, ticket.Officers);
            if (plan.ArrivalSeconds <= 0f) ticket.SpawnAt = Mathf.Min(ticket.SpawnAt, now);
        }

        public void OnPoliceArrived(long targetKey, float now)
        {
            _now = now;
            Ticket ticket = FindTicket(targetKey);
            if (ticket == null) return;
            ticket.SpawnAt = Mathf.Min(ticket.SpawnAt, now);
            AdvanceTicket(ticket, now);
        }

        public void OnCleared(long targetKey)
        {
            Ticket ticket = FindTicket(targetKey);
            if (ticket != null) CloseTicket(ticket);
        }

        public void Tick(float now)
        {
            _now = now;
            if (_active.Count == 0 && _tickets.Count == 0) return;
            RefreshZombies();
            if (_tickets.Count > 0)
            {
                for (int i = _tickets.Count - 1; i >= 0; i--) AdvanceTicket(_tickets[i], now);
            }
            TickBrains(now);
        }

        // ── Partner calls used by the brain ─────────────────────────────────────────────────────────

        public bool PresentStop(Unit officer, Unit target, int stars)
        {
            return _stopPresenter != null && _stopPresenter.TryPresentStop(officer, target, stars);
        }

        public void ApplyStop(Unit target, in StopResult result, string stationHouseId)
        {
            if (target == null) return;
            if (result.Confiscate && _confiscator != null)
                _confiscator.ConfiscateStolen(target, stationHouseId);
            WantedStars.ApplyStopResult(target, in result);
        }

        public bool TryGetNearestZombie(Vector3 position, out Unit zombie, out float distance)
        {
            zombie = null;
            distance = float.MaxValue;
            for (int i = 0; i < _zombies.Count; i++)
            {
                Unit candidate = _zombies[i];
                if (candidate == null || !candidate.IsAlive) continue;
                float next = Vector3.Distance(position, candidate.transform.position);
                if (next >= distance) continue;
                distance = next;
                zombie = candidate;
            }
            if (zombie != null) return true;
            distance = 0f;
            return false;
        }

        public WeaponSystem EnsureWeaponSystem(Unit unit)
        {
            if (unit == null) return null;
            WeaponSystem weapon = unit.GetComponent<WeaponSystem>();
            return weapon != null ? weapon : unit.gameObject.AddComponent<WeaponSystem>();
        }

        public WeaponData ResolveWeapon(OfficerWeaponTier tier)
        {
            int index = (int)tier;
            if (index <= 0 || index >= _weapons.Length) return null;
            if (_weapons[index] != null) return _weapons[index];
            _weapons[index] = CreateWeapon(tier);
            return _weapons[index];
        }

        public void Retire(PoliceOfficerBrain brain)
        {
            if (brain == null) return;
            ReturnToPool(brain);
        }

        // ── Tickets ────────────────────────────────────────────────────────────────────────────────

        private void AdvanceTicket(Ticket ticket, float now)
        {
            if (ticket == null) return;
            if (ticket.Perpetrator == null || !ticket.Perpetrator.IsAlive)
            {
                CloseTicket(ticket);
                return;
            }
            if (ticket.Spawned >= ticket.Officers) return;
            if (now < ticket.SpawnAt) return;

            if (UsesCars(ticket) && !ticket.FootFallback)
            {
                if (!ticket.CarsRequested)
                {
                    ticket.CarsRequestedAt = now;
                    RequestCars(ticket, now);
                }
                if (!ticket.FootFallback && now < ticket.CarsRequestedAt + CarFallbackSeconds) return;
                ticket.FootFallback = true;
            }
            SpawnFoot(ticket, now);
        }

        private bool UsesCars(Ticket ticket)
        {
            return _carSource != null && _carSource.IsAvailable && ticket.Cars > 0;
        }

        private void RequestCars(Ticket ticket, float now)
        {
            ticket.CarsRequested = true;
            Vector3 destination = ticket.Perpetrator.transform.position;
            int requested = 0;
            for (int i = 0; i < ticket.Cars; i++)
            {
                if (!_carSource.TryRequestCar(destination, ticket.Stars, out int carId)) continue;
                _carRequests.Add(new CarRequest { CarId = carId, Ticket = ticket });
                requested++;
            }
            if (requested > 0) return;
            ticket.FootFallback = true;
            ticket.SpawnAt = now;
        }

        private void SpawnFoot(Ticket ticket, float now)
        {
            int remaining = ticket.Officers - ticket.Spawned;
            for (int i = 0; i < remaining; i++)
            {
                if (_active.Count >= _tuning.OfficerMaxActive)
                {
                    LogCapOnce();
                    return;
                }
                if (!TryFindSpawnPoint(ticket.Perpetrator.transform.position, out Vector3 point)) continue;
                if (SpawnOfficer(ticket, point, i, now) == null) continue;
                ticket.Spawned++;
            }
        }

        private void SpawnAtCurb(Ticket ticket, Vector3 curbPoint, Vector3 doorSide, float now)
        {
            // Traffic reports the curb y as 0 until its v9b, so the raw y is never trusted: ground the
            // point first, then snap it to the NavMesh, and fall back to the foot spawn for this ticket if
            // either fails.
            if (!TryGroundPoint(curbPoint, out Vector3 grounded))
            {
                FallBackToFoot(ticket, now, "no ground under the curb point");
                return;
            }
            Vector3 side = doorSide.sqrMagnitude > 0.0001f ? doorSide.normalized : Vector3.right;
            int remaining = ticket.Officers - ticket.Spawned;
            int perCar = Mathf.Max(1, ticket.OfficersPerCar);
            int count = Mathf.Min(perCar, remaining);
            for (int i = 0; i < count; i++)
            {
                if (_active.Count >= _tuning.OfficerMaxActive)
                {
                    LogCapOnce();
                    return;
                }
                Vector3 point = grounded + side * (1.2f + i * 0.6f);
                if (!NavMesh.SamplePosition(point, out NavMeshHit hit, 4f, NavMesh.AllAreas))
                {
                    FallBackToFoot(ticket, now, "no NavMesh near the curb point");
                    return;
                }
                if (SpawnOfficer(ticket, hit.position, i, now) == null) continue;
                ticket.Spawned++;
            }
        }

        private void CloseTicket(Ticket ticket)
        {
            ReleaseCarsFor(ticket);
            RetireOfficersFor(ticket.TargetKey);
            _tickets.Remove(ticket);
        }

        private Ticket FindTicket(long targetKey)
        {
            for (int i = 0; i < _tickets.Count; i++)
            {
                if (_tickets[i].TargetKey == targetKey) return _tickets[i];
            }
            return null;
        }

        // ── Cars ───────────────────────────────────────────────────────────────────────────────────

        private void OnCarArrived(int carId, Vector3 curbPoint, Vector3 doorSide)
        {
            CarRequest request = TakeCarRequest(carId);
            if (request == null) return;
            SpawnAtCurb(request.Ticket, curbPoint, doorSide, _now);
        }

        private void OnCarFailed(int carId)
        {
            CarRequest request = TakeCarRequest(carId);
            if (request == null) return;
            request.Ticket.FootFallback = true;
            request.Ticket.SpawnAt = _now;
        }

        private CarRequest TakeCarRequest(int carId)
        {
            for (int i = 0; i < _carRequests.Count; i++)
            {
                if (_carRequests[i].CarId != carId) continue;
                CarRequest request = _carRequests[i];
                _carRequests.RemoveAt(i);
                return request;
            }
            return null;
        }

        private void ReleaseCarsFor(Ticket ticket)
        {
            for (int i = _carRequests.Count - 1; i >= 0; i--)
            {
                if (!ReferenceEquals(_carRequests[i].Ticket, ticket)) continue;
                _carSource?.ReleaseCar(_carRequests[i].CarId);
                _carRequests.RemoveAt(i);
            }
        }

        private void DetachCarSource()
        {
            if (_carSource == null) return;
            _carSource.CarArrived -= OnCarArrived;
            _carSource.CarFailed -= OnCarFailed;
            _carSource = null;
        }


        // ── Lifecycle ─────────────────────────────────────────────────────────────────────────────

        /// <summary>World entry/exit: retire every officer, release every car, forget every ticket.</summary>
        public void Reset()
        {
            for (int i = _active.Count - 1; i >= 0; i--) ReturnToPool(_active[i]);
            _active.Clear();
            for (int i = _tickets.Count - 1; i >= 0; i--) ReleaseCarsFor(_tickets[i]);
            _tickets.Clear();
            while (_pool.Count > 0)
            {
                PoliceOfficerBrain brain = _pool.Dequeue();
                if (brain != null) UnityEngine.Object.Destroy(brain.gameObject);
            }
            for (int i = 0; i < _weapons.Length; i++)
            {
                if (_weapons[i] == null) continue;
                UnityEngine.Object.Destroy(_weapons[i]);
                _weapons[i] = null;
            }
            if (_activeRoot != null)
            {
                UnityEngine.Object.Destroy(_activeRoot);
                _activeRoot = null;
            }
            if (_poolRoot != null)
            {
                UnityEngine.Object.Destroy(_poolRoot);
                _poolRoot = null;
            }
            _spawnCounter = 0;
            _loggedCap = false;
        }

        public void Dispose()
        {
            Reset();
            DetachCarSource();
        }

        /// <summary>
        ///     Play-mode exit teardown. Returns every active officer to the pool first (which unregisters its
        ///     UnityWantedWorld observer id) and then destroys the pooled officers, the runtime weapons and both
        ///     roots immediately. DestroyImmediate is deliberate: the Editor drops HideAndDontSave objects only
        ///     at domain reload, and a deferred Destroy is not guaranteed to run while the application quits.
        ///     Idempotent: on a second call every list is empty and both root fields are already null.
        /// </summary>
        public void TeardownForPlayExit()
        {
            for (int i = _active.Count - 1; i >= 0; i--) ReturnToPool(_active[i]);
            _active.Clear();
            _tickets.Clear();
            _carRequests.Clear();
            while (_pool.Count > 0)
            {
                PoliceOfficerBrain brain = _pool.Dequeue();
                if (brain != null) UnityEngine.Object.DestroyImmediate(brain.gameObject);
            }
            for (int i = 0; i < _weapons.Length; i++)
            {
                if (_weapons[i] == null) continue;
                UnityEngine.Object.DestroyImmediate(_weapons[i]);
                _weapons[i] = null;
            }
            DestroyRootImmediate(ref _activeRoot);
            DestroyRootImmediate(ref _poolRoot);
        }

        private static void DestroyRootImmediate(ref GameObject root)
        {
            GameObject target = root;
            root = null;
            if (target != null) UnityEngine.Object.DestroyImmediate(target);
        }
    }
}
