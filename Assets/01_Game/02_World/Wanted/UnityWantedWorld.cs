// UnityWantedWorld: the host half of IWantedWorld. Every question the pure core asks is answered from live
// Unity data or from a typed partner call; nothing here mutates game state. This type lives in Zombera.World,
// which references Population (same assembly), Zombera.AI (PerceptionService) and Core (ledger/AwarenessTable),
// so no reflection and no int-literal enum tests are needed.
using System.Collections.Generic;
using UnityEngine;
using Zombera.AI.Perception;
using Zombera.Characters;
using Zombera.Interiors;
using Zombera.Perception;
using Zombera.Wanted;
using Zombera.World.Crowd;
using Zombera.World.Population;

namespace Zombera.Wanted.Host
{
    public sealed class UnityWantedWorld : IWantedWorld
    {
        private const float PersonCacheSeconds = 1f;
        private const int PersonCacheLimit = 1024;
        private const float RouteToleranceMeters = 0.5f;
        private const int MaxStationProbe = 32;

        private struct PersonEntry
        {
            public PopulationPersonView Value;
            public bool Found;
            public float ExpiresAt;
        }

        private struct RouteEntry
        {
            public float FromX;
            public float FromZ;
            public float ToX;
            public float ToZ;
            public float Meters;
            public bool Valid;
        }

        private readonly WantedUnitRegistry _units;
        private readonly Dictionary<int, PersonEntry> _personCache = new(64);
        private readonly List<int> _officerObserverIds = new(32);
        private readonly RouteEntry[] _routeCache = new RouteEntry[4];
        private int _routeCursor;
        private AwarenessTable _awareness;

        public UnityWantedWorld(WantedUnitRegistry units)
        {
            _units = units ?? new WantedUnitRegistry();
        }

        public WantedUnitRegistry Units => _units;

        /// <summary>
        ///     Road-distance provider. Null by default (LIVE has no Traffic), which makes the core fall back to
        ///     straight-line distance. WantedTrafficRouteSource installs the road-aware implementation.
        /// </summary>
        public IWantedRouteSource Routes { get; set; }

        public void RefreshUnits()
        {
            _units.Refresh();
        }

        public void ResetCaches()
        {
            _units.Clear();
            _personCache.Clear();
            _awareness = null;
            for (int i = 0; i < _routeCache.Length; i++) _routeCache[i] = default;
        }

        // w3b seam: the officer spawner registers every police observer id here. Empty in w3a, which is why
        // AnyAlerted is always false and a response always runs its full arrival clock.
        public void RegisterOfficerObserver(int observerId)
        {
            if (observerId == 0 || _officerObserverIds.Contains(observerId)) return;
            _officerObserverIds.Add(observerId);
        }

        public void ClearOfficerObservers()
        {
            _officerObserverIds.Clear();
        }

        // w3b: a retired officer's id must stop answering awareness queries, otherwise a pooled id would keep
        // a stale Alerted/LKP pair alive for every later search.
        public void UnregisterOfficerObserver(int observerId)
        {
            if (observerId == 0) return;
            _officerObserverIds.Remove(observerId);
        }

        // ── IWantedWorld ─────────────────────────────────────────────────────────────────────────────

        public bool TryGetObserver(long observerKey, out ObserverView view)
        {
            view = default;
            if (WantedKeys.IsPersonKey(observerKey))
            {
                int personId = WantedKeys.PersonIdOf(observerKey);
                if (!TryGetPerson(personId, out PopulationPersonView person))
                    return false;
                view.Alive = IsLivePerson(person.State);
                view.Incapacitated = person.State == PersonState.Collapsed;
                view.X = person.PositionXZ.x;
                view.Z = person.PositionXZ.y;
                // A population record only freezes a position when the body despawns, so a live body's own
                // transform is the current source; without it FleeDistanceExceeded can fire at once.
                CivilianCrowdSystem crowd = CivilianCrowdSystem.Active;
                if (crowd != null && crowd.TryGetLivePersonPosition(personId, out Vector3 live))
                {
                    view.X = live.x;
                    view.Z = live.z;
                }
                return true;
            }

            if (!_units.TryGet(observerKey, out Unit unit)) return false;
            view.Alive = unit.IsAlive;
            view.Incapacitated = false;
            Vector3 position = unit.transform.position;
            view.X = position.x;
            view.Z = position.z;
            return true;
        }

        public bool TryGetPerpetrator(long targetKey, out PerpetratorView view)
        {
            view = default;
            if (!_units.TryGet(targetKey, out Unit unit)) return false;

            Vector3 position = unit.transform.position;
            view.Exists = true;
            view.X = position.x;
            view.Z = position.z;
            view.HouseId = -1;
            if (HouseRegistry.TryGetHouseAt(position, out HouseHandle house) && house.IsValid)
            {
                view.HouseId = house.Id;
                view.InsideClosedHouse = !HouseRegistry.IsDoorOpen(house.Id, HouseHandle.FrontDoor);
            }
            return true;
        }

        public bool TryGetPoliceAwareness(long targetKey, out PoliceAwareness view)
        {
            view = default;
            if (_officerObserverIds.Count == 0) return true;
            if (!_units.TryGet(targetKey, out Unit target)) return true;

            if (_awareness == null)
            {
                PerceptionService perception = PerceptionService.Instance;
                if (perception != null) _awareness = perception.Awareness;
            }
            if (_awareness == null) return true;

            int targetId = target.gameObject.GetInstanceID();
            for (int i = 0; i < _officerObserverIds.Count; i++)
            {
                int observerId = _officerObserverIds[i];
                if (_awareness.StateOf(observerId, targetId) == AwarenessState.Alerted) view.AnyAlerted = true;
                if (!_awareness.TryGetLastKnown(observerId, targetId, out PVec2 known)) continue;
                view.HasLastKnown = true;
                view.LastKnownX = known.X;
                view.LastKnownZ = known.Z;
            }
            return true;
        }

