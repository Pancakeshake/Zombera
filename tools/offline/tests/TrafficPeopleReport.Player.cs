// Player-route reproduction for the traffic-people report.
// Split of the walker/follower flow measurements lives in TrafficPeopleReport.Flow.cs.
// Player-route reproduction for the traffic-people report. The player goes through ResolvePlayerGap,
// not the people list, so this drives the real TrafficSimulation with hasPlayer=true on the real road
// set and prints a 0.25 s trace per speed. It also runs the play-time differences (jittered dt, a
// moving/sinking player, a different Step rate, a leader) and the follow-the-leader decel.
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
        private const int PlayerCarCap = 1;
        private const float PlayerAheadMeters = 30f;
        private const float PlayerStartMeters = 30f;
        private const float PlayerTraceSeconds = 12f;
        private const float PlayerTickSeconds = 1f / 30f;

        private enum PlayerRunMode
        {
            Baseline,
            JitterDt,
            NoisyPlayer,
            SinkingPlayer,
            Step60,
            Step15,
            Leader,
            LegacyBox,
            FlickerPlayer
        }

        private struct PlayerTracePoint
        {
            public float Time;
            public float Speed;
            public float RouteGap;
            public float CentreDistance;
            public float BodyClearance;
            public TrafficMotionState State;
            public bool DirectlyPlayerBlocked;
            public float PlayerBlockedSeconds;
            public float StoppedSeconds;
            public float TravelThisTick;
        }

        private sealed class PlayerResult
        {
            public float Speed;
            public float FirstBlockGap = float.NaN;
            public float FirstBlockTime = float.NaN;
            public float PeakDecel;
            public float MinCentre = float.MaxValue;
            public float MinBody = float.MaxValue;
            public float MinCentreBeforeUTurn = float.MaxValue;
            public float MinCentreDuringUTurn = float.MaxValue;
            public float MinBodyBeforeUTurn = float.MaxValue;
            public float MinBodyDuringUTurn = float.MaxValue;
            public float TimeToZero = float.NaN;
            public float LongestHoldZero;
            public float HoldZeroStart = float.NaN;
            public bool ReachedZero => !float.IsNaN(TimeToZero);
            public bool UTurned;
            public float FinalSpeed;
            public float FinalDistance;
            public readonly List<PlayerTracePoint> Trace = new(80);
            public string StateAtStop = "";
        }

        private static void AppendPlayerRoute(StringBuilder sb, IReadOnlyList<RoadPolyline> roads,
            TrafficLaneGraph graph)
        {
            sb.AppendLine("## Player route (the player is the obstacle, not a people-list entry)");
            sb.AppendLine();
            sb.AppendLine("Real `TrafficSimulation`, real road set, `TrafficSystem` motion defaults with the " +
                          "people corridor on (1.5 m), one car placed 30 m before a stationary player 30 m " +
                          "ahead, trace every 0.25 s for 12 s, dt=1/30 s. Route gap is " +
                          "`TrafficPeopleAhead` along the lane route; body clearance is the gap from the 4.5 m x " +
                          "2.0 m car rectangle. The give-up U-turn starts 8 s after the block starts. " +
                          "`legacy box` is the same run with the corridor off, which is the old straight " +
                          "7 m player box; `gap flicker` oscillates the player 1 mm along the lane once the " +
                          "car first reports zero.");
            sb.AppendLine();
            sb.AppendLine("| speed | run | first block gap m | peak decel m/s^2 | time to speed 0 s | " +
                          "longest hold <=0.05 s | min centre before turn m | min centre during turn m | " +
                          "min body before/during m | U-turned |");
            sb.AppendLine("|---:|---|---:|---:|---:|---:|---:|---:|---|---|");
            var modes = new[]
            {
                (PlayerRunMode.Baseline, "baseline"), (PlayerRunMode.JitterDt, "dt 0.01-0.10 jitter"),
                (PlayerRunMode.NoisyPlayer, "player +-0.01 m/tick"), (PlayerRunMode.SinkingPlayer, "player sinking"),
                (PlayerRunMode.Step60, "dt 1/60"), (PlayerRunMode.Step15, "dt 1/15"),
                (PlayerRunMode.Leader, "leader 8 m ahead"), (PlayerRunMode.LegacyBox, "legacy box (corridor off)"),
                (PlayerRunMode.FlickerPlayer, "gap flicker +-1 mm after stop")
            };
            for (var c = 2; c >= 0; c--)
            {
                var speed = ClassSpeeds[c];
                var laneId = FindLongLane(graph, roads, (RoadClass)c);
                if (laneId < 0)
                {
                    sb.Append("| ").Append(F(speed)).Append(" | ").Append(ClassNames[c])
                        .AppendLine(" | no long lane of this class | | | | | | | | | |");
                    continue;
                }

                foreach (var mode in modes)
                {
                    var result = RunPlayerCase(roads, graph, laneId, speed, mode.Item1);
                    AppendPlayerRow(sb, speed, mode.Item2, result);
                }
            }

            sb.AppendLine();
            sb.AppendLine("### Baseline traces (one row per 0.25 s)");
            sb.AppendLine();
            for (var c = 2; c >= 0; c--)
            {
                var laneId = FindLongLane(graph, roads, (RoadClass)c);
                if (laneId < 0) continue;
                var result = RunPlayerCase(roads, graph, laneId, ClassSpeeds[c], PlayerRunMode.Baseline);
                AppendBaselineTrace(sb, ClassSpeeds[c], result);
            }

            sb.AppendLine();
            sb.AppendLine("### Before (v19v20, committed HEAD) vs after");
            sb.AppendLine();
            sb.AppendLine("Before rows were measured by this harness against the committed v19v20 HEAD before " +
                          "the fixes; first block is the route gap at the end of the tick that first reports " +
                          "`DirectlyPlayerBlocked`, the same definition the after rows use.");
            sb.AppendLine();
            sb.AppendLine("| speed | run | first block m | peak decel m/s^2 | time to 0 s | min body before turn m | state at stop |");
            sb.AppendLine("|---:|---|---:|---:|---:|---:|---|");
            foreach (var row in BeforeRows) sb.AppendLine(row);
            for (var c = 2; c >= 0; c--)
            {
                var laneId = FindLongLane(graph, roads, (RoadClass)c);
                if (laneId < 0) continue;
                var after = RunPlayerCase(roads, graph, laneId, ClassSpeeds[c], PlayerRunMode.Baseline);
                sb.Append("| ").Append(F(ClassSpeeds[c])).Append(" | after | ")
                    .Append(after.FirstBlockGap < float.MaxValue ? F(after.FirstBlockGap) : "-").Append(" | ")
                    .Append(F(after.PeakDecel)).Append(" | ")
                    .Append(after.ReachedZero ? F(after.TimeToZero) : "never").Append(" | ")
                    .Append(after.MinBodyBeforeUTurn < float.MaxValue ? F(after.MinBodyBeforeUTurn) : "-")
                    .Append(" | ").Append(after.StateAtStop).AppendLine(" |");
            }

            sb.AppendLine();
        }

        private static readonly string[] BeforeRows =
        {
            "| 8.00 | before | 8.94 | 6.00 | 1.30 | 2.50 | StoppedForPerson |",
            "| 11.00 | before | 12.61 | 6.00 | 1.80 | 3.36 | StoppedForPerson |",
            "| 13.00 | before | 17.44 | 6.00 | 2.13 | 2.50 | StoppedForPerson |"
        };
    }
}
