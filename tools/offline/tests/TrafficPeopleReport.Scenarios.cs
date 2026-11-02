// Scripted case driver for the traffic-people report: real TrafficSimulation runs over a chosen lane.
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.OfflineTests
{
    public sealed partial class TrafficPeopleReport
    {
        private static CaseResult RunCase(IReadOnlyList<RoadPolyline> roads, TrafficLaneGraph graph,
            int laneId, int classIndex, int caseIndex, float halfWidth)
        {
            var simulation = BuildSimulation(graph, roads, 3, halfWidth);
            SpawnAndPlace(simulation, graph, laneId, classIndex, Mathf.Max(1, CaseCarCount(caseIndex)));
            var lane = graph.Lanes[laneId];
            var carStart = caseIndex == 4 ? Mathf.Max(10f, lane.Length - 25f) : 30f;
            var personAhead = caseIndex == 2 ? 1f : caseIndex == 3 ? 3f : 40f;
            if (caseIndex == 1) personAhead = 35f;
            var person = lane.SamplePosition(carStart + personAhead);
            var velocity = Vector3.zero;
            var nextLaneId = -1;

            if (caseIndex == 1)
            {
                var tangent = lane.SampleTangent(carStart + personAhead);
                var left = new Vector3(-tangent.z, 0f, tangent.x);
                person += left * 2f;
                velocity = -left * 1.4f;
            }
            else if (caseIndex == 4)
            {
                nextLaneId = FindCornerSuccessor(graph, laneId);
                if (nextLaneId < 0) return new CaseResult { Closest = float.MaxValue, State = "no 90 deg join" };
                person = graph.Lanes[nextLaneId].SamplePosition(6f);
            }

            var people = new List<TrafficPerson> { new(person, velocity) };
            if (nextLaneId >= 0)
            {
                for (var i = 0; i < simulation.Cars.Count; i++)
                {
                    var car = simulation.Cars[i];
                    car.Kinematics.NextLaneId = nextLaneId;
                    car.Kinematics.DistanceAlong = carStart;
                    car.Position = lane.SamplePosition(carStart);
                    car.Tangent = lane.SampleTangent(carStart);
                }
            }
            simulation.SetPeople(halfWidth > 0f ? people : null);
            var seconds = caseIndex == 7 ? 20f : 6f;
            var ticks = Mathf.RoundToInt(seconds / Dt);
            var result = new CaseResult { Closest = float.MaxValue };

            for (var tick = 0; tick < ticks; tick++)
            {
                if (caseIndex == 1)
                {
                    var moved = people[0].Position + velocity * Dt;
                    people[0] = new TrafficPerson(moved, velocity);
                }

                var before = Speeds(simulation);
                simulation.Step(Dt, Vector3.zero, false, Vector3.zero, 0f);
                var after = Speeds(simulation);
                for (var i = 0; i < after.Length && i < before.Length; i++)
                {
                    var change = Mathf.Abs(after[i] - before[i]);
                    if (change > result.MaxSpeedStep) result.MaxSpeedStep = change;
                    if (before[i] > after[i] + 0.0001f)
                        result.PeakDecel = Mathf.Max(result.PeakDecel, (before[i] - after[i]) / Dt);
                }

                for (var i = 0; i < simulation.Cars.Count; i++)
                {
                    var car = simulation.Cars[i];
                    var personNow = people[0].Position;
                    var distance = BodyDistance(car.Position, car.Tangent, personNow);
                    if (distance < result.Closest) result.Closest = distance;
                }

                if (simulation.HonkTotal > 0) result.Honked = true;
                if (simulation.UTurnTotal > 0) result.GaveUp = true;
                if (result.GaveUp && !simulation.Cars[0].IsTurningAround) result.Rejoined = true;
            }

            result.WithinOne = result.Closest < 1f;
            result.State = StateOf(simulation);
            return result;
        }

        private static int CaseCarCount(int caseIndex) => caseIndex == 5 ? 3 : 1;

        private static int FindCornerSuccessor(TrafficLaneGraph graph, int laneId)
        {
            var successors = graph.GetSuccessors(laneId);
            var best = -1;
            var bestAngle = float.MaxValue;
            for (var i = 0; i < successors.Count; i++)
            {
                if (successors[i].Turn == TrafficTurnKind.UTurn) continue;
                var difference = Mathf.Abs(successors[i].TurnAngleDegrees - 90f);
                if (difference >= bestAngle || graph.Lanes[successors[i].LaneId].Length < 20f) continue;
                bestAngle = difference;
                best = successors[i].LaneId;
            }

            return best;
        }

        private static string StateOf(TrafficSimulation simulation)
        {
            for (var i = 0; i < simulation.Cars.Count; i++)
            {
                var state = simulation.Cars[i].State;
                if (state == TrafficMotionState.StoppedForPerson) return "StoppedForPerson";
            }

            return simulation.UTurnTotal > 0 ? "U-turned" : "moving";
        }

        private static float[] Speeds(TrafficSimulation simulation)
        {
            var speeds = new float[simulation.Cars.Count];
            for (var i = 0; i < speeds.Length; i++) speeds[i] = simulation.Cars[i].Kinematics.Speed;
            return speeds;
        }

        private static float BodyDistance(Vector3 carPosition, Vector3 tangent, Vector3 person)
        {
            var forward = new Vector3(tangent.x, 0f, tangent.z);
            if (forward.sqrMagnitude < 0.000001f) forward = Vector3.forward;
            else forward.Normalize();
            var left = new Vector3(-forward.z, 0f, forward.x);
            var offset = person - carPosition;
            var along = Mathf.Abs(offset.x * forward.x + offset.z * forward.z);
            var lateral = Mathf.Abs(offset.x * left.x + offset.z * left.z);
            var outsideAlong = Mathf.Max(0f, along - CarHalfLength);
            var outsideLateral = Mathf.Max(0f, lateral - CarHalfWidth);
            return Mathf.Sqrt(outsideAlong * outsideAlong + outsideLateral * outsideLateral);
        }

        private static void SpawnAndPlace(TrafficSimulation simulation, TrafficLaneGraph graph, int laneId,
            int classIndex, int count)
        {
            for (var tick = 0; tick < 2000 && simulation.ActiveCount < count; tick++)
                simulation.Step(Dt, Vector3.zero, false, Vector3.zero, 0f);
            var lane = graph.Lanes[laneId];
            for (var i = 0; i < simulation.Cars.Count; i++)
            {
                var car = simulation.Cars[i];
                var distance = 30f - 8f * i;
                car.Kinematics = TrafficCarKinematics.OnLane(laneId, distance, ClassSpeeds[classIndex]);
                car.Kinematics.NextLaneId = -1;
                car.Position = lane.SamplePosition(distance);
                car.Tangent = lane.SampleTangent(distance);
                car.State = TrafficMotionState.Running;
            }
        }

        private static TrafficSimulation BuildSimulation(TrafficLaneGraph graph, IReadOnlyList<RoadPolyline> roads,
            int cars, float halfWidth)
        {
            var settings = new TrafficSimulationSettings
            {
                MaxActiveCars = cars,
                SpawnIntervalSeconds = 0.05f,
                SpawnRingInnerMeters = 10f,
                SpawnRingOuterMeters = 100000f,
                DespawnSoftRadiusMeters = 100000f,
                DespawnHardRadiusMeters = 100000f,
                SpawnAttemptsPerInterval = 16,
                PrefabCount = 1,
                Motion = MotionSettings(halfWidth)
            };
            return new TrafficSimulation(graph, roads, settings, Seed);
        }

        private static TrafficMotionSettings MotionSettings(float halfWidth)
        {
            return new TrafficMotionSettings
            {
                PeopleCorridorHalfWidthMeters = halfWidth,
                CornerRoundingHalfWindowMeters = 5f,
                MaxHeadingRateDegreesPerSecond = 30f,
                MaxPoseYawRateDegreesPerSecond = 90f
            };
        }

        private static int FindLongLane(TrafficLaneGraph graph, IReadOnlyList<RoadPolyline> roads,
            RoadClass roadClass)
        {
            for (var i = 0; i < graph.LaneCount; i++)
            {
                var lane = graph.Lanes[i];
                if (lane.RoadIndex < 0 || lane.RoadIndex >= roads.Count) continue;
                if (roads[lane.RoadIndex].roadClass != roadClass) continue;
                if (lane.Direction != TrafficLane.ForwardDirection) continue;
                if (lane.Length < 120f) continue;
                if (graph.GetSuccessors(i).Count == 0) continue;
                return i;
            }

            return -1;
        }

        // ------------------------------------------------------------------ city-scale cost and speed

        private sealed class CityResult
        {
            public double Microseconds;
            public double MeanSpeed;
            public double JoinsPerMinute;
            public float[] ClassSum = new float[3];
            public int[] ClassCount = new int[3];
            public float ClassSpeed(int c) => ClassCount[c] == 0 ? 0f : ClassSum[c] / ClassCount[c];
        }

        private static CityResult MeasureCityRun(IReadOnlyList<RoadPolyline> roads, TrafficLaneGraph graph,
            float halfWidth, out float[] perClass)
        {
            var settings = new TrafficSimulationSettings
            {
                MaxActiveCars = CarCap,
                SpawnIntervalSeconds = 0.5f,
                SpawnRingInnerMeters = 20f,
                SpawnRingOuterMeters = 300f,
                DespawnSoftRadiusMeters = 100000f,
                DespawnHardRadiusMeters = 100000f,
                SpawnAttemptsPerInterval = 24,
                PrefabCount = 1,
                Motion = MotionSettings(halfWidth)
            };
            var simulation = new TrafficSimulation(graph, roads, settings, Seed);
            var focus = TrafficTurnReport.Focus(graph);
            for (var i = 0; i < 900; i++) simulation.Step(Dt, focus, false, Vector3.zero, 0f);

            var people = new List<TrafficPerson>(CarCap);
            var lanes = PickLaneSamples(graph, CarCap);
            for (var i = 0; i < lanes.Count && i < CarCap; i++)
            {
                var lane = graph.Lanes[lanes[i].LaneId];
                people.Add(new TrafficPerson(lane.SamplePosition(lanes[i].Distance), Vector3.zero));
            }

            var result = new CityResult();
            var stopwatch = new Stopwatch();
            var cars = simulation.Cars;
            var joins = 0;
            var speeds = new double[cars.Count];
            var lastLane = new int[cars.Count];
            for (var i = 0; i < lastLane.Length; i++) lastLane[i] = -1;
            var samples = 0;
            for (var tick = 0; tick < 600; tick++)
            {
                simulation.SetPeople(halfWidth > 0f ? people : null);
                stopwatch.Start();
                simulation.Step(Dt, focus, false, Vector3.zero, 0f);
                stopwatch.Stop();
                for (var i = 0; i < cars.Count; i++)
                {
                    var car = cars[i];
                    if (lastLane[i] >= 0 && lastLane[i] != car.Kinematics.LaneId) joins++;
                    lastLane[i] = car.Kinematics.LaneId;
                    var roadIndex = graph.Lanes[car.Kinematics.LaneId].RoadIndex;
                    if (roadIndex < 0 || roadIndex >= roads.Count) continue;
                    var c = (int)roads[roadIndex].roadClass;
                    result.ClassSum[c] += car.Kinematics.Speed;
                    result.ClassCount[c]++;
                    speeds[samples % speeds.Length] = car.Kinematics.Speed;
                    samples++;
                }
            }

            var sum = 0.0;
            for (var i = 0; i < speeds.Length; i++) sum += speeds[i];
            result.MeanSpeed = speeds.Length == 0 ? 0.0 : sum / speeds.Length;
            result.JoinsPerMinute = joins / (600 * Dt / 60.0);
            result.Microseconds = stopwatch.Elapsed.TotalMilliseconds * 1000.0 / 600.0;
            perClass = new float[3];
            for (var c = 0; c < 3; c++) perClass[c] = result.ClassSpeed(c);
            return result;
        }

        private readonly struct LaneSample
        {
            public LaneSample(int laneId, float distance)
            {
                LaneId = laneId;
                Distance = distance;
            }

            public int LaneId { get; }
            public float Distance { get; }
        }

        private static List<LaneSample> PickLaneSamples(TrafficLaneGraph graph, int count)
        {
            var samples = new List<LaneSample>(count);
            var step = Mathf.Max(1, graph.LaneCount / Mathf.Max(1, count));
            for (var i = 0; i < graph.LaneCount && samples.Count < count; i += step)
            {
                var lane = graph.Lanes[i];
                if (lane.Length < 3f) continue;
                samples.Add(new LaneSample(i, lane.Length * 0.5f));
            }

            return samples;
        }

        // ------------------------------------------------------------------ sidewalk false stops

    }
}

