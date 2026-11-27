using System;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    /// <summary>A moving launch with fixed standing places and timed boarding at its two terminals.</summary>
    internal sealed partial class RegionalFerryBoat : IDisposable
    {
        private const float BoardingReach = 2.6f;
        private const int Capacity = 4;
        private static readonly float PassengerDeck = RegionalFerryBoatLayout.DeckAboveWaterMeters;
        private static readonly Vector3[] PassengerPlaces =
        {
            new(0.0f, PassengerDeck, -1.5f),
            new(-0.65f, PassengerDeck, -2.55f),
            new(0.65f, PassengerDeck, -2.55f),
            new(0.68f, PassengerDeck, -1.15f)
        };

        private readonly WorldBuilderService _world;
        private readonly RegionalFerryService _service;
        private readonly RegionalFerryDock _from;
        private readonly RegionalFerryDock _to;
        private readonly Transform _hull;
        private readonly RegionalTransitPassenger[] _passengers = new RegionalTransitPassenger[Capacity];
        private RegionalFerryBoatPose _pose;
        private double _minute;

        public RegionalFerryBoat(WorldBuilderService world, RegionalFerryService service, RegionalFerryDock from,
            RegionalFerryDock to, Transform parent)
        {
            _world = world;
            _service = service;
            _from = from;
            _to = to;
            _hull = new GameObject("Passenger launch " + service.Id.ToString("x16")).transform;
            _hull.SetParent(parent, false);
            BuildLaunch();
            Tick(0d);
        }

        public void Tick(double minute)
        {
            _minute = minute;
            _pose = RegionalFerryBoatLayout.Sample(_service, _from, _to, minute);
            var heading = new Vector3(_pose.ForwardXZ.x, 0f, _pose.ForwardXZ.y);
            _hull.SetPositionAndRotation(new Vector3(_pose.PositionXZ.x, _world.FerrySeaLevel, _pose.PositionXZ.y),
                Quaternion.LookRotation(heading));
            if (_gangway != null && _gangway.activeSelf != (_pose.DockedLandingId != 0))
                _gangway.SetActive(_pose.DockedLandingId != 0);
            for (var i = 0; i < _passengers.Length; i++)
            {
                var passenger = _passengers[i];
                if (passenger != null && (passenger.Actor == null || !passenger.Actor.IsAlive))
                    Release(i, passenger, SavePosition(passenger));
            }
        }

        public bool HasPassenger(Unit unit) => FindPassenger(unit) >= 0;

        public bool TryBoard(Unit actor, out string status)
        {
            status = null;
            if (!FindNearbyBoardingPoint(actor.transform.position, out var dock))
                return false;
            if (_pose.DockedLandingId != dock.Id)
            {
                var ready = (int)Math.Ceiling(_minute);
                status = _service.TryTravel(dock.Id, ready, out var next)
                    ? $"Ferry departs at {next.DepartureMinute / 60 % 24:00}:{next.DepartureMinute % 60:00}."
                    : "The ferry is unavailable.";
                return true;
            }

            var slot = Array.IndexOf(_passengers, null);
            if (slot < 0 || !_service.TryTravel(dock.Id, (int)_pose.NextDepartureMinute, out var trip))
            {
                status = "The ferry is full.";
                return true;
            }
            var position = actor.transform.position;
            if (!_world.CanUseFerry(trip) || !TryShorePoint(dock, out var shore) ||
                !actor.TryGetComponent<NavMeshAgent>(out var agent) || !agent.isOnNavMesh)
            {
                status = "The ferry landing is unavailable.";
                return true;
            }

            _passengers[slot] = new RegionalTransitPassenger(actor, agent, shore, position);
            _passengers[slot].Board(_hull, PassengerPlaces[slot]);
            status = "Aboard. Press interact to disembark when docked.";
            return true;
        }

        public bool TryDisembark(Unit actor, out string status)
        {
            var slot = FindPassenger(actor);
            var passenger = _passengers[slot];
            if (_pose.DockedLandingId == 0)
            {
                status = "Stay aboard until the ferry docks.";
                return true;
            }

            var dock = _pose.DockedLandingId == _from.Id ? _from : _to;
            if (!TryExitPoint(passenger, dock, out var landing))
            {
                status = "The pier is still loading. Try again before departure.";
                return true;
            }

            Release(slot, passenger, landing);
            status = "Disembarked.";
            return true;
        }

        public bool TryGetPassengerShore(Unit unit, out Vector3 position)
        {
            var slot = FindPassenger(unit);
            position = slot >= 0 ? SavePosition(_passengers[slot]) : default;
            return slot >= 0;
        }

        private Vector3 SavePosition(RegionalTransitPassenger passenger)
        {
            var dock = _pose.DockedLandingId == _to.Id ? _to : _from;
            return _pose.DockedLandingId != 0 && TryShorePoint(dock, out var point) ? point : passenger.Shore;
        }

        private bool FindNearbyBoardingPoint(Vector3 point, out RegionalFerryDock dock)
        {
            dock = _from;
            if (IsNearPierTip(point, dock))
                return true;
            dock = _to;
            return IsNearPierTip(point, dock);
        }

        private bool IsNearPierTip(Vector3 point, RegionalFerryDock dock)
        {
            var deck = _world.FerrySeaLevel + RegionalFerryBoatLayout.DeckAboveWaterMeters;
            return Mathf.Abs(point.y - deck) < 1.6f &&
                (new Vector2(point.x, point.z) - dock.BoardingXZ).sqrMagnitude <= BoardingReach * BoardingReach;
        }

        private bool TryExitPoint(RegionalTransitPassenger passenger, RegionalFerryDock dock, out Vector3 landing)
        {
            var target = new Vector3(dock.BoardingXZ.x, _world.FerrySeaLevel + RegionalFerryBoatLayout.DeckAboveWaterMeters,
                dock.BoardingXZ.y);
            var filter = new NavMeshQueryFilter { agentTypeID = passenger.AgentType, areaMask = passenger.Areas };
            if (NavMesh.SamplePosition(target, out var hit, 1.25f, filter) && Mathf.Abs(hit.position.y - target.y) < 0.55f)
            {
                landing = hit.position;
                return true;
            }

            // The unit may be returning to its own boarding pier while the far-side tile is loading.
            landing = passenger.Boarding;
            return (new Vector2(landing.x, landing.z) - dock.BoardingXZ).sqrMagnitude <= BoardingReach * BoardingReach &&
                NavMesh.SamplePosition(landing, out _, 0.6f, filter);
        }

        private bool TryShorePoint(RegionalFerryDock dock, out Vector3 point)
        {
            var session = _world.Session;
            point = default;
            if (session.TileSizeMeters <= 0f || _world.TileCatalog == null)
                return false;
            var tileXY = (dock.ShoreXZ - session.WorldOriginXZ) / session.TileSizeMeters;
            var coord = new WorldTileCoord(Mathf.FloorToInt(tileXY.x), Mathf.FloorToInt(tileXY.y));
            if (!_world.TileCatalog.TryGetTile(coord, out var info) || info.Terrain == null)
                return false;
            var terrain = info.Terrain;
            point = new Vector3(dock.ShoreXZ.x, 0f, dock.ShoreXZ.y);
            point.y = terrain.SampleHeight(point) + terrain.transform.position.y;
            return true;
        }

        private int FindPassenger(Unit unit)
        {
            for (var i = 0; i < _passengers.Length; i++)
                if (_passengers[i] != null && _passengers[i].Actor == unit)
                    return i;
            return -1;
        }

        private void Release(int index, RegionalTransitPassenger passenger, Vector3 position)
        {
            _passengers[index] = null;
            passenger.Release(position);
        }

        public void Dispose()
        {
            for (var i = 0; i < _passengers.Length; i++)
                if (_passengers[i] is { } passenger)
                    Release(i, passenger, SavePosition(passenger));
            DisposeLaunch();
            if (_hull != null)
                UnityEngine.Object.Destroy(_hull.gameObject);
        }
    }
}