        public CityContext GetCity(float x, float z)
        {
            var city = default(CityContext);
            PopulationService population = PopulationService.Instance;
            if (population == null) return city;
            if (!population.TryGetCityOrdinalAt(new Vector2(x, z), out int ordinal)) return city;

            if (population.TryGetCityOutbreak(ordinal, out CityOutbreakView outbreak))
            {
                city.Collapse01 = outbreak.Collapse01;
            }
            if (population.TryGetCityPolice(ordinal, out CityPoliceView police))
            {
                city.LivingOfficers = police.OfficersAlive;
            }
            QueryNearestStation(population, ordinal, x, z, ref city);
            return city;
        }

        public float EstimateRouteMeters(float fromX, float fromZ, float toX, float toZ)
        {
            if (TryGetCachedRoute(fromX, fromZ, toX, toZ, out float cached)) return cached;

            IWantedRouteSource routes = Routes;
            if (routes == null) return -1f;
            var from = new Vector3(fromX, 0f, fromZ);
            var to = new Vector3(toX, 0f, toZ);
            if (!routes.TryMeasureRoute(from, to, out float meters)) return -1f;
            StoreRoute(fromX, fromZ, toX, toZ, meters);
            return meters;
        }

        // ── Partner role lookups used by the witness adapter ─────────────────────────────────────────

        public bool TryGetPerson(int personId, out PopulationPersonView person)
        {
            float now = Time.unscaledTime;
            if (_personCache.TryGetValue(personId, out PersonEntry entry) && now < entry.ExpiresAt)
            {
                person = entry.Value;
                return entry.Found;
            }

            person = default;
            bool found = false;
            PopulationService population = PopulationService.Instance;
            if (population != null) found = population.TryGetPerson(personId, out person);
            if (!found) person = default;

            if (_personCache.Count >= PersonCacheLimit) _personCache.Clear();
            _personCache[personId] = new PersonEntry
            {
                Value = person, Found = found, ExpiresAt = now + PersonCacheSeconds
            };
            return found;
        }

        public bool IsPolicePerson(int personId)
        {
            return TryGetPerson(personId, out PopulationPersonView person)
                   && person.Occupation == PersonOccupation.Police;
        }

        public bool IsPoliceUnit(Unit unit)
        {
            return unit != null && unit.GetComponent<PoliceOfficerTag>() != null;
        }

        public bool TryGetUnitByInstanceId(int instanceId, out Unit unit)
        {
            return _units.TryGetByInstanceId(instanceId, out unit);
        }

        /// <summary>Host-side role check for a ledger observer key that names a live unit.</summary>
        public bool IsZombieInstance(int instanceId)
        {
            return _units.IsZombieInstance(instanceId);
        }

        public bool TryGetUnit(long key, out Unit unit)
        {
            return _units.TryGet(key, out unit);
        }

        // ── Internals ────────────────────────────────────────────────────────────────────────────────

        /// <summary>
        ///     Alive outside, sick, collapsed or sheltering. This mirrors the previous host's rule exactly
        ///     (it accepted states Alive/Infected/Collapsed/Sheltering); <see cref="PersonState.Collapsed" /> is
        ///     also reported as incapacitated, which is what silences a downed observer.
        /// </summary>
        private static bool IsLivePerson(PersonState state)
        {
            return state == PersonState.Alive
                   || state == PersonState.Infected
                   || state == PersonState.Collapsed
                   || state == PersonState.Sheltering;
        }

        private static void QueryNearestStation(PopulationService population, int ordinal, float x, float z,
            ref CityContext city)
        {
            float best = float.MaxValue;
            for (int index = 0; index < MaxStationProbe; index++)
            {
                if (!population.TryGetPoliceStation(ordinal, index, out PoliceStationView station)) break;
                float dx = station.X - x;
                float dz = station.Z - z;
                float distance = dx * dx + dz * dz;
                if (distance >= best) continue;
                best = distance;
                city.HasStation = true;
                city.StationX = station.X;
                city.StationZ = station.Z;
            }
        }

        // ── Route cache (per dispatch, never per frame) ──────────────────────────────────────────────

        private bool TryGetCachedRoute(float fromX, float fromZ, float toX, float toZ, out float meters)
        {
            for (int i = 0; i < _routeCache.Length; i++)
            {
                ref RouteEntry entry = ref _routeCache[i];
                if (!entry.Valid) continue;
                if (Mathf.Abs(entry.FromX - fromX) > RouteToleranceMeters) continue;
                if (Mathf.Abs(entry.FromZ - fromZ) > RouteToleranceMeters) continue;
                if (Mathf.Abs(entry.ToX - toX) > RouteToleranceMeters) continue;
                if (Mathf.Abs(entry.ToZ - toZ) > RouteToleranceMeters) continue;
                meters = entry.Meters;
                return true;
            }
            meters = -1f;
            return false;
        }

        private void StoreRoute(float fromX, float fromZ, float toX, float toZ, float meters)
        {
            ref RouteEntry entry = ref _routeCache[_routeCursor];
            entry.FromX = fromX;
            entry.FromZ = fromZ;
            entry.ToX = toX;
            entry.ToZ = toZ;
            entry.Meters = meters;
            entry.Valid = true;
            _routeCursor = (_routeCursor + 1) % _routeCache.Length;
        }
    }
}
