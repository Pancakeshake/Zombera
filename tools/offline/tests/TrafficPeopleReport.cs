// Offline report for the "cars stop for people" brief. Runs the real lane graph and TrafficSimulation
// over the live city polylines; writes lab/artifacts/traffic-people-report.md. It asserts only that the
// input exists, never that a measured number is good.

using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    public sealed partial class TrafficPeopleReport
    {
        private const string LabRoot = @"A:\ZomberaTemp\traffic-crowd\gate";
        private const string RoadJson = @"A:\Zombera\artifacts\grandplan-live\city-polylines-2026-11.json";
        private const string Artifact = LabRoot + @"\artifacts\traffic-people-report.md";
        private const float Dt = 1f / 30f;
        private const int CarCap = 40;
        private const int Seed = 20261101;
        private const float CarHalfLength = 2.25f;
        private const float CarHalfWidth = 1f;

        private static readonly string[] ClassNames = { "Highway", "Arterial", "Local" };
        private static readonly float[] ClassSpeeds = { 13f, 11f, 8f };

        [Test]
        public void WritesTheTrafficPeopleReport()
        {
            if (!File.Exists(RoadJson)) Assert.Fail("missing road set: " + RoadJson);

            var roads = LoadRoads(RoadJson);
            if (roads.Count == 0) Assert.Fail("road set holds no polylines: " + RoadJson);
            var graph = TrafficLaneGraphBuilder.Build(roads, BuildLaneSettings());
            if (graph.IsEmpty) Assert.Fail("the real road set produced an empty lane graph");

            var sb = new StringBuilder();
            sb.AppendLine("# Traffic people report (lab)");
            sb.AppendLine();
            AppendHeader(sb, roads, graph);
            AppendCost(sb, roads, graph);
            AppendScripted(sb, roads, graph);
            AppendPlayerRoute(sb, roads, graph);
            AppendFollowerDecel(sb, roads, graph);
            AppendWalkerFlow(sb, roads, graph);
            AppendFalseStops(sb, roads, graph);
            AppendOnlyUnity(sb);

            Directory.CreateDirectory(Path.GetDirectoryName(Artifact) ?? LabRoot);
            File.WriteAllText(Artifact, sb.ToString(), new UTF8Encoding(false));
            TestContext.Progress.WriteLine("TRAFFIC PEOPLE REPORT " + Artifact);
        }

        private static void AppendHeader(StringBuilder sb, IReadOnlyList<RoadPolyline> roads,
            TrafficLaneGraph graph)
        {
            sb.AppendLine("Road set: `" + RoadJson + "`; graph lanes=" + graph.LaneCount + " nodes=" +
                          graph.NodeCount + ".");
            sb.AppendLine();
            sb.AppendLine("Pure defaults are off (`PeopleCorridorHalfWidthMeters = 0`, empty list). The " +
                          "TrafficSystem serialized defaults used for the after runs are 1.5 m corridor, " +
                          "4 m look-ahead margin, 2.5 m stop margin, 1 s prediction, 0.5 s resume delay, " +
                          "6 m/s^2 braking. Before runs keep the same seed and settings with the new search off.");
            sb.AppendLine();
            sb.AppendLine("`Closest` is the distance from the person point to the nearest point of a 4.5 m x " +
                          "2.0 m car rectangle at the reported pose; 0 means the point was inside the body.");
            sb.AppendLine();
            sb.Append(CountClasses(roads));
            sb.AppendLine("Run: dt=1/30 s, 6 s per scripted case unless stated, 3 cars in the queue case. " +
                          "An off run cannot stop for a civilian or squad member at all; it only shows the " +
                          "old behaviour.");
        }

        private static string CountClasses(IReadOnlyList<RoadPolyline> roads)
        {
            var counts = new int[3];
            for (var i = 0; i < roads.Count; i++) counts[(int)roads[i].roadClass]++;
            return "Polylines: Highway=" + counts[0] + " Arterial=" + counts[1] + " Local=" + counts[2] + ". ";
        }

        private static void AppendCost(StringBuilder sb, IReadOnlyList<RoadPolyline> roads,
            TrafficLaneGraph graph)
        {
            var off = MeasureCityRun(roads, graph, 0f, out _);
            var on = MeasureCityRun(roads, graph, 1.5f, out _);
            sb.AppendLine("## Cost (40 cars, 40 stationary people on lane centres, 600 ticks)");
            sb.AppendLine();
            sb.AppendLine("| run | us/tick | mean speed m/s | joins/min |");
            sb.AppendLine("|---|---:|---:|---:|");
            sb.Append("| people off | ").Append(F(off.Microseconds)).Append(" | ").Append(F(off.MeanSpeed))
                .Append(" | ").Append(F(off.JoinsPerMinute)).AppendLine(" |");
            sb.Append("| people on | ").Append(F(on.Microseconds)).Append(" | ").Append(F(on.MeanSpeed))
                .Append(" | ").Append(F(on.JoinsPerMinute)).AppendLine(" |");
            sb.AppendLine();
        }

        private static void AppendScripted(StringBuilder sb, IReadOnlyList<RoadPolyline> roads,
            TrafficLaneGraph graph)
        {
            sb.AppendLine("## Scripted cases, before (off) and after (on)");
            sb.AppendLine();
            sb.AppendLine("| class | case | run | closest m | peak decel m/s^2 | max speed step m/s | " +
                          "within 1 m | state |");
            sb.AppendLine("|---|---|---|---:|---:|---:|---|---|");
            var cases = new[]
            {
                "standing in lane", "crossing 1.4 m/s", "steps out 1 m", "steps out 3 m",
                "around 90 deg corner", "queue of three", "squad member", "stands 20 s"
            };
            for (var c = 0; c < ClassSpeeds.Length; c++)
            {
                var laneId = FindLongLane(graph, roads, (RoadClass)c);
                if (laneId < 0) continue;
                for (var k = 0; k < cases.Length; k++)
                {
                    var before = RunCase(roads, graph, laneId, c, k, 0f);
                    var after = RunCase(roads, graph, laneId, c, k, 1.5f);
                    AppendCaseRow(sb, c, cases[k], "before", before);
                    AppendCaseRow(sb, c, cases[k], "after", after);
                }
            }
        }

        private static void AppendCaseRow(StringBuilder sb, int classIndex, string name, string run,
            in CaseResult r)
        {
            sb.Append("| ").Append(ClassNames[classIndex]).Append(" | ").Append(name).Append(" | ")
                .Append(run).Append(" | ").Append(F(r.Closest)).Append(" | ").Append(F(r.PeakDecel))
                .Append(" | ").Append(F(r.MaxSpeedStep)).Append(" | ").Append(r.WithinOne ? "yes" : "no")
                .Append(" | ").Append(r.State).AppendLine(" |");
        }

        internal static void AppendPeopleOn(StringBuilder sb, TurnMeasurement m)
        {
            var junction = m.KindStats((int)TurnKind.Junction);
            sb.AppendLine();
            sb.AppendLine("## Chosen settings with people on");
            sb.AppendLine();
            sb.AppendLine("| run | junction p99 | junction max | all p99 | all max | mean speed | " +
                          "stopped | joins/min |");
            sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|");
            sb.Append("| ").Append(m.Label).Append(" | ").Append(F(junction.P99)).Append(" | ")
                .Append(F(junction.Max)).Append(" | ").Append(F(m.AllStats().P99)).Append(" | ")
                .Append(F(m.AllStats().Max)).Append(" | ").Append(F(m.MeanSpeed)).Append(" | ")
                .Append(Pct(m.StoppedFraction)).Append("% | ").Append(F(m.JoinsPerMinute))
                .AppendLine(" |");
            sb.AppendLine();
            sb.AppendLine("People are stationary on 40 lane centres, the corridor is 1.5 m, braking is 6 " +
                          "m/s^2 and the stop margin is 2.5 m from the car front. This row shows turning " +
                          "is not degraded by the people search.");
        }

        /// <summary>Forty stationary people on real lane centres, spread across the graph.</summary>
        internal static IReadOnlyList<TrafficPerson> BuildLaneCentrePeople(TrafficLaneGraph graph)
        {
            var people = new List<TrafficPerson>(40);
            var step = Mathf.Max(1, graph.LaneCount / 40);
            for (var laneId = 0; laneId < graph.LaneCount && people.Count < 40; laneId += step)
            {
                var lane = graph.Lanes[laneId];
                if (lane.Length < 5f) continue;
                people.Add(new TrafficPerson(lane.SamplePosition(lane.Length * 0.5f), Vector3.zero));
            }

            return people;
        }

        private static void AppendOnlyUnity(StringBuilder sb)
        {
            sb.AppendLine("## Only Unity can show");
            sb.AppendLine();
            sb.AppendLine("Whether the transform/animator actually reads a stop as a stop (rather than a " +
                          "sliding car), the honk clip and crowd reaction to it, and whether a bridge over a " +
                          "road looks wrong. This report is horizontal-only: a person on a bridge directly " +
                          "above a lane is inside the XZ corridor and WILL stop cars under them. The lane " +
                          "graph has no vertical structure, so the fix is not to act on it here; the report " +
                          "flags it rather than hiding it. The binding's per-frame cost (roster/crowd lookups " +
                          "cached once a second) can only be seen in a player build.");
        }

        // ------------------------------------------------------------------ simulation helpers

        private static List<RoadPolyline> LoadRoads(string path)
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (!document.RootElement.TryGetProperty("polylines", out var polylines))
                return new List<RoadPolyline>();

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

        private static TrafficLaneGraphSettings BuildLaneSettings()
        {
            return new TrafficLaneGraphSettings { LeftHandTraffic = true };
        }

        private struct CaseResult
        {
            public float Closest;
            public float PeakDecel;
            public float MaxSpeedStep;
            public bool WithinOne;
            public bool Honked;
            public bool GaveUp;
            public bool Rejoined;
            public string State;
        }

        private static string F(float value) => value.ToString("0.00", CultureInfo.InvariantCulture);
        private static string F(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);
        private static string Pct(double fraction) =>
            (fraction * 100.0).ToString("0.00", CultureInfo.InvariantCulture) + "%";
    }

}
