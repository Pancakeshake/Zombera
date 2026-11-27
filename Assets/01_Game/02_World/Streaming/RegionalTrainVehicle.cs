using System;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    internal sealed partial class RegionalTrainVehicle : IDisposable
    {
        private const float BoardingReachMeters = 2.5f;
        private readonly WorldBuilderService _world;
        private readonly RegionalRailService _service;
        private readonly Transform _train;
        private readonly RegionalTransitPassenger[] _passengers = new RegionalTransitPassenger[8];
        private RegionalTrainPose _pose;
        private bool _loaded;

        public RegionalTrainVehicle(WorldBuilderService world, RegionalRailService service, Transform parent)
        {
            _world = world;
            _service = service;
            _train = new GameObject("Regional train " + service.Id.ToString("x16")).transform;
            _train.SetParent(parent, false);
            BuildTrain();
            SetTrainVisible(false);
        }

        public void Tick(double minute)
        {
            _pose = _service.SampleVehicle(minute);
            _loaded = HasLoadedTerrain(_pose.Position) && _pose.Forward.sqrMagnitude > 0.01f;
            if (_pose.Forward.sqrMagnitude > 0.01f)
                _train.SetPositionAndRotation(_pose.Position, Quaternion.LookRotation(_pose.Forward));
            SetTrainVisible(_loaded);
            UpdateTrainDoors();
            for (var i = 0; i < _passengers.Length; i++)
                if (_passengers[i] is { } rider && (rider.Actor == null || !rider.Actor.IsAlive))
                    Release(i, SavePosition(rider));
        }

        public bool HasPassenger(Unit actor) => FindPassenger(actor) >= 0;

        public bool TryBoard(Unit actor, out string status)
        {
            status = null;
            var origin = ActiveStation;
            if (!CanTransfer || !IsNearPlatform(actor.transform.position, origin))
                return false;
            var slot = Array.IndexOf(_passengers, null);
            if (slot < 0)
            {
                status = "This train is full.";
                return true;
            }
            if (!actor.TryGetComponent<NavMeshAgent>(out var agent) || !agent.enabled || !agent.isOnNavMesh ||
                !TryPlatformPoint(origin, agent.agentTypeID, agent.areaMask, out _))
            {
                status = "Move onto the station platform to board.";
                return true;
            }

            var position = actor.transform.position;
            var shore = TryStationGround(origin, agent.agentTypeID, agent.areaMask, out var safe) ? safe : position;
            var rider = new RegionalTransitPassenger(actor, agent, shore, position);
            _passengers[slot] = rider;
            rider.Board(_train, new Vector3(slot % 2 == 0 ? -0.64f : 0.64f,
                RegionalTrainLayout.FloorAboveRailMeters, 3.0f - slot / 2 * 1.6f));
            var destination = origin.StationId == _service.FromStationId ? _service.ToAccess : _service.FromAccess;
            status = $"Aboard for {StationName(destination)}. Press interact at a station to get off.";
            return true;
        }

        public bool TryDisembark(Unit actor, out string status)
        {
            var index = FindPassenger(actor);
            status = null;
            if (index < 0)
                return false;
            if (!CanTransfer)
            {
                status = "Stay aboard until the train stops and opens its doors.";
                return true;
            }
            var rider = _passengers[index];
            if (!TryPlatformPoint(ActiveStation, rider.AgentType, rider.Areas, out var point))
            {
                status = "The station platform is unavailable. Stay aboard until it opens.";
                return true;
            }
            Release(index, point);
            status = $"Disembarked at {StationName(ActiveStation)}.";
            return true;
        }

        public bool TryGetNextDeparture(Vector3 actor, int minute, out int departure, out string destination)
        {
            departure = default;
            destination = null;
            var from = IsNearPlatform(actor, _service.FromAccess);
            if (!from && !IsNearPlatform(actor, _service.ToAccess))
                return false;
            var origin = from ? _service.FromAccess : _service.ToAccess;
            if (!_service.TryTravel(origin.StationId, minute, out departure, out _))
                return false;
            destination = StationName(from ? _service.ToAccess : _service.FromAccess);
            return true;
        }

        public bool TryGetSavePosition(Unit actor, out Vector3 point)
        {
            var index = FindPassenger(actor);
            point = index < 0 ? default : SavePosition(_passengers[index]);
            return index >= 0;
        }

        public void Dispose()
        {
            for (var i = 0; i < _passengers.Length; i++)
                if (_passengers[i] is { } rider)
                    Release(i, SavePosition(rider));
            DisposeTrainView();
            if (_train != null)
                UnityEngine.Object.Destroy(_train.gameObject);
        }

        private bool CanTransfer => _loaded && _pose.StationId != 0 && _pose.DoorsOpen;
        private RegionalRailAccess ActiveStation =>
            _pose.StationId == _service.ToStationId ? _service.ToAccess : _service.FromAccess;

        private bool HasLoadedTerrain(Vector3 position)
        {
            var session = _world.Session;
            if (_world.TileCatalog == null || session.TileSizeMeters <= 0f)
                return false;
            var relative = (new Vector2(position.x, position.z) - session.WorldOriginXZ) / session.TileSizeMeters;
            var coordinate = new WorldTileCoord(Mathf.FloorToInt(relative.x), Mathf.FloorToInt(relative.y));
            return _world.TileCatalog.TryGetTile(coordinate, out var tile) && tile.Terrain != null &&
                tile.Terrain.isActiveAndEnabled;
        }

        private bool IsNearPlatform(Vector3 point, RegionalRailAccess station)
        {
            var platform = station.BoardingPosition;
            return HasLoadedTerrain(platform) && Mathf.Abs(point.y - platform.y) <= 0.75f &&
                (point - platform).sqrMagnitude <= BoardingReachMeters * BoardingReachMeters && IsOnPlatformSide(station, point);
        }

        private bool TryPlatformPoint(RegionalRailAccess station, int agent, int area, out Vector3 point)
        {
            return TryNavPoint(station.BoardingPosition, agent, area, 0.9f, out point) && IsOnPlatformSide(station, point);
        }

        private static bool IsOnPlatformSide(RegionalRailAccess station, Vector3 point)
        {
            var track = station.TrackStation;
            var boarding = station.BoardingPosition;
            var side = new Vector2(boarding.x - track.x, boarding.z - track.z).normalized;
            var offset = new Vector2(point.x - track.x, point.z - track.z);
            return Vector2.Dot(offset, side) >= RegionalTrainLayout.PlatformEdgeFromTrackMeters;
        }

        private bool TryStationGround(RegionalRailAccess station, int agent, int area, out Vector3 point)
        {
            point = default;
            if (station.ApproachPath is not { Count: >= 2 } approach)
                return false;
            for (var i = 0; i < approach.Count - 1; i++)
                if (TryNavPoint(approach[i], agent, area, 1.2f, out point))
                    return true;
            return false;
        }

        private bool TryNavPoint(Vector3 target, int agent, int area, float radius, out Vector3 point)
        {
            point = default;
            var filter = new NavMeshQueryFilter { agentTypeID = agent, areaMask = area };
            if (!HasLoadedTerrain(target) || !NavMesh.SamplePosition(target, out var hit, radius, filter) ||
                Mathf.Abs(hit.position.y - target.y) > 0.55f)
                return false;
            point = hit.position;
            return true;
        }

        private Vector3 SavePosition(RegionalTransitPassenger rider)
        {
            if (_loaded && _pose.StationId != 0 &&
                (TryPlatformPoint(ActiveStation, rider.AgentType, rider.Areas, out var point) ||
                 TryStationGround(ActiveStation, rider.AgentType, rider.Areas, out point)))
                return point;
            return rider.Shore;
        }

        private int FindPassenger(Unit actor)
        {
            for (var i = 0; i < _passengers.Length; i++)
                if (_passengers[i] is { } rider && rider.Actor == actor)
                    return i;
            return -1;
        }

        private void Release(int index, Vector3 point)
        {
            var rider = _passengers[index];
            _passengers[index] = null;
            rider.Release(point);
        }

        private static string StationName(RegionalRailAccess station) =>
            string.IsNullOrWhiteSpace(station.Name) ? "the next station" : station.Name.Replace('_', ' ');
    }
}
