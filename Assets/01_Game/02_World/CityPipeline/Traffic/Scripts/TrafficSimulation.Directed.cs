using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Traffic
{
    // Directed (requested) cars: route ownership, route following, kerb arrival and release back to
    // ambient traffic. The route itself is produced by the pure TrafficRouting A* search.
    public sealed partial class TrafficSimulation
    {
        private readonly TrafficRoutingSettings _routing = new();
        private readonly TrafficRoute _candidateRoute = new(64);
        private readonly TrafficRoute _bestRoute = new(64);
        private readonly List<TrafficArrivalEvent> _arrived = new(4);
        private readonly List<int> _directedFailures = new(4);
        private readonly List<int> _failedDirectedIds = new(4);
        private Vector3 _lastFocus;
        private bool _hasFocus;

        /// <summary>Cars that arrived at their goal this step, for the host to raise <c>CarArrived</c>.</summary>
        public IReadOnlyList<TrafficArrivalEvent> ArrivedThisStep => _arrived;

        /// <summary>Directed car ids that could not re-route this step, for <c>DirectedCarFailed</c>.</summary>
        public IReadOnlyList<int> FailedThisStep => _directedFailures;

        /// <summary>Directed requests accepted since the simulation started.</summary>
        public int DirectedRequestsTotal { get; private set; }

        /// <summary>Directed cars that arrived and parked since the simulation started.</summary>
        public int DirectedArrivalsTotal { get; private set; }

        /// <summary>Directed cars that failed to re-route since the simulation started.</summary>
        public int DirectedFailuresTotal { get; private set; }

        /// <summary>
        ///     Spawns a directed car on a lane at least <see cref="TrafficSimulationSettings.DirectedSpawnMinDistanceMeters" />
        ///     from the focus, choosing the candidate whose route to <paramref name="destination" /> is
        ///     shortest. Returns the new car id, or -1 when the cap is reached or no candidate has a route.
        /// </summary>
        public int RequestDirectedCar(VehicleKind kind, Vector3 destination, float priority)
        {
            if (!IsReady || _graph.IsEmpty) return -1;
            if (CountDirectedCars() >= Mathf.Max(0, _settings.MaxDirectedCars)) return -1;

            var focus = _hasFocus ? _lastFocus : destination;
            var inner = Mathf.Max(0f, _settings.DirectedSpawnMinDistanceMeters);
            var outer = Mathf.Max(inner + 1f, _settings.DirectedSpawnMaxDistanceMeters);
            var attempts = Mathf.Max(1, _settings.DirectedCandidateCount);
            var focusXZ = new Vector2(focus.x, focus.z);
            var neighbourCount = FillSpawnClearBuffer();

            var found = false;
            var bestLength = float.MaxValue;
            var bestLane = -1;
            var bestAlong = 0f;
            var bestPosition = Vector3.zero;
            var bestTangent = Vector3.forward;

            for (var attempt = 0; attempt < attempts; attempt++)
            {
                if (!_spawnIndex.TryFindCandidate(focusXZ, inner, outer, _rng, out var laneId,
                        out var distanceAlong, out var position, out var tangent))
                    break;

                if (IsPlayerBlockedLane(laneId)) continue;
                if (!TrafficSpawnPolicy.IsClearOfOtherCars(position, _spawnClearBuffer, neighbourCount,
                        _settings.Motion.MinimumGapMeters)) continue;
                if (!TrafficRouting.TryFindRoute(_graph, position, destination, _candidateRoute, _routing))
                    continue;
                if (_candidateRoute.LengthMeters >= bestLength) continue;

                found = true;
                bestLength = _candidateRoute.LengthMeters;
                bestLane = laneId;
                bestAlong = distanceAlong;
                bestPosition = position;
                bestTangent = tangent;
                _bestRoute.CopyFrom(_candidateRoute);
            }

            if (!found) return -1;
            return SpawnDirectedCar(kind, destination, priority, bestLane, bestAlong, bestPosition, bestTangent);
        }

        /// <summary>
        ///     Returns a parked directed car to ambient traffic: it keeps its instance but loses its route,
        ///     so the despawn radius and outbreak thinning apply again. False when the id is not directed.
        /// </summary>
        public bool ReleaseDirectedCar(int carId)
        {
            var car = FindCarById(carId);
            if (car == null || !car.IsDirected) return false;

            car.IsDirected = false;
            car.IsParked = false;
            car.Kind = VehicleKind.Civilian;
            car.Route = null;
            car.RouteIndex = 0;
            car.Destination = Vector3.zero;
            car.Priority = 0f;
            car.EstimatedSeconds = 0f;
            car.RequestedAtSeconds = 0f;
            car.CurbPoint = Vector3.zero;
            car.DoorSide = Vector3.zero;
            car.NextRerouteSeconds = 0f;
            car.State = TrafficMotionState.Running;
            car.Kinematics.Speed = 0f;
            return true;
        }

        /// <summary>Number of cars currently owned by directed requests (parked or en route).</summary>
        public int DirectedCarCount => CountDirectedCars();

        /// <summary>Pumps the per-tick directed bookkeeping; called by <see cref="Step" />.</summary>
        private void BeginDirectedStep(Vector3 focus)
        {
            _lastFocus = focus;
            _hasFocus = true;
            _arrived.Clear();
            _directedFailures.Clear();
            _failedDirectedIds.Clear();
        }

        /// <summary>
        ///     Advances the route cursor against the car's current lane, then supplies the forced successor
        ///     the motion model must take. Returns false when the route broke and could not be rebuilt; the
        ///     car is then queued for a <c>DirectedCarFailed</c> event and skipped this tick.
        /// </summary>
        private bool TryPrepareDirectedMotion(TrafficSimCar car, out int forcedNextLaneId,
            out bool holdAtLaneEnd)
        {
            forcedNextLaneId = -1;
            holdAtLaneEnd = false;
            if (car.Route == null || car.Route.IsEmpty)
            {
                if (!TryRerouteDirected(car)) return false;
            }

            if (!SyncDirectedRouteIndex(car))
            {
                if (!TryRerouteDirected(car)) return false;
                if (!SyncDirectedRouteIndex(car)) return false;
            }

            var route = car.Route;
            var lastIndex = route.Count - 1;
            if (car.RouteIndex >= lastIndex)
            {
                holdAtLaneEnd = true;
                return true;
            }

            var nextLane = route.LaneIdAt(car.RouteIndex + 1);
            var currentLane = car.Kinematics.LaneId;
            if (!IsGraphSuccessor(currentLane, nextLane))
            {
                if (!TryRerouteDirected(car)) return false;
                if (!SyncDirectedRouteIndex(car)) return false;

                route = car.Route;
                lastIndex = route.Count - 1;
                if (car.RouteIndex >= lastIndex)
                {
                    holdAtLaneEnd = true;
                    return true;
                }

                nextLane = route.LaneIdAt(car.RouteIndex + 1);
                if (!IsGraphSuccessor(currentLane, nextLane))
                {
                    FailDirected(car.Id);
                    return false;
                }
            }

            forcedNextLaneId = nextLane;
            return true;
        }

        /// <summary>Moves the route cursor onto <paramref name="car" />'s current lane, if it appears in the route.</summary>
        private bool SyncDirectedRouteIndex(TrafficSimCar car)
        {
            var route = car.Route;
            if (route == null) return false;

            var laneId = car.Kinematics.LaneId;
            if (car.RouteIndex >= 0 && car.RouteIndex < route.Count && route.LaneIdAt(car.RouteIndex) == laneId)
                return true;

            for (var i = 0; i < route.Count; i++)
            {
                if (route.LaneIdAt(i) != laneId) continue;
                car.RouteIndex = i;
                return true;
            }

            return false;
        }

        /// <summary>Rebuilds a broken route from the car's current position; raises failure when impossible.</summary>
        private bool TryRerouteDirected(TrafficSimCar car)
        {
            if (car.Route == null) car.Route = new TrafficRoute(Mathf.Max(16, _graph.LaneCount));
            if (!TrafficRouting.TryFindRoute(_graph, car.Position, car.Destination, car.Route, _routing))
            {
                FailDirected(car.Id);
                return false;
            }

            SnapDirectedRouteEndToCurb(car.Route);
            car.RouteIndex = 0;
            car.Kinematics.NextLaneId = -1;
            car.Kinematics.NextJoinRadiusMeters = 0f;
            car.EstimatedSeconds = TrafficRouting.EstimateTravelSeconds(car.Route,
                _settings.DirectedEstimateCruiseMetersPerSecond, _routing);
            return true;
        }

        /// <summary>
        ///     The motion model drives to the end of the goal lane so the car can park at the kerb; the route
        ///     length grows by the same remainder so the estimate still describes the whole drive.
        /// </summary>
        private void SnapDirectedRouteEndToCurb(TrafficRoute route)
        {
            if (route == null || route.IsEmpty) return;
            var goalLane = _graph.Lanes[route.EndLaneId];
            var extra = Mathf.Max(0f, goalLane.Length - route.EndDistanceAlong);
            route.EndDistanceAlong = goalLane.Length;
            route.LengthMeters += extra;
        }

        private bool IsGraphSuccessor(int laneId, int nextLaneId)
        {
            var successors = _graph.GetSuccessors(laneId);
            for (var i = 0; i < successors.Count; i++)
            {
                if (successors[i].LaneId == nextLaneId) return true;
            }

            return false;
        }

        /// <summary>After a normal motion step: advance the cursor and park the car on the goal lane end.</summary>
        private void AdvanceDirectedRoute(TrafficSimCar car)
        {
            if (car.Route == null || car.IsParked) return;

            var route = car.Route;
            if (car.RouteIndex + 1 < route.Count && car.Kinematics.LaneId == route.LaneIdAt(car.RouteIndex + 1))
                car.RouteIndex++;

            if (car.RouteIndex != route.Count - 1) return;
            if (car.Kinematics.LaneId != route.EndLaneId) return;

            var lane = _graph.Lanes[route.EndLaneId];
            if (car.Kinematics.DistanceAlong < lane.Length - Mathf.Max(0.01f,
                    _settings.DirectedArrivalToleranceMeters)) return;

            ParkDirectedCar(car, lane);
        }

        private void ParkDirectedCar(TrafficSimCar car, TrafficLane lane)
        {
            var end = lane.SamplePosition(lane.Length);
            var tangent = lane.SampleTangent(lane.Length);
            var forward = new Vector3(tangent.x, 0f, tangent.z);
            if (forward.sqrMagnitude < 0.000001f) forward = Vector3.forward;
            forward.Normalize();

            // Cross(up, forward) is the driver's right; left-hand traffic parks at the left kerb.
            var right = Vector3.Cross(Vector3.up, forward).normalized;
            var doorSide = (_settings.LeftHandTraffic ? -right : right).normalized;
            var curbPoint = end + doorSide * Mathf.Max(0f, _settings.CurbOffsetMeters);

            car.IsParked = true;
            car.CurbPoint = curbPoint;
            car.DoorSide = doorSide;
            car.Position = curbPoint;
            car.Tangent = tangent;
            car.Kinematics.DistanceAlong = lane.Length;
            car.Kinematics.Speed = 0f;
            car.State = TrafficMotionState.LaneEnd;
            car.StoppedSeconds = 0f;
            DirectedArrivalsTotal++;
            _arrived.Add(new TrafficArrivalEvent(car.Id, curbPoint, doorSide));
        }

        /// <summary>Queues a failed directed car once; removal waits until the tick loop is done.</summary>
        private void FailDirected(int carId)
        {
            if (_failedDirectedIds.Contains(carId)) return;
            _failedDirectedIds.Add(carId);
            DirectedFailuresTotal++;
            _directedFailures.Add(carId);
        }

        /// <summary>Removes every car queued this tick as an unrecoverable directed failure.</summary>
        private void ProcessDirectedFailures()
        {
            for (var i = _failedDirectedIds.Count - 1; i >= 0; i--)
            {
                var carId = _failedDirectedIds[i];
                for (var c = _cars.Count - 1; c >= 0; c--)
                {
                    if (_cars[c].Id != carId) continue;
                    RemoveCarAt(c, TrafficDespawnReason.DirectedFailed);
                    break;
                }
            }
        }

        private int CountDirectedCars()
        {
            var count = 0;
            for (var i = 0; i < _cars.Count; i++)
            {
                if (_cars[i].IsDirected) count++;
            }

            return count;
        }

        private int SpawnDirectedCar(VehicleKind kind, Vector3 destination, float priority, int laneId,
            float distanceAlong, Vector3 position, Vector3 tangent)
        {
            var car = _free.Count > 0 ? _free.Pop() : new TrafficSimCar();
            car.Id = _nextCarId++;
            car.PrefabIndex = 0;
            car.Kind = kind;
            car.IsDirected = true;
            car.IsParked = false;
            car.Kinematics = TrafficCarKinematics.OnLane(laneId, distanceAlong, 0f);
            car.Position = position;
            car.Tangent = tangent;
            car.State = TrafficMotionState.Running;
            car.RandomSeed = _rng.Next(int.MinValue, int.MaxValue);
            car.ReservedNodeId = -1;
            car.ReservationLaneId = -1;
            car.StoppedSeconds = 0f;
            car.PlayerBlockedSeconds = 0f;
            car.PlayerBlockedLastTick = false;
            car.HonkedThisBlock = false;
            car.HonkCount = 0;
            car.BlockedNoTwin = false;
            car.BlockedTwinHeld = false;
            car.NextUTurnAttemptSeconds = 0f;
            car.DirectlyPlayerBlocked = false;
            car.IsTurningAround = false;
            car.UTurnElapsed = 0f;

            if (car.Route == null) car.Route = new TrafficRoute(Mathf.Max(16, _graph.LaneCount));
            car.Route.CopyFrom(_bestRoute);
            SnapDirectedRouteEndToCurb(car.Route);
            car.RouteIndex = 0;
            car.Destination = destination;
            car.Priority = priority;
            car.RequestedAtSeconds = ElapsedSeconds;
            car.NextRerouteSeconds = 0f;
            car.EstimatedSeconds = TrafficRouting.EstimateTravelSeconds(car.Route,
                _settings.DirectedEstimateCruiseMetersPerSecond, _routing);

            _cars.Add(car);
            SpawnedTotal++;
            DirectedRequestsTotal++;
            _pendingSpawnEvents.Add(new TrafficSpawnEvent(car.Id, car.PrefabIndex, laneId, distanceAlong,
                position, tangent, kind));
            return car.Id;
        }
    }
}
