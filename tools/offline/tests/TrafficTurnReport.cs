// Offline turn report for the "cars turn smoother" brief. Reads the live city polyline export, builds the
// real lane graph, runs the real TrafficSimulation at the game's motion settings, and writes
// lab/artifacts/traffic-turn-report.md. It never asserts a measured number (only missing input fails), so a
// bad result is reported, not hidden.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using NUnit.Framework;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed partial class TrafficTurnReport
    {
        private const string LabRoot = @"A:\ZomberaTemp\traffic-crowd\gate";
        private const string RoadJson = @"A:\Zombera\artifacts\grandplan-live\city-polylines-2026-11.json";
        private const string Artifact = LabRoot + @"\artifacts\traffic-turn-report.md";
        public const int CarCap = 40;
        public const int Seed = 20261101;
        private const int WarmupTicks = 30 * 30;
        private const int MeasuredTicks = 180 * 30;

        private static readonly Config[] Configs =
        {
            new(0f, 0f, 0f, "before (w=0, rate=0, ceiling=0)"),
            new(0f, 0f, 90f, "ceiling only (w=0, rate=0, ceiling=90)"),
            new(5f, 40f, 0f, "look-ahead+braking only (w=5, rate=40, ceiling=0)"),
            new(5f, 40f, 90f, "w=5, rate=40, ceiling=90"),
            new(3.5f, 40f, 90f, "w=3.5, rate=40, ceiling=90"),
            new(2.5f, 60f, 90f, "w=2.5, rate=60, ceiling=90"),
            new(5f, 60f, 90f, "w=5, rate=60, ceiling=90"),
            new(5f, 30f, 90f, "w=5, rate=30, ceiling=90"),
            new(5f, 35f, 90f, "w=5, rate=35, ceiling=90"),
            new(8f, 30f, 90f, "w=8, rate=30, ceiling=90")
        };

        private const int ChosenIndex = 7;

        private static readonly string[] ClassNames = { "Highway", "Arterial", "Local" };
        private static readonly string[] KindNames = { "straight", "bend", "junction", "same-road/180" };
        private static readonly string[] RoadClassNames = { "Highway", "Arterial", "Local" };

        [Test]
        public void WritesTheTrafficTurnReport()
        {
            if (!File.Exists(RoadJson)) Assert.Fail("missing road set: " + RoadJson);

            var roads = LoadRoads(RoadJson);
            if (roads.Count == 0) Assert.Fail("road set holds no polylines: " + RoadJson);

            var graph = TrafficLaneGraphBuilder.Build(roads, BuildLaneSettings());
            if (graph.IsEmpty) Assert.Fail("the real road set produced an empty lane graph");

            var results = new TurnMeasurement[Configs.Length];
            for (var i = 0; i < Configs.Length; i++)
            {
                var config = Configs[i];
                results[i] = TrafficTurnRun.Measure(roads, graph, config.W, config.Rate, config.PoseRate,
                    config.Label, WarmupTicks, MeasuredTicks);
            }

            // Same chosen settings with the new people search on, to confirm the turning numbers hold.
            var peopleOn = TrafficTurnRun.Measure(roads, graph, Configs[ChosenIndex].W,
                Configs[ChosenIndex].Rate, Configs[ChosenIndex].PoseRate,
                Configs[ChosenIndex].Label + " + people on", WarmupTicks, MeasuredTicks,
                TrafficPeopleReport.BuildLaneCentrePeople(graph));

            Directory.CreateDirectory(Path.GetDirectoryName(Artifact) ?? LabRoot);
            File.WriteAllText(Artifact, BuildMarkdown(roads, graph, results, peopleOn), new UTF8Encoding(false));
            TestContext.Progress.WriteLine("TRAFFIC TURN REPORT " + Artifact);
        }

        private static string BuildMarkdown(IReadOnlyList<RoadPolyline> roads, TrafficLaneGraph graph,
            TurnMeasurement[] results, TurnMeasurement peopleOn)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Traffic turn report (lab)");
            sb.AppendLine();
            AppendRoadSet(sb, roads, graph);
            sb.AppendLine();
            foreach (var result in results) AppendMeasurement(sb, result);
            AppendRateCauses(sb, results);
            AppendComparison(sb, results);
            TrafficPeopleReport.AppendPeopleOn(sb, peopleOn);
            AppendCutTable(sb, results);
            AppendOffRoad(sb, results);
            AppendScenarios(sb);
            AppendOnlyUnity(sb);
            return sb.ToString();
        }

        private static void AppendRoadSet(StringBuilder sb, IReadOnlyList<RoadPolyline> roads,
            TrafficLaneGraph graph)
        {
            sb.Append("Road set: `").Append(RoadJson).AppendLine("`");
            sb.AppendLine();
            sb.Append("Classes: ");
            for (var c = 0; c < ClassNames.Length; c++)
            {
                var count = CountClass(roads, (RoadClass)c);
                sb.Append(ClassNames[c]).Append('=').Append(count).Append(c == 2 ? ". " : ", ");
            }

            sb.Append("Total polylines: ").Append(roads.Count).AppendLine(".");
            sb.Append("Graph: lanes=").Append(graph.LaneCount).Append(" nodes=").Append(graph.NodeCount);
            sb.Append(" degree>=3=").Append(CountJunctions(graph));
            sb.Append(" strandedLanes=").Append(graph.StrandedLaneCount).AppendLine(".");
            sb.AppendLine("Run: real `TrafficSimulation`, seed 20261101, dt=1/30 s, 30 s warm-up then 180 s " +
                          "measured, 40-car cap. Focus is fixed at the road-set vertex centroid with a " +
                          "20-300 m spawn ring and the despawn radius disabled, so the same 40 cars keep driving " +
                          "the whole measured window instead of being recycled around the player.");
            sb.AppendLine("Motion settings are the `TrafficSystem` defaults (13/11/8 m/s, 3 m/s^2, 6 m/s^2, 8 m gap, " +
                          "1.5 m connector, 10 m successor look-ahead); only w, the turn heading rate and the " +
                          "reported-tangent ceiling vary per row. With the heading limit on, the successor is " +
                          "chosen at max(look-ahead, ResolveScanDistance) so a highway car brakes in time.");
        }

        private static void AppendMeasurement(StringBuilder sb, TurnMeasurement m)
        {
            sb.AppendLine();
            sb.Append("## ").AppendLine(m.Label);
            sb.AppendLine();
            sb.Append("active cars min/mean/max = ").Append(m.ActiveMin).Append('/').Append(F(m.MeanActive))
                .Append('/').Append(m.ActiveMax);
            sb.Append("; w=").Append(F(m.HalfWindow)).Append("; heading rate=").Append(F(m.Rate))
                .Append("; ceiling=").Append(F(m.PoseRate));
            sb.Append("; mean speed ").Append(F(m.MeanSpeed)).Append(" m/s");
            sb.Append("; stopped ").Append(Pct(m.StoppedFraction));
            sb.Append("; waiting@junction ").Append(Pct(m.WaitingFraction));
            sb.Append("; joins ").Append(F(m.JoinsPerMinute)).AppendLine("/min.");
            sb.Append("Sharpest window: ").Append(F(m.SharpestRate)).Append(" deg/s at ")
                .Append(F(m.SharpestSpeed)).Append(" m/s, ").Append(ClassNames[m.SharpestClass]).Append(' ')
                .Append(KindNames[(int)m.SharpestKind]).AppendLine(".");
            sb.Append("Single-step heading max ").Append(F(m.MaxStepHeadingRate)).Append(" deg/s.");
            sb.Append(" Events >60/90: ").Append(m.EventsAbove60).Append('/').Append(m.EventsAbove90).Append('.');
            sb.Append(" Tick cost ").Append(F(m.StepMicroseconds)).Append(" us/step.");
            sb.Append(" Reservation timeouts ").Append(m.ReservationTimeouts).AppendLine(".");
            sb.Append("Spawn target ").Append(m.TargetCount).Append("; spawned total ").Append(m.SpawnedTotal)
                .Append("; rejections ").Append(m.RejectionSummary).AppendLine(".");
            if (m.PoseRate > 0f)
                sb.Append("Reported tangent vs true chord: max lag ").Append(F(m.MaxPoseYawLag))
                    .Append(" deg at (").Append(F(m.MaxPoseYawLagAt.x)).Append(", ")
                    .Append(F(m.MaxPoseYawLagAt.z)).AppendLine(").");
            sb.AppendLine();
            AppendClassTable(sb, m);
            sb.AppendLine();
            AppendKindTable(sb, m);
            sb.AppendLine();
            AppendSpeedTable(sb, m);
            sb.AppendLine();
            AppendPopTable(sb, m);
        }

        private static void AppendSpeedTable(StringBuilder sb, TurnMeasurement m)
        {
            sb.AppendLine("| class | mean speed (m/s) |");
            sb.AppendLine("|---|---:|");
            for (var c = 0; c < ClassNames.Length; c++)
                sb.Append("| ").Append(ClassNames[c]).Append(" | ").Append(F(m.ClassMeanSpeed(c)))
                    .AppendLine(" |");
        }

        private static void AppendClassTable(StringBuilder sb, TurnMeasurement m)
        {
            sb.AppendLine("| class | samples | p50 | p95 | p99 | max |");
            sb.AppendLine("|---|---:|---:|---:|---:|---:|");
            for (var c = 0; c < ClassNames.Length; c++)
            {
                var s = m.ClassStats(c);
                sb.Append("| ").Append(ClassNames[c]).Append(" | ").Append(s.Count).Append(" | ")
                    .Append(F(s.P50)).Append(" | ").Append(F(s.P95)).Append(" | ").Append(F(s.P99))
                    .Append(" | ").Append(F(s.Max)).AppendLine(" |");
            }

            var all = m.AllStats();
            sb.Append("| all | ").Append(all.Count).Append(" | ").Append(F(all.P50)).Append(" | ")
                .Append(F(all.P95)).Append(" | ").Append(F(all.P99)).Append(" | ").Append(F(all.Max))
                .AppendLine(" |");
        }

        private static void AppendKindTable(StringBuilder sb, TurnMeasurement m)
        {
            sb.AppendLine("| turn kind | samples | p50 | p95 | p99 | max |");
            sb.AppendLine("|---|---:|---:|---:|---:|---:|");
            for (var k = 0; k < KindNames.Length; k++)
            {
                var s = m.KindStats(k);
                sb.Append("| ").Append(KindNames[k]).Append(" | ").Append(s.Count).Append(" | ")
                    .Append(F(s.P50)).Append(" | ").Append(F(s.P95)).Append(" | ").Append(F(s.P99))
                    .Append(" | ").Append(F(s.Max)).AppendLine(" |");
            }
        }

        private static void AppendPopTable(StringBuilder sb, TurnMeasurement m)
        {
            sb.AppendLine("| pop metric | value |");
            sb.AppendLine("|---|---:|");
            sb.AppendLine("| max single-step position jump (m) | " + F(m.MaxPositionJump) + " |");
            sb.AppendLine("| max single-step tangent jump (deg) | " + F(m.MaxTangentJump) + " |");
            sb.AppendLine("| max position jump while stopped (m) | " + F(m.MaxStoppedPositionJump) + " |");
            sb.AppendLine("| max tangent jump while stopped (deg) | " + F(m.MaxStoppedTangentJump) + " |");
            sb.AppendLine("| max position jump across a join (m) | " + F(m.MaxJoinPositionJump) + " |");
            sb.AppendLine("| max tangent jump across a join (deg) | " + F(m.MaxJoinTangentJump) + " |");
            sb.AppendLine("| max position jump into park (m) | " + F(m.MaxParkPositionJump) + " |");
            sb.AppendLine("| max tangent jump into park (deg) | " + F(m.MaxParkTangentJump) + " |");
        }

        private static void AppendComparison(StringBuilder sb, TurnMeasurement[] results)
        {
            var before = results[0];
            var after = results[ChosenIndex];
            sb.AppendLine();
            sb.Append("## Before vs chosen (").Append(after.Label).AppendLine(")");
            sb.AppendLine();
            sb.AppendLine("| class | p99 before | p99 after | max before | max after | mean m/s before | mean m/s after |");
            sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|");
            for (var c = 0; c < ClassNames.Length; c++)
            {
                var a = before.ClassStats(c);
                var b = after.ClassStats(c);
                sb.Append("| ").Append(ClassNames[c]).Append(" | ").Append(F(a.P99)).Append(" | ")
                    .Append(F(b.P99)).Append(" | ").Append(F(a.Max)).Append(" | ").Append(F(b.Max))
                    .Append(" | ").Append(F(before.ClassMeanSpeed(c))).Append(" | ")
                    .Append(F(after.ClassMeanSpeed(c))).AppendLine(" |");
            }

            sb.AppendLine();
            sb.AppendLine("| kind | p99 before | p99 after | max before | max after |");
            sb.AppendLine("|---|---:|---:|---:|---:|");
            for (var k = 0; k < KindNames.Length; k++)
            {
                var a = before.KindStats(k);
                var b = after.KindStats(k);
                sb.Append("| ").Append(KindNames[k]).Append(" | ").Append(F(a.P99)).Append(" | ")
                    .Append(F(b.P99)).Append(" | ").Append(F(a.Max)).Append(" | ").Append(F(b.Max))
                    .AppendLine(" |");
            }

            sb.AppendLine();
            sb.Append("Mean speed before/after ").Append(F(before.MeanSpeed)).Append('/')
                .Append(F(after.MeanSpeed)).Append(" m/s; joins ").Append(F(before.JoinsPerMinute)).Append('/')
                .Append(F(after.JoinsPerMinute)).Append("/min; stopped ").Append(Pct(before.StoppedFraction))
                .Append('/').Append(Pct(after.StoppedFraction)).Append("%; waiting@junction ")
                .Append(Pct(before.WaitingFraction)).Append('/').Append(Pct(after.WaitingFraction))
                .AppendLine("%.");
            sb.Append("Reservation timeouts before/after ").Append(before.ReservationTimeouts).Append('/')
                .Append(after.ReservationTimeouts).AppendLine(".");
            sb.Append("Events >60/90 before ").Append(before.EventsAbove60).Append('/')
                .Append(before.EventsAbove90).Append(", after ").Append(after.EventsAbove60).Append('/')
                .Append(after.EventsAbove90).AppendLine(".");
            sb.Append("Reported tangent vs true chord: max lag ").Append(F(after.MaxPoseYawLag))
                .AppendLine(" deg.");
            sb.Append("Pop: max position jump ").Append(F(before.MaxPositionJump)).Append('/')
                .Append(F(after.MaxPositionJump)).Append(" m; stopped position jump ")
                .Append(F(before.MaxStoppedPositionJump)).Append('/').Append(F(after.MaxStoppedPositionJump))
                .Append(" m; stopped tangent jump ").Append(F(before.MaxStoppedTangentJump)).Append('/')
                .Append(F(after.MaxStoppedTangentJump)).AppendLine(" deg.");
            AppendTopEvents(sb, after);
        }

        /// <summary>The two causes tested separately: look-ahead+braking alone, ceiling alone, then both.</summary>
        private static void AppendRateCauses(StringBuilder sb, TurnMeasurement[] results)
        {
            sb.AppendLine();
            sb.AppendLine("## Rate target, causes separated");
            sb.AppendLine();
            sb.AppendLine("| run | junction p99 | junction max | all max | events >60 | events >90 |");
            sb.AppendLine("|---|---:|---:|---:|---:|---:|");
            var indexes = new[] { 0, 2, 1, ChosenIndex };
            for (var i = 0; i < indexes.Length; i++)
            {
                var m = results[indexes[i]];
                var junction = m.KindStats((int)TurnKind.Junction);
                sb.Append("| ").Append(m.Label).Append(" | ").Append(F(junction.P99)).Append(" | ")
                    .Append(F(junction.Max)).Append(" | ").Append(F(m.AllStats().Max)).Append(" | ")
                    .Append(m.EventsAbove60).Append(" | ").Append(m.EventsAbove90).AppendLine(" |");
            }
        }

        private static void AppendTopEvents(StringBuilder sb, TurnMeasurement m)
        {
            sb.AppendLine();
            sb.Append("Worst five turn events (geometry)");
            sb.AppendLine();
            sb.AppendLine("| rate | kind | class | angle | from len | to len | from class | to class | XZ |");
            sb.AppendLine("|---:|---|---:|---:|---:|---:|---|---|---|");
            for (var i = 0; i < m.TopEvents.Count; i++)
            {
                var e = m.TopEvents[i];
                sb.Append("| ").Append(F(e.Rate)).Append(" | ").Append(KindNames[(int)e.Kind]).Append(" | ")
                    .Append(ClassNames[e.ClassIndex]).Append(" | ").Append(F(e.Angle)).Append(" | ")
                    .Append(F(e.FromLength)).Append(" | ").Append(F(e.ToLength)).Append(" | ")
                    .Append(RoadClassNames[(int)e.FromClass]).Append(" | ")
                    .Append(RoadClassNames[(int)e.ToClass]).Append(" | (").Append(F(e.Position.x))
                    .Append(", ").Append(F(e.Position.z)).AppendLine(") |");
            }
        }

        private static void AppendCutTable(StringBuilder sb, TurnMeasurement[] results)
        {
            sb.AppendLine();
            sb.AppendLine("## Rounded-path lateral cut and road surface");
            sb.AppendLine();
            sb.AppendLine("| run | class | corner samples | max cut (m) | min source-road margin (m) | " +
                          "min nearest-road margin (m) | on road (nearest) |");
            sb.AppendLine("|---|---|---:|---:|---:|---:|---:|");
            for (var r = 1; r < results.Length; r++)
            {
                var m = results[r];
                if (m.HalfWindow <= 0f) continue;
                for (var c = 0; c < ClassNames.Length; c++)
                {
                    sb.Append("| ").Append(m.Label).Append(" | ").Append(ClassNames[c]).Append(" | ")
                        .Append(m.CornerSamples(c)).Append(" | ").Append(F(m.MaxCut(c))).Append(" | ")
                        .Append(F(m.WorstSourceMargin(c))).Append(" | ")
                        .Append(F(m.WorstBodyMargin(c))).Append(" | ");
                    var samples = m.CornerSamples(c);
                    sb.Append(samples == 0 ? "n/a" : Pct((double)m.OnRoadSamples(c) / samples)).AppendLine(" |");
                }
            }

            sb.AppendLine();
            sb.AppendLine("Cut = rounded position away from the current lane centreline (plus connector when " +
                          "mid-join). Margin = road half width - (distance to that road's centreline + 1 m body " +
                          "half width); both columns are true minima, and the nearest-road column considers every " +
                          "road, including the crossing road inside a junction. On road uses the nearest-road margin.");
        }

        private static void AppendOffRoad(StringBuilder sb, TurnMeasurement[] results)
        {
            sb.AppendLine();
            sb.AppendLine("## Off-road places (nearest-road margin < 0)");
            sb.AppendLine();
            sb.AppendLine("| run | class | margin (m) | nearest road class | XZ |");
            sb.AppendLine("|---|---|---:|---|---|");
            var any = false;
            for (var r = 1; r < results.Length; r++)
            {
                var m = results[r];
                for (var i = 0; i < m.OffRoadPlaces.Count; i++)
                {
                    var place = m.OffRoadPlaces[i];
                    if (place.Margin >= -0.05f) continue;
                    any = true;
                    sb.Append("| ").Append(m.Label).Append(" | ").Append(ClassNames[place.ClassIndex])
                        .Append(" | ").Append(F(place.Margin)).Append(" | ")
                        .Append(RoadClassNames[(int)place.NearestClass]).Append(" | (")
                        .Append(F(place.Position.x)).Append(", ").Append(F(place.Position.z))
                        .AppendLine(") |");
                }
            }

            if (!any) sb.AppendLine("| none | | | | |");
        }

        private static void AppendOnlyUnity(StringBuilder sb)
        {
            sb.AppendLine();
            sb.AppendLine("## Rendered-only behaviour");
            sb.AppendLine();
            sb.AppendLine("Transform yaw follows this reported tangent through `TrafficSystem.RotationFor`, so " +
                          "the measured rate is what the rendered car turns at. Wheel spin, body roll and whether " +
                          "the interpolation between 30 Hz ticks reads smoothly in the actual scene are only " +
                          "visible in Unity; this report can show the numbers, not the frame pacing.");
        }

        private static int CountClass(IReadOnlyList<RoadPolyline> roads, RoadClass roadClass)
        {
            var count = 0;
            for (var i = 0; i < roads.Count; i++)
                if (roads[i].roadClass == roadClass) count++;
            return count;
        }

        private static int CountJunctions(TrafficLaneGraph graph)
        {
            var count = 0;
            for (var i = 0; i < graph.NodeCount; i++)
                if (graph.Nodes[i].Degree >= 3) count++;
            return count;
        }

        private static TrafficLaneGraphSettings BuildLaneSettings()
        {
            return new TrafficLaneGraphSettings { LeftHandTraffic = true };
        }

        /// <summary>
        ///     A real junction in the middle of the dense city grid. The bounding-box centre and the vertex
        ///     mean both land in empty land here: a handful of long outlier roads stretch the box, and the
        ///     dense grid has most of its points far from their mean. The median junction is on the network,
        ///     so the spawn ring keeps finding lanes and the 40 cars keep driving.
        /// </summary>
        public static Vector3 Focus(TrafficLaneGraph graph)
        {
            var xs = new List<float>(graph.NodeCount);
            var zs = new List<float>(graph.NodeCount);
            for (var i = 0; i < graph.NodeCount; i++)
            {
                if (graph.Nodes[i].Degree < 3) continue;
                xs.Add(graph.Nodes[i].Position.x);
                zs.Add(graph.Nodes[i].Position.z);
            }

            if (xs.Count == 0) return Vector3.zero;
            xs.Sort();
            zs.Sort();
            var targetX = xs[xs.Count / 2];
            var targetZ = zs[zs.Count / 2];

            var best = Vector3.zero;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < graph.NodeCount; i++)
            {
                if (graph.Nodes[i].Degree < 3) continue;
                var dx = graph.Nodes[i].Position.x - targetX;
                var dz = graph.Nodes[i].Position.z - targetZ;
                var distance = dx * dx + dz * dz;
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                best = graph.Nodes[i].Position;
            }

            return best;
        }

        private static List<RoadPolyline> LoadRoads(string path)
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (!document.RootElement.TryGetProperty("polylines", out var polylines)) return new List<RoadPolyline>();

            var roads = new List<RoadPolyline>();
            foreach (var element in polylines.EnumerateArray())
            {
                var road = new RoadPolyline
                {
                    id = element.GetProperty("id").GetInt32(),
                    roadClass = ParseClass(element.GetProperty("roadClass").GetString()),
                    widthMeters = (float)element.GetProperty("widthMeters").GetDouble(),
                    pointsXZ = new List<Vector2>()
                };
                foreach (var point in element.GetProperty("pointsXZ").EnumerateArray())
                    road.pointsXZ.Add(new Vector2((float)point[0].GetDouble(), (float)point[1].GetDouble()));
                roads.Add(road);
            }

            return roads;
        }

        private static RoadClass ParseClass(string value)
        {
            return value == "Highway" ? RoadClass.Highway
                : value == "Arterial" ? RoadClass.Arterial
                : RoadClass.Local;
        }

        private static string F(float value) => value.ToString("0.0", CultureInfo.InvariantCulture);
        private static string F(double value) => value.ToString("0.0", CultureInfo.InvariantCulture);
        private static string Pct(double fraction) => (fraction * 100.0).ToString("0.0", CultureInfo.InvariantCulture);

        private readonly struct Config
        {
            public Config(float w, float rate, float poseRate, string label)
            {
                W = w;
                Rate = rate;
                PoseRate = poseRate;
                Label = label;
            }

            public float W { get; }
            public float Rate { get; }
            public float PoseRate { get; }
            public string Label { get; }
        }
    }
}
