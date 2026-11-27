using System;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World
{
    internal sealed partial class RegionalBusVehicle : IDisposable
    {
        private const float BoardingReach = 2.5f;
        private const float FloorHeight = 0.58f;
        private readonly RegionalBusService _service;
        private readonly RegionalBusRoadSurface _surface;
        private readonly Stop _from;
        private readonly Stop _to;
        private readonly Transform _bus;
        private readonly RegionalTransitPassenger[] _passengers = new RegionalTransitPassenger[6];
        private RegionalBusPose _pose;
        private bool _onLoadedRoad;

        private readonly struct Stop
        {
            public ulong Id { get; }
            public Vector2 Platform { get; }
            public string Name { get; }

            public Stop(RegionalSite site, string name)
            {
                Id = site.Id;
                Platform = RegionalBusVehicleLayout.PlatformXZ(site);
                Name = name;
            }
        }

        public RegionalBusVehicle(RegionalBusRoadSurface surface, RegionalBusService service,
            RegionalSite from, RegionalSite to, string fromName, string toName, Transform parent)
        {
            _surface = surface;
            _service = service;
            _from = new Stop(from, fromName);
            _to = new Stop(to, toName);
            _bus = new GameObject("Regional bus " + service.Id.ToString("x16")).transform;
            _bus.SetParent(parent, false);
            BuildBus();
            SetBusVisible(false);
        }

        public void Tick(double minute)
        {
            _pose = _service.SampleVehicle(minute);
            _onLoadedRoad = _surface.TryRoadPoint(_pose, out var point, out var heading);
            if (_onLoadedRoad)
                _bus.SetPositionAndRotation(point, Quaternion.LookRotation(heading));

            // Keep parented units active during terrain streaming.
            SetBusVisible(_onLoadedRoad || Array.Exists(_passengers, passenger => passenger != null));
            UpdateDoors();
            for (var i = 0; i < _passengers.Length; i++)
            {
                var passenger = _passengers[i];
                if (passenger != null && (passenger.Actor == null || !passenger.Actor.IsAlive))
                    Release(i, SavePosition(passenger));
            }
        }

        public bool HasPassenger(Unit actor) => FindPassenger(actor) >= 0;

        public bool TryBoard(Unit actor, out string status)
        {
            status = null;
            if (!CanTransfer || !TryPlatform(ActiveStop, out var platform) ||
                (actor.transform.position - platform).sqrMagnitude > BoardingReach * BoardingReach)
                return false;
            var slot = Array.IndexOf(_passengers, null);
            if (slot < 0)
            {
                status = "This bus is full.";
                return true;
            }
            if (!actor.TryGetComponent<NavMeshAgent>(out var agent) || !agent.enabled || !agent.isOnNavMesh)
            {
                status = "Move onto the stop path to board.";
                return true;
            }
            var position = actor.transform.position;
            var rider = new RegionalTransitPassenger(actor, agent, position, position);
            _passengers[slot] = rider;
            rider.Board(_bus, new Vector3(slot % 2 == 0 ? -0.62f : 0.62f, FloorHeight, 0.3f - slot / 2 * 0.95f));
            var destination = ActiveStop.Id == _from.Id ? _to.Name : _from.Name;
            status = $"Aboard for {destination}. Press interact at a stop to get off.";
            return true;
        }

        public bool TryGetNextDeparture(Vector3 actor, int minute, out int departure, out string destination)
        {
            departure = default;
            destination = null;
            if (!IsNearStop(actor, _from, out var stop) && !IsNearStop(actor, _to, out stop))
                return false;
            if (!_service.TryTravel(stop, minute, out var trip))
                return false;
            departure = trip.DepartureMinute;
            destination = stop == _from.Id ? _to.Name : _from.Name;
            return true;
        }

        public bool TryDisembark(Unit actor, out string status)
        {
            var slot = FindPassenger(actor);
            if (slot < 0)
            {
                status = null;
                return false;
            }
            if (!CanTransfer)
            {
                status = "Stay aboard until the bus stops and opens its doors.";
                return true;
            }
            if (!TryExitPoint(_passengers[slot], out var point))
            {
                status = "The stop path is unavailable. Stay aboard until it opens.";
                return true;
            }
            Release(slot, point);
            status = "Disembarked at the bus stop.";
            return true;
        }

        public bool TryGetSavePosition(Unit actor, out Vector3 point)
        {
            var slot = FindPassenger(actor);
            point = slot >= 0 ? SavePosition(_passengers[slot]) : default;
            return slot >= 0;
        }

        public void Dispose()
        {
            for (var i = 0; i < _passengers.Length; i++)
                if (_passengers[i] is { } passenger)
                    Release(i, SavePosition(passenger));
            DisposeBus();
            if (_bus != null)
                UnityEngine.Object.Destroy(_bus.gameObject);
        }

        private bool CanTransfer => _onLoadedRoad && _pose.DoorsOpen && _pose.StopId != 0;
        private Stop ActiveStop => _pose.StopId == _to.Id ? _to : _from;

        private bool TryPlatform(Stop stop, out Vector3 point) => _surface.TryTerrainPoint(stop.Platform, out point);

        private bool IsNearStop(Vector3 actor, Stop stop, out ulong id)
        {
            id = stop.Id;
            return TryPlatform(stop, out var platform) &&
                (actor - platform).sqrMagnitude <= BoardingReach * BoardingReach;
        }

        private bool TryExitPoint(RegionalTransitPassenger passenger, out Vector3 point)
        {
            point = default;
            if (!TryPlatform(ActiveStop, out var platform))
                return false;
            var filter = new NavMeshQueryFilter { agentTypeID = passenger.AgentType, areaMask = passenger.Areas };
            if (!NavMesh.SamplePosition(platform, out var hit, 0.9f, filter) ||
                Mathf.Abs(hit.position.y - platform.y) > 0.55f)
                return false;
            point = hit.position;
            return true;
        }

        private Vector3 SavePosition(RegionalTransitPassenger passenger) =>
            CanTransfer && TryExitPoint(passenger, out var point) ? point : passenger.Shore;

        private int FindPassenger(Unit actor)
        {
            for (var i = 0; i < _passengers.Length; i++)
                if (_passengers[i] != null && _passengers[i].Actor == actor)
                    return i;
            return -1;
        }

        private void Release(int slot, Vector3 position)
        {
            var passenger = _passengers[slot];
            _passengers[slot] = null;
            passenger.Release(position);
        }
    }
}
