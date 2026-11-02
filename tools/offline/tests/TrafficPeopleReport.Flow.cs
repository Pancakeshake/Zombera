// Walker-flow and queue-follower measurements for the traffic-people report.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.OfflineTests
{
    public sealed partial class TrafficPeopleReport
    {
        private static void AppendFollowerDecel(StringBuilder sb, IReadOnlyList<RoadPolyline> roads,
            TrafficLaneGraph graph)
        {
            sb.AppendLine("## Queue follower decel: patch off (old 7 m box) vs on (people route)");
            sb.AppendLine();
            sb.AppendLine("Four cars at 8 m spacing, the leader 30 m behind a stationary player, 12 s at " +
                          "dt=1/30, 8 m/s. Peak decel is per car from its own speed change per tick. With " +
                          "the corridor off the player is only seen by the leader through the old 7 m box; " +
                          "with it on the leader uses the route and the followers are chain-blocked either way.");
            sb.AppendLine();
            sb.AppendLine("| speed | run | leader peak | follower 1 peak | follower 2 peak | follower 3 peak |");
            sb.AppendLine("|---:|---|---:|---:|---:|---:|");
            for (var c = 2; c >= 0; c--)
            {
                var laneId = FindLongLane(graph, roads, (RoadClass)c);
                if (laneId < 0) continue;
                var off = RunQueueDecel(roads, graph, laneId, ClassSpeeds[c], 0f);
                var on = RunQueueDecel(roads, graph, laneId, ClassSpeeds[c], 1.5f);
                AppendFollowerRow(sb, ClassSpeeds[c], "off", off);
                AppendFollowerRow(sb, ClassSpeeds[c], "on", on);
            }

            sb.AppendLine();
        }

        private static void AppendFollowerRow(StringBuilder sb, float speed, string run, float[] peaks)
        {
            sb.Append("| ").Append(F(speed)).Append(" | ").Append(run).Append(" | ").Append(F(peaks[0]))
                .Append(" | ").Append(F(peaks[1])).Append(" | ").Append(F(peaks[2])).Append(" | ")
                .Append(F(peaks[3])).AppendLine(" |");
        }

        private static float[] RunQueueDecel(IReadOnlyList<RoadPolyline> roads, TrafficLaneGraph graph,
            int laneId, float speed, float halfWidth)
        {
            var simulation = BuildSimulation(graph, roads, 4, halfWidth);
            SpawnAndPlace(simulation, graph, laneId, ClassOf(speed), 4);
            var lane = graph.Lanes[laneId];
            for (var i = 0; i < simulation.Cars.Count; i++)
                MoveCar(simulation.Cars[i], lane, laneId, PlayerStartMeters - 8f * i, speed);

            var player = lane.SamplePosition(PlayerStartMeters + PlayerAheadMeters);
            var peaks = new float[4];
            var previous = Speeds(simulation);
            var ticks = Mathf.RoundToInt(12f / PlayerTickSeconds);
            for (var tick = 0; tick < ticks; tick++)
            {
                simulation.Step(PlayerTickSeconds, Vector3.zero, true, player, 0f);
                var now = Speeds(simulation);
                for (var i = 0; i < now.Length && i < previous.Length && i < peaks.Length; i++)
                {
                    var decel = (previous[i] - now[i]) / PlayerTickSeconds;
                    if (decel > peaks[i]) peaks[i] = decel;
                }

                previous = now;
            }

            return peaks;
        }

        private static void AppendPlayerRow(StringBuilder sb, float speed, string label, PlayerResult r)
        {
            var hold = r.ReachedZero ? F(r.LongestHoldZero) : "no 0 hold";
            var before = r.MinCentreBeforeUTurn < float.MaxValue ? F(r.MinCentreBeforeUTurn) : "-";
            var during = r.MinCentreDuringUTurn < float.MaxValue ? F(r.MinCentreDuringUTurn) : "-";
            var body = (r.MinBodyBeforeUTurn < float.MaxValue ? F(r.MinBodyBeforeUTurn) : "-") + " / " +
                       (r.MinBodyDuringUTurn < float.MaxValue ? F(r.MinBodyDuringUTurn) : "-");
            sb.Append("| ").Append(F(speed)).Append(" | ").Append(label).Append(" | ")
                .Append(r.FirstBlockGap < float.MaxValue ? F(r.FirstBlockGap) : "-").Append(" | ")
                .Append(F(r.PeakDecel)).Append(" | ")
                .Append(r.ReachedZero ? F(r.TimeToZero) : "never").Append(" | ").Append(hold).Append(" | ")
                .Append(before).Append(" | ").Append(during).Append(" | ").Append(body).Append(" | ")
                .Append(r.UTurned ? "yes" : "no").AppendLine(" |");
        }

        private static void AppendBaselineTrace(StringBuilder sb, float speed, PlayerResult r)
        {
            sb.AppendLine("#### " + F(speed) + " m/s");
            sb.AppendLine();
            sb.AppendLine("| t s | speed | route gap m | centre m | body m | state | direct | block s | stopped s | travel/tick m |");
            sb.AppendLine("|---:|---:|---:|---:|---:|---|---|---:|---:|---:|");
            for (var i = 0; i < r.Trace.Count; i++)
            {
                var p = r.Trace[i];
                sb.Append("| ").Append(F(p.Time)).Append(" | ").Append(F3(p.Speed)).Append(" | ")
                    .Append(F(p.RouteGap)).Append(" | ").Append(F(p.CentreDistance)).Append(" | ")
                    .Append(F(p.BodyClearance)).Append(" | ").Append(p.State).Append(" | ")
                    .Append(p.DirectlyPlayerBlocked ? "yes" : "no").Append(" | ")
                    .Append(F(p.PlayerBlockedSeconds)).Append(" | ").Append(F(p.StoppedSeconds)).Append(" | ")
                    .Append(F3(p.TravelThisTick)).AppendLine(" |");
            }

            sb.AppendLine();
        }

        private static PlayerResult RunPlayerCase(IReadOnlyList<RoadPolyline> roads, TrafficLaneGraph graph,
            int laneId, float speed, PlayerRunMode mode)
        {
            var cars = mode == PlayerRunMode.Leader ? 2 : 1;
            var halfWidth = mode == PlayerRunMode.LegacyBox ? 0f : 1.5f;
            var simulation = BuildSimulation(graph, roads, cars, halfWidth);
            SpawnAndPlace(simulation, graph, laneId, ClassOf(speed), cars);
            var lane = graph.Lanes[laneId];
            for (var i = 0; i < simulation.Cars.Count; i++)
            {
                var distance = PlayerStartMeters - 8f * i;
                MoveCar(simulation.Cars[i], lane, laneId, distance, speed);
            }

            var carIndex = mode == PlayerRunMode.Leader ? 1 : 0;
            var rng = new System.Random(Seed + 17);
            var player = lane.SamplePosition(PlayerStartMeters + PlayerAheadMeters);
            var sinkBase = player.y;
            var flickerBase = player;
            var flickerTangent = lane.SampleTangent(PlayerStartMeters + PlayerAheadMeters);
            var result = new PlayerResult { Speed = speed };
            var time = 0f;
            var traceAt = 0f;
            var previousSpeed = speed;
            var previousPosition = simulation.Cars[carIndex].Position;
            var stoppedOnce = false;

            while (time < PlayerTraceSeconds - 0.0001f)
            {
                var dt = PlayerTickSeconds;
                if (mode == PlayerRunMode.JitterDt) dt = 0.01f + (float)rng.NextDouble() * 0.09f;
                else if (mode == PlayerRunMode.Step60) dt = 1f / 60f;
                else if (mode == PlayerRunMode.Step15) dt = 1f / 15f;

                if (mode == PlayerRunMode.NoisyPlayer)
                {
                    player.x += ((float)rng.NextDouble() - 0.5f) * 0.02f;
                    player.z += ((float)rng.NextDouble() - 0.5f) * 0.02f;
                }
                else if (mode == PlayerRunMode.SinkingPlayer)
                {
                    player.y = sinkBase - 0.02f * time;
                }
                else if (mode == PlayerRunMode.FlickerPlayer && stoppedOnce)
                {
                    player = flickerBase + flickerTangent * (0.001f * Mathf.Sin(time * 240f));
                }

                var car = simulation.Cars[carIndex];
                var turningNow = car.IsTurningAround;
                simulation.Step(dt, Vector3.zero, true, player, 0f);
                time += dt;

                var centre = Vector3.Distance(car.Position, player);
                var body = BodyDistance(car.Position, car.Tangent, player);
                if (centre < result.MinCentre) result.MinCentre = centre;
                if (body < result.MinBody) result.MinBody = body;
                if (turningNow)
                {
                    result.MinCentreDuringUTurn = Mathf.Min(result.MinCentreDuringUTurn, centre);
                    result.MinBodyDuringUTurn = Mathf.Min(result.MinBodyDuringUTurn, body);
                }
                else
                {
                    result.MinCentreBeforeUTurn = Mathf.Min(result.MinCentreBeforeUTurn, centre);
                    result.MinBodyBeforeUTurn = Mathf.Min(result.MinBodyBeforeUTurn, body);
                }

                if (float.IsNaN(result.FirstBlockGap) && car.DirectlyPlayerBlocked)
                {
                    result.FirstBlockGap = RouteGap(graph, car, player);
                    result.FirstBlockTime = time;
                }

                var decel = (previousSpeed - car.Kinematics.Speed) / Mathf.Max(0.0001f, dt);
                if (decel > result.PeakDecel) result.PeakDecel = decel;

                if (float.IsNaN(result.TimeToZero) && car.Kinematics.Speed <= 0.05f)
                {
                    result.TimeToZero = time - (float.IsNaN(result.FirstBlockTime) ? 0f : result.FirstBlockTime);
                    stoppedOnce = true;
                }

                var travel = Vector3.Distance(car.Position, previousPosition);
                if (time >= traceAt - 0.0001f)
                {
                    result.Trace.Add(new PlayerTracePoint
                    {
                        Time = time,
                        Speed = car.Kinematics.Speed,
                        RouteGap = RouteGap(graph, car, player),
                        CentreDistance = centre,
                        BodyClearance = body,
                        State = car.State,
                        DirectlyPlayerBlocked = car.DirectlyPlayerBlocked,
                        PlayerBlockedSeconds = car.PlayerBlockedSeconds,
                        StoppedSeconds = car.StoppedSeconds,
                        TravelThisTick = travel
                    });
                    traceAt += 0.25f;
                    if (result.StateAtStop.Length == 0 && car.State == TrafficMotionState.StoppedForPlayer)
                        result.StateAtStop = "StoppedForPlayer";
                    if (result.StateAtStop.Length == 0 && car.State == TrafficMotionState.StoppedForPerson)
                        result.StateAtStop = "StoppedForPerson";
                }

                previousSpeed = car.Kinematics.Speed;
                previousPosition = car.Position;
                result.UTurned |= simulation.UTurnTotal > 0;
            }

            result.FinalSpeed = simulation.Cars[carIndex].Kinematics.Speed;
            result.FinalDistance = Vector3.Distance(simulation.Cars[carIndex].Position, player);
            result.LongestHoldZero = LongestZeroHold(result.Trace, out var holdStart);
            result.HoldZeroStart = holdStart;
            return result;
        }

        private static float LongestZeroHold(List<PlayerTracePoint> trace, out float start)
        {
            var best = 0f;
            start = float.NaN;
            var runStart = float.NaN;
            var last = 0f;
            for (var i = 0; i < trace.Count; i++)
            {
                var p = trace[i];
                if (p.Speed > 0.05f)
                {
                    runStart = float.NaN;
                    continue;
                }

                if (float.IsNaN(runStart)) runStart = p.Time;
                last = p.Time;
                var length = last - runStart;
                if (length > best)
                {
                    best = length;
                    start = runStart;
                }
            }

            // The trace is 0.25 s apart, so a hold needs a confirming next sample; report the span seen.
            return best;
        }

        private static float RouteGap(TrafficLaneGraph graph, TrafficSimCar car, Vector3 player)
        {
            return TrafficPeopleAhead.TryFindNearest(graph, car.Kinematics, player, 500f, 1.5f, out var gap)
                ? gap
                : float.PositiveInfinity;
        }

        private static int ClassOf(float speed)
        {
            if (speed >= 13f) return 0;
            if (speed >= 11f) return 1;
            return 2;
        }

        private static void MoveCar(TrafficSimCar car, TrafficLane lane, int laneId, float distance, float speed)
        {
            car.Kinematics = TrafficCarKinematics.OnLane(laneId, distance, speed);
            car.Kinematics.NextLaneId = -1;
            car.Position = lane.SamplePosition(distance);
            car.Tangent = lane.SampleTangent(distance);
            car.State = TrafficMotionState.Running;
        }

        private static string F3(float value) => value.ToString("0.000", CultureInfo.InvariantCulture);

        // -------------------------------------------------------------- follower decel and walker flow

        private sealed class FlowResult
        {
            public double JoinsPerMinute;
            public double StopsPerCarPerMinute;
            public double StoppedFraction;
            public readonly float[] ClassSum = new float[3];
            public readonly int[] ClassCount = new int[3];
            public float ClassSpeed(int c) => ClassCount[c] == 0 ? 0f : ClassSum[c] / ClassCount[c];
        }

        private static void AppendWalkerFlow(StringBuilder sb, IReadOnlyList<RoadPolyline> roads,
            TrafficLaneGraph graph)
        {
            sb.AppendLine("## Flow cost with 24 walkers, 180 s, on and off");
            sb.AppendLine();
            var sidewalk = BuildSidewalkPolylines(roads, 2.5f);
            if (sidewalk.Count == 0)
            {
                sb.AppendLine("No sidewalk paths could be sampled; walker flow not measured.");
                sb.AppendLine();
                return;
            }

            var off = MeasureWalkerFlow(roads, graph, 0f, sidewalk, 180f);
            var on = MeasureWalkerFlow(roads, graph, 1.5f, sidewalk, 180f);
            sb.AppendLine("| run | class | mean speed m/s | joins/min | stop episodes per car per min | stopped time |");
            sb.AppendLine("|---|---|---:|---:|---:|---:|");
            for (var c = 0; c < ClassSpeeds.Length; c++)
            {
                var lanes = PackedClassLaneCount(graph, roads, c);
                sb.Append("| off | ").Append(ClassNames[c]).Append(" | ").Append(F(off.ClassSpeed(c)))
                    .Append(" | ").Append(F(off.JoinsPerMinute)).Append(" | ")
                    .Append(F(off.StopsPerCarPerMinute)).Append(" | ").Append(Pct(off.StoppedFraction))
                    .AppendLine(" |");
                sb.Append("| on | ").Append(ClassNames[c]).Append(" | ").Append(F(on.ClassSpeed(c)))
                    .Append(" | ").Append(F(on.JoinsPerMinute)).Append(" | ")
                    .Append(F(on.StopsPerCarPerMinute)).Append(" | ").Append(Pct(on.StoppedFraction))
                    .AppendLine(" |");
                sb.Append("| lanes used | ").Append(ClassNames[c]).Append(" | ").Append(lanes)
                    .AppendLine(" | | | |");
            }

            sb.AppendLine();
            sb.AppendLine("Same 40-car run as the cost table but with cars deliberately spread over Highway, " +
                          "Arterial and Local lanes so no class row can be empty, and the 24 sampled sidewalk " +
                          "walkers are updated and fed to the simulation every tick. A stop episode starts " +
                          "when a car's speed falls to 0.05 m/s and ends when it rises above 0.05.");
            sb.AppendLine();
        }

        private static int PackedClassLaneCount(TrafficLaneGraph graph, IReadOnlyList<RoadPolyline> roads,
            int classIndex)
        {
            var count = 0;
            for (var i = 0; i < graph.LaneCount; i++)
            {
                var lane = graph.Lanes[i];
                if (lane.RoadIndex < 0 || lane.RoadIndex >= roads.Count) continue;
                if ((int)roads[lane.RoadIndex].roadClass != classIndex) continue;
                if (lane.Direction != TrafficLane.ForwardDirection) continue;
                if (lane.Length < 20f) continue;
                count++;
            }

            return count;
        }

        private static FlowResult MeasureWalkerFlow(IReadOnlyList<RoadPolyline> roads,
            TrafficLaneGraph graph, float halfWidth, List<Vector2[]> sidewalk, float seconds)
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
            for (var i = 0; i < 900; i++) simulation.Step(PlayerTickSeconds, focus, false, Vector3.zero, 0f);
            PlaceCarsAcrossClasses(simulation, graph, roads);

            // The walker positions follow the sampled sidewalk paths; the people list is rebuilt each tick.
            var people = new List<TrafficPerson>(24);
            var rng = new System.Random(Seed + 1);
            var pathIndex = new int[24];
            var distance = new float[24];
            var direction = new int[24];
            var walkSpeed = new float[24];
            var lengths = new float[sidewalk.Count];
            for (var p = 0; p < sidewalk.Count; p++) lengths[p] = PathLength(sidewalk[p]);
            for (var i = 0; i < 24; i++)
            {
                pathIndex[i] = rng.Next(sidewalk.Count);
                distance[i] = (float)rng.NextDouble() * lengths[pathIndex[i]];
                direction[i] = rng.Next(2) == 0 ? 1 : -1;
                walkSpeed[i] = 1.2f + (float)rng.NextDouble() * 0.3f;
            }

            var cars = simulation.Cars;
            var lastLane = new int[cars.Count];
            var lastStopped = new bool[cars.Count];
            for (var i = 0; i < lastLane.Length; i++) lastLane[i] = -1;
            var result = new FlowResult();
            var joins = 0;
            var stopEpisodes = 0;
            var stoppedTicks = 0L;
            var carTicks = 0L;
            var ticks = Mathf.RoundToInt(seconds / PlayerTickSeconds);

            for (var tick = 0; tick < ticks; tick++)
            {
                people.Clear();
                for (var i = 0; i < 24; i++)
                {
                    var path = sidewalk[pathIndex[i]];
                    var length = lengths[pathIndex[i]];
                    distance[i] += walkSpeed[i] * PlayerTickSeconds * direction[i];
                    if (distance[i] > length)
                    {
                        distance[i] = Mathf.Max(0f, 2f * length - distance[i]);
                        direction[i] = -1;
                    }
                    else if (distance[i] < 0f)
                    {
                        distance[i] = Mathf.Min(length, -distance[i]);
                        direction[i] = 1;
                    }

                    var point = PointAlong(path, length, distance[i]);
                    people.Add(new TrafficPerson(new Vector3(point.x, 0f, point.y), Vector3.zero));
                }

                simulation.SetPeople(halfWidth > 0f ? people : null);
                simulation.Step(PlayerTickSeconds, focus, false, Vector3.zero, 0f);

                for (var i = 0; i < cars.Count; i++)
                {
                    var car = cars[i];
                    if (lastLane[i] >= 0 && lastLane[i] != car.Kinematics.LaneId) joins++;
                    lastLane[i] = car.Kinematics.LaneId;
                    var roadIndex = graph.Lanes[car.Kinematics.LaneId].RoadIndex;
                    if (roadIndex >= 0 && roadIndex < roads.Count)
                    {
                        var c = (int)roads[roadIndex].roadClass;
                        result.ClassSum[c] += car.Kinematics.Speed;
                        result.ClassCount[c]++;
                    }

                    carTicks++;
                    var stopped = car.Kinematics.Speed <= 0.05f;
                    if (stopped) stoppedTicks++;
                    if (stopped && !lastStopped[i]) stopEpisodes++;
                    lastStopped[i] = stopped;
                }
            }

            var minutes = seconds / 60.0;
            var carCount = Mathf.Max(1, cars.Count);
            result.JoinsPerMinute = joins / minutes;
            result.StopsPerCarPerMinute = stopEpisodes / (double)carCount / minutes;
            result.StoppedFraction = carTicks == 0 ? 0.0 : (double)stoppedTicks / carTicks;
            return result;
        }

        /// <summary>One car per usable forward lane, round-robin over the three classes, all at 20 m.</summary>
        private static void PlaceCarsAcrossClasses(TrafficSimulation simulation, TrafficLaneGraph graph,
            IReadOnlyList<RoadPolyline> roads)
        {
            var byClass = new List<int>[3];
            for (var c = 0; c < 3; c++) byClass[c] = new List<int>();
            for (var i = 0; i < graph.LaneCount; i++)
            {
                var lane = graph.Lanes[i];
                if (lane.RoadIndex < 0 || lane.RoadIndex >= roads.Count) continue;
                if (lane.Direction != TrafficLane.ForwardDirection) continue;
                if (lane.Length < 25f) continue;
                if (graph.GetSuccessors(i).Count == 0) continue;
                byClass[(int)roads[lane.RoadIndex].roadClass].Add(i);
            }

            var next = new int[3];
            for (var n = 0; n < simulation.Cars.Count; n++)
            {
                var car = simulation.Cars[n];
                var c = n % 3;
                var guard = 0;
                while (byClass[c].Count == 0 && guard++ < 3) c = (c + 1) % 3;
                if (byClass[c].Count == 0) break;
                var laneId = byClass[c][next[c] % byClass[c].Count];
                next[c]++;
                var lane = graph.Lanes[laneId];
                var distance = Mathf.Min(20f, lane.Length * 0.3f);
                car.Kinematics = TrafficCarKinematics.OnLane(laneId, distance, ClassSpeeds[c]);
                car.Kinematics.NextLaneId = -1;
                car.Position = lane.SamplePosition(distance);
                car.Tangent = lane.SampleTangent(distance);
                car.State = TrafficMotionState.Running;
            }
        }
    }
}
