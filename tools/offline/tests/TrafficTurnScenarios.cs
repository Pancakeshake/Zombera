// Scripted pop scenarios for the turn report: a player-block honk + timed U-turn on a straight road and
// just after a corner, a directed car parking just after a corner, a car stopping for a player just after a
// corner, a 90 degree junction traversal time and a shallow highway bend. Each runs with the feature off
// (the pre-patch behaviour) and on (the chosen settings) so the report can show before/after numbers.

using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.OfflineTests
{
    internal sealed class ScenarioResult
    {
        public string Label = "";
        public bool Enabled;
        public bool Honked;
        public bool Turned;
        public bool Rejoined;
        public bool Parked;
        public float StartPositionJump;
        public float StartTangentJump;
        public float DuringPositionJump;
        public float DuringTangentJump;
        public float FinishPositionJump;
        public float FinishTangentJump;
        public float RejoinPositionJump;
        public float RejoinTangentJump;
        public float ParkPositionJump;
        public float ParkTangentJump;
        public float StopPositionJump;
        public float StopTangentJump;
        public float JunctionSeconds;
        public double HighwayMeanSpeed;
        public string Note = "";
    }

    internal static class TrafficTurnScenarios
    {
        private const float Dt = 1f / 30f;

        public static List<ScenarioResult> RunAll()
        {
            var results = new List<ScenarioResult>();
            for (var enabled = 0; enabled <= 1; enabled++)
            {
                var on = enabled == 1;
                results.Add(RunUTurn(StraightRoads(), "U-turn straight", on));
                results.Add(RunUTurn(AfterCornerRoads(), "U-turn just after corner", on));
                results.Add(RunStopAfterCorner(on));
                results.Add(RunDirectedPark(on));
                results.Add(RunJunctionTime(on));
                results.Add(RunHighwayBend(on));
            }

            return results;
        }

        private static TrafficMotionSettings Motion(bool on)
        {
            return new TrafficMotionSettings
            {
                CornerRoundingHalfWindowMeters = on ? 5f : 0f,
                MaxHeadingRateDegreesPerSecond = on ? 30f : 0f,
                MaxPoseYawRateDegreesPerSecond = on ? 90f : 0f
            };
        }

        private static TrafficSimulationSettings SimulationSettings(TrafficMotionSettings motion, int cars)
        {
            return new TrafficSimulationSettings
            {
                MaxActiveCars = cars,
                SpawnIntervalSeconds = 0.05f,
                SpawnRingInnerMeters = 5f,
                SpawnRingOuterMeters = 250f,
                DespawnSoftRadiusMeters = 5000f,
                DespawnHardRadiusMeters = 5000f,
                SpawnAttemptsPerInterval = 16,
                PrefabCount = 1,
                MaxDirectedCars = 2,
                DirectedSpawnMinDistanceMeters = 5f,
                DirectedSpawnMaxDistanceMeters = 250f,
                DirectedCandidateCount = 16,
                Motion = motion
            };
        }

        private static List<RoadPolyline> StraightRoads()
        {
            return new List<RoadPolyline>
            {
                new()
                {
                    id = 0, roadClass = RoadClass.Local, widthMeters = 8f,
                    pointsXZ = new List<Vector2> { new(-200f, 0f), new(200f, 0f) }
                }
            };
        }

        private static List<RoadPolyline> AfterCornerRoads()
        {
            return new List<RoadPolyline>
            {
                new()
                {
                    id = 0, roadClass = RoadClass.Local, widthMeters = 8f,
                    pointsXZ = new List<Vector2> { new(0f, -100f), new(0f, 0f) }
                },
                new()
                {
                    id = 1, roadClass = RoadClass.Local, widthMeters = 8f,
                    pointsXZ = new List<Vector2> { new(0f, 0f), new(100f, 0f) }
                }
            };
        }

        private static TrafficLaneGraph Build(List<RoadPolyline> roads)
        {
            return TrafficLaneGraphBuilder.Build(roads, new TrafficLaneGraphSettings
            {
                LaneWidthMeters = 3f,
                MinimumLaneCount = 2,
                WeldRadiusMeters = 0.5f,
                LeftHandTraffic = true,
                BuildOppositeDirectionLanes = true
            });
        }

        private static TrafficSimulation SpawnOne(TrafficLaneGraph graph, List<RoadPolyline> roads,
            TrafficMotionSettings motion)
        {
            var simulation = new TrafficSimulation(graph, roads, SimulationSettings(motion, 1), 73);
            for (var tick = 0; tick < 600 && simulation.ActiveCount == 0; tick++)
                simulation.Step(Dt, Vector3.zero, false, Vector3.zero, 0f);
            return simulation.ActiveCount > 0 ? simulation : null;
        }

        private static void Place(TrafficSimCar car, TrafficLane lane, float distance, float speed)
        {
            car.Kinematics = TrafficCarKinematics.OnLane(lane.Id, distance, speed);
            car.Position = lane.SamplePosition(distance);
            car.Tangent = lane.SampleTangent(distance);
            car.State = TrafficMotionState.Running;
        }

        private static TrafficLane LaneAfterCorner(TrafficLaneGraph graph, float minimumLength)
        {
            for (var laneId = 0; laneId < graph.LaneCount; laneId++)
            {
                var lane = graph.Lanes[laneId];
                if (lane.Length < minimumLength) continue;
                if (lane.StartNodeId < 0 || lane.StartNodeId >= graph.NodeCount) continue;
                if (graph.Nodes[lane.StartNodeId].Degree < 2) continue;
                return lane;
            }

            return graph.Lanes[0];
        }

        private static ScenarioResult RunUTurn(List<RoadPolyline> roads, string label, bool on)
        {
            var result = new ScenarioResult { Label = label, Enabled = on };
            var graph = Build(roads);
            var simulation = SpawnOne(graph, roads, Motion(on));
            if (simulation == null)
            {
                result.Note = "no car spawned";
                return result;
            }

            var car = simulation.Cars[0];
            var lane = label.Contains("corner") ? LaneAfterCorner(graph, 40f) : graph.Lanes[0];
            var distance = label.Contains("corner") ? 7f : 100f;
            Place(car, lane, distance, 0f);
            var player = lane.SamplePosition(distance + 2.2f);
            var previousPosition = car.Position;
            var previousTangent = car.Tangent;
            var started = false;

            for (var tick = 0; tick < 400; tick++)
            {
                simulation.Step(Dt, player, true, player, 0f);
                var positionJump = Vector3.Distance(previousPosition, car.Position);
                var tangentJump = Angle(previousTangent, car.Tangent);
                if (!started && car.IsTurningAround)
                {
                    started = true;
                    result.Turned = true;
                    result.Honked = simulation.HonkTotal > 0;
                    result.StartPositionJump = positionJump;
                    result.StartTangentJump = tangentJump;
                }
                else if (started && car.IsTurningAround)
                {
                    result.DuringPositionJump = Mathf.Max(result.DuringPositionJump, positionJump);
                    result.DuringTangentJump = Mathf.Max(result.DuringTangentJump, tangentJump);
                }
                else if (started)
                {
                    result.FinishPositionJump = positionJump;
                    result.FinishTangentJump = tangentJump;
                    break;
                }

                previousPosition = car.Position;
                previousTangent = car.Tangent;
            }

            previousPosition = car.Position;
            previousTangent = car.Tangent;
            for (var tick = 0; tick < 60; tick++)
            {
                simulation.Step(Dt, Vector3.zero, false, Vector3.zero, 0f);
                result.RejoinPositionJump = Mathf.Max(result.RejoinPositionJump,
                    Vector3.Distance(previousPosition, car.Position));
                result.RejoinTangentJump = Mathf.Max(result.RejoinTangentJump,
                    Angle(previousTangent, car.Tangent));
                previousPosition = car.Position;
                previousTangent = car.Tangent;
            }

            result.Rejoined = !car.IsTurningAround && car.Kinematics.Speed > 0.5f;
            return result;
        }

        private static ScenarioResult RunStopAfterCorner(bool on)
        {
            var result = new ScenarioResult { Label = "stop for player after corner", Enabled = on };
            var roads = AfterCornerRoads();
            var graph = Build(roads);
            var simulation = SpawnOne(graph, roads, Motion(on));
            if (simulation == null)
            {
                result.Note = "no car spawned";
                return result;
            }

            var car = simulation.Cars[0];
            var lane = LaneAfterCorner(graph, 40f);
            Place(car, lane, 8f, 8f);
            var player = lane.SamplePosition(11f);
            var previousPosition = car.Position;
            var previousTangent = car.Tangent;
            for (var tick = 0; tick < 90; tick++)
            {
                simulation.Step(Dt, player, true, player, 0f);
                result.StopPositionJump = Mathf.Max(result.StopPositionJump,
                    Vector3.Distance(previousPosition, car.Position));
                result.StopTangentJump = Mathf.Max(result.StopTangentJump,
                    Angle(previousTangent, car.Tangent));
                previousPosition = car.Position;
                previousTangent = car.Tangent;
            }

            result.Note = "speed " + car.Kinematics.Speed.ToString("0.00");
            return result;
        }

        private static ScenarioResult RunDirectedPark(bool on)
        {
            var result = new ScenarioResult { Label = "directed park after corner", Enabled = on };
            var roads = AfterCornerRoads();
            var graph = Build(roads);
            var lane = LaneAfterCorner(graph, 30f);
            var settings = SimulationSettings(Motion(on), 2);
            settings.MaxDirectedCars = 1;
            var simulation = new TrafficSimulation(graph, roads, settings, 29) { DesiredCount = 0 };
            var focus = lane.SamplePosition(2f);
            simulation.Step(Dt, focus, false, Vector3.zero, 0f);
            var destination = lane.SamplePosition(Mathf.Min(12f, lane.Length * 0.5f));
            var carId = simulation.RequestDirectedCar(VehicleKind.Police, destination, 1f);
            if (carId < 0)
            {
                result.Note = "no directed route";
                return result;
            }

            var previousPosition = Vector3.zero;
            var previousTangent = Vector3.forward;
            var started = false;
            for (var tick = 0; tick < 9000; tick++)
            {
                simulation.Step(Dt, focus, false, Vector3.zero, 0f);
                var car = FindCar(simulation, carId);
                if (car == null) break;
                if (!started)
                {
                    previousPosition = car.Position;
                    previousTangent = car.Tangent;
                    started = true;
                    continue;
                }

                var positionJump = Vector3.Distance(previousPosition, car.Position);
                var tangentJump = Angle(previousTangent, car.Tangent);
                if (car.IsParked)
                {
                    result.Parked = true;
                    result.ParkPositionJump = positionJump;
                    result.ParkTangentJump = tangentJump;
                    return result;
                }

                result.ParkPositionJump = Mathf.Max(result.ParkPositionJump, positionJump);
                result.ParkTangentJump = Mathf.Max(result.ParkTangentJump, tangentJump);
                previousPosition = car.Position;
                previousTangent = car.Tangent;
            }

            result.Note = result.Parked ? "" : "did not park";
            return result;
        }

        private static ScenarioResult RunJunctionTime(bool on)
        {
            var result = new ScenarioResult { Label = "90 degree junction time", Enabled = on };
            var roads = AfterCornerRoads();
            var graph = Build(roads);
            var nextId = -1;
            TrafficLane lane = null;
            for (var laneId = 0; laneId < graph.LaneCount && lane == null; laneId++)
            {
                var candidate = graph.Lanes[laneId];
                if (candidate.Length < 40f) continue;
                var successors = graph.GetSuccessors(laneId);
                for (var i = 0; i < successors.Count; i++)
                {
                    var next = graph.Lanes[successors[i].LaneId];
                    var angle = Vector3.Angle(candidate.SampleTangent(candidate.Length), next.SampleTangent(0f));
                    if (angle < 60f || angle > 120f || next.Length < 30f) continue;
                    lane = candidate;
                    nextId = next.Id;
                    break;
                }
            }

            if (lane == null)
            {
                result.Note = "no 90 degree join";
                return result;
            }

            var kinematics = TrafficCarKinematics.OnLane(lane.Id, Mathf.Max(0f, lane.Length - 30f), 8f);
            kinematics.NextLaneId = nextId;
            var joined = false;
            var seconds = 0f;
            for (var tick = 0; tick < 900; tick++)
            {
                if (joined && kinematics.DistanceAlong > 10f) break;
                TrafficCarMotion.Step(graph, roads, ref kinematics, Dt, Motion(on),
                    TrafficMotionObstacles.Clear, tick);
                seconds += Dt;
                if (kinematics.LaneId == nextId) joined = true;
            }

            result.JunctionSeconds = seconds;
            result.Note = joined ? "" : "never joined";
            return result;
        }

        private static ScenarioResult RunHighwayBend(bool on)
        {
            var result = new ScenarioResult { Label = "shallow highway bend", Enabled = on };
            var roads = new List<RoadPolyline>
            {
                new()
                {
                    id = 0, roadClass = RoadClass.Highway, widthMeters = 14f,
                    pointsXZ = new List<Vector2>
                    {
                        new(0f, 0f), new(80f, 0f), new(180f, 4f), new(280f, 8f)
                    }
                }
            };
            var graph = Build(roads);
            var lane = graph.Lanes[0];
            for (var laneId = 0; laneId < graph.LaneCount; laneId++)
            {
                if (graph.Lanes[laneId].RoadIndex != 0) continue;
                if (graph.Lanes[laneId].Direction != TrafficLane.ForwardDirection) continue;
                lane = graph.Lanes[laneId];
                break;
            }

            var kinematics = TrafficCarKinematics.OnLane(lane.Id, 10f, 13f);
            double speedSum = 0.0;
            var samples = 0;
            for (var tick = 0; tick < 600; tick++)
            {
                TrafficCarMotion.Step(graph, roads, ref kinematics, Dt, Motion(on),
                    TrafficMotionObstacles.Clear, tick);
                if (kinematics.LaneId != lane.Id) break;
                if (kinematics.DistanceAlong < 60f || kinematics.DistanceAlong > 260f) continue;
                speedSum += kinematics.Speed;
                samples++;
            }

            result.HighwayMeanSpeed = samples == 0 ? 0.0 : speedSum / samples;
            return result;
        }

        private static TrafficSimCar FindCar(TrafficSimulation simulation, int carId)
        {
            for (var i = 0; i < simulation.Cars.Count; i++)
                if (simulation.Cars[i].Id == carId) return simulation.Cars[i];
            return null;
        }

        private static float Angle(Vector3 from, Vector3 to)
        {
            var a = new Vector3(from.x, 0f, from.z);
            var b = new Vector3(to.x, 0f, to.z);
            if (a.sqrMagnitude < 0.000001f || b.sqrMagnitude < 0.000001f) return 0f;
            return Mathf.Abs(Vector3.SignedAngle(a, b, Vector3.up));
        }
    }
}
