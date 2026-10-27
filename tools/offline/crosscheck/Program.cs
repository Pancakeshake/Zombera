// Differential test: our TrafficLaneGraphBuilder vs the existing PolylineRoadGraphBuilder, both fed
// the same synthetic polylines. For every case compare node count, degree multiset, connected-component
// count, dead-end count and junction count. Every disagreement is classified against the known old
// builder defect (single-cell quantise) or the weld-radius policy difference; anything left is reported
// as UNEXPLAINED.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.OfflineCrosscheck
{
    internal sealed class CaseResult
    {
        public CrossCase Case;
        public Topology Old;
        public Topology Ours;
        public Topology OldPredicted;
        public Topology OursPredicted;
        public bool OldModelOk;
        public bool OursModelOk;
        public bool Agree;
        public int FilterDropped;
        public int DedupeDropped;
        public int LaneDropped;
        public int DegreeFieldMismatches;
        public int StraddlePairs;
        public int RadiusPairs;
        public int OldVehicleSegments;
        public double MinStraddleGap = double.MaxValue;
        public double MinRadiusGap = double.MaxValue;
        public readonly List<string> Causes = new();
        public readonly List<string> Issues = new();

        public string CauseKey => Causes.Count == 0 ? "none" : string.Join("+", Causes);
    }

    internal static class Program
    {
        private const int SeedsPerFairFamily = 25;
        private const int SeedsPerDivergenceFamily = 12;
        private const float WeldRadius = 1.5f;

        public static int Main(string[] args)
        {
            var projectDir = FindProjectDir();
            var outDir = Path.Combine(projectDir, "out");
            Directory.CreateDirectory(outDir);

            var settings = new TrafficLaneGraphSettings
            {
                LaneWidthMeters = 3f,
                DefaultRoadWidthMeters = 6f,
                MinimumLaneCount = 2,
                WeldRadiusMeters = WeldRadius,
                DuplicateToleranceMeters = 0.75f,
                MinimumLaneLengthMeters = 0.25f,
                LeftHandTraffic = true,
                RoadClassFilter = TrafficRoadClassFilter.All
            };
            var roadSettings = new RoadNetworkSettings();

            var cases = CaseGenerator.GenerateAll(SeedsPerFairFamily, SeedsPerDivergenceFamily);
            var results = new List<CaseResult>(cases.Count);
            foreach (var c in cases) results.Add(Analyse(c, settings, roadSettings));

            var fair = results.Where(r => r.Case.Fair).ToList();
            var divergent = results.Where(r => !r.Case.Fair).ToList();
            var sb = new StringBuilder(8192);

            sb.AppendLine("crosscheck corpus cases=" + results.Count +
                          " fair=" + fair.Count + " divergence=" + divergent.Count);
            sb.AppendLine();

            // ---- per-family agreement ----------------------------------------------------------
            sb.AppendLine("per-family agreement (fair corpus, all five metrics):");
            foreach (var family in CaseGenerator.FairFamilies)
            {
                var group = fair.Where(r => r.Case.Family == family).ToList();
                sb.AppendLine("  " + family.PadRight(14) + " cases=" + group.Count +
                              " agree=" + group.Count(r => r.Agree) + "/" + group.Count +
                              " (" + Pct(group.Count(r => r.Agree), group.Count) + ")");
            }

            foreach (var family in CaseGenerator.DivergenceFamilies)
            {
                var group = divergent.Where(r => r.Case.Family == family).ToList();
                sb.AppendLine("  " + family.PadRight(14) + " cases=" + group.Count +
                              " agree=" + group.Count(r => r.Agree) + "/" + group.Count +
                              " (" + Pct(group.Count(r => r.Agree), group.Count) + ")" +
                              " causes=" + Histogram(group.Select(r => r.CauseKey)));
            }

            sb.AppendLine();
            var fairAgree = fair.Count(r => r.Agree);
            sb.AppendLine("FAIR agreement=" + fairAgree + "/" + fair.Count + " (" + Pct(fairAgree, fair.Count) + ")");
            sb.AppendLine("  node-count    agree=" + fair.Count(r => r.Old.NodeCount == r.Ours.NodeCount) + "/" + fair.Count);
            sb.AppendLine("  degree-multiset agree=" + fair.Count(r => r.Old.DegreeKey() == r.Ours.DegreeKey()) + "/" + fair.Count);
            sb.AppendLine("  components    agree=" + fair.Count(r => r.Old.ComponentCount == r.Ours.ComponentCount) + "/" + fair.Count);
            sb.AppendLine("  dead-ends     agree=" + fair.Count(r => r.Old.DeadEnds == r.Ours.DeadEnds) + "/" + fair.Count);
            sb.AppendLine("  junctions     agree=" + fair.Count(r => r.Old.Junctions == r.Ours.Junctions) + "/" + fair.Count);

            var fairCauses = Histogram(fair.Where(r => !r.Agree).Select(r => r.CauseKey));
            sb.AppendLine("  fair disagreement cause sets: " + fairCauses);

            var sameInput = fair.Where(r => !r.Causes.Contains("FILTER") && !r.Causes.Contains("DEDUPE") &&
                                            !r.Causes.Contains("LANE_DROP")).ToList();
            var sameAgree = sameInput.Count(r => r.Agree);
            sb.AppendLine("  same-input subset (no filter/dedupe/lane-drop cause): " +
                          sameAgree + "/" + sameInput.Count + " (" + Pct(sameAgree, sameInput.Count) + ")");
            foreach (var family in CaseGenerator.FairFamilies)
            {
                var group = fair.Where(r => r.Case.Family == family && !r.Agree).ToList();
                if (group.Count > 0)
                    sb.AppendLine("    " + family.PadRight(14) + " causes=" + Histogram(group.Select(r => r.CauseKey)));
            }

            sb.AppendLine("  old segments with supportsVehicles=true: " +
                          fair.Sum(r => r.OldVehicleSegments) + " of " + fair.Sum(r => r.Old.EdgeCount));

            var fairUnexplained = fair.Where(r => !r.Agree && r.Causes.Count == 0).ToList();
            sb.AppendLine("  fair UNEXPLAINED (disagree, no cause): " + fairUnexplained.Count);
            var modelViolations = fair.Where(r => !r.OldModelOk || !r.OursModelOk).ToList();
            sb.AppendLine("  model violations: old=" + fair.Count(r => !r.OldModelOk) +
                          " ours=" + fair.Count(r => !r.OursModelOk));
            var degreeField = fair.Where(r => r.DegreeFieldMismatches > 0).ToList();
            sb.AppendLine("  TrafficNode.Degree != incident-road-degree: " + degreeField.Count +
                          " case(s), " + degreeField.Sum(r => r.DegreeFieldMismatches) + " node(s)");

            sb.AppendLine();
            sb.AppendLine("DIVERGENCE corpus (input classes where the builders differ by design):");
            sb.AppendLine("  agreement=" + divergent.Count(r => r.Agree) + "/" + divergent.Count +
                          " (" + Pct(divergent.Count(r => r.Agree), divergent.Count) + ")");
            sb.AppendLine("  cause sets: " + Histogram(divergent.Select(r => r.CauseKey)));
            sb.AppendLine("  UNEXPLAINED (disagree, no cause): " +
                          divergent.Count(r => !r.Agree && r.Causes.Count == 0));
            sb.AppendLine("  model violations: old=" + divergent.Count(r => !r.OldModelOk) +
                          " ours=" + divergent.Count(r => !r.OursModelOk));

            sb.AppendLine();
            sb.AppendLine("endpoint-pair evidence on the fair corpus:");
            var straddleCases = fair.Where(r => r.StraddlePairs > 0).ToList();
            var radiusCases = fair.Where(r => r.RadiusPairs > 0).ToList();
            sb.AppendLine("  cases with an old-unmerged pair <=0.5 m (known quantise defect): " + straddleCases.Count);
            if (straddleCases.Count > 0)
                sb.AppendLine("    smallest such gap=" + X(straddleCases.Min(r => r.MinStraddleGap)) + " m");
            sb.AppendLine("  cases with an old-unmerged pair in (0.5, 1.5] m (weld-radius policy): " + radiusCases.Count);
            if (radiusCases.Count > 0)
                sb.AppendLine("    smallest such gap=" + X(radiusCases.Min(r => r.MinRadiusGap)) + " m");

            foreach (var cause in new[] { "OLD_STRADDLE", "WELD_RADIUS", "FILTER", "DEDUPE", "LANE_DROP" })
            {
                var withCause = results.Where(r => r.Causes.Contains(cause)).ToList();
                if (withCause.Count == 0) continue;
                var minimal = withCause
                    .OrderBy(r => r.Case.Roads.Count(rr => rr != null))
                    .ThenBy(r => r.Case.Roads.Where(rr => rr?.pointsXZ != null).Sum(rr => rr.pointsXZ.Count))
                    .First();
                sb.AppendLine();
                sb.AppendLine("MINIMAL [" + cause + "] " + minimal.Case.Describe());
                sb.AppendLine("  old : " + minimal.Old.Short());
                sb.AppendLine("  ours: " + minimal.Ours.Short());
                sb.AppendLine("  difference: " + Topology.Differences(minimal.Old, minimal.Ours));
            }

            if (fairUnexplained.Count > 0 || modelViolations.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("UNEXPLAINED / MODEL-VIOLATION DETAILS:");
                foreach (var r in fairUnexplained.Concat(modelViolations).Distinct().Take(12))
                {
                    sb.AppendLine("  " + r.Case.Describe());
                    sb.AppendLine("    oldActual  : " + r.Old.Short() + " modelOk=" + r.OldModelOk);
                    sb.AppendLine("    oursActual : " + r.Ours.Short() + " modelOk=" + r.OursModelOk);
                    sb.AppendLine("    oldModel   : " + r.OldPredicted.Short());
                    sb.AppendLine("    oursModel  : " + r.OursPredicted.Short());
                    sb.AppendLine("    diff old-vs-ours: " + Topology.Differences(r.Old, r.Ours));
                    if (r.Issues.Count > 0) sb.AppendLine("    issues: " + string.Join(" | ", r.Issues));
                }
            }

            sb.AppendLine();
            sb.AppendLine("FIXED DEMONSTRATORS");
            sb.AppendLine(RunDemo("straddle-gap-0.002m", new List<RoadPolyline>
            {
                NewRoad(0, RoadClass.Local, 6f, new Vector2(-30f, 0f), new Vector2(0.249f, 0f)),
                NewRoad(1, RoadClass.Local, 6f, new Vector2(0.251f, 0f), new Vector2(30f, 0f))
            }, settings, roadSettings));
            sb.AppendLine(RunDemo("radius-gap-1.4m", new List<RoadPolyline>
            {
                NewRoad(0, RoadClass.Local, 6f, new Vector2(-30f, 0f), new Vector2(0f, 0f)),
                NewRoad(1, RoadClass.Local, 6f, new Vector2(1.4f, 0f), new Vector2(31.4f, 0f))
            }, settings, roadSettings));
            sb.AppendLine(RunDemo("same-cell-gap-0.69m", new List<RoadPolyline>
            {
                NewRoad(0, RoadClass.Local, 6f, new Vector2(-30f, -30f), new Vector2(0.26f, 0.26f)),
                NewRoad(1, RoadClass.Local, 6f, new Vector2(0.749f, 0.749f), new Vector2(30f, 30f))
            }, settings, roadSettings));
            sb.AppendLine(RunDemo("duplicate-road", new List<RoadPolyline>
            {
                NewRoad(0, RoadClass.Local, 6f, new Vector2(0f, 0f), new Vector2(20f, 0f)),
                NewRoad(1, RoadClass.Local, 6f, new Vector2(20f, 0f), new Vector2(0f, 0f))
            }, settings, roadSettings));
            sb.AppendLine(RunDemo("one-lane-width-3m", new List<RoadPolyline>
            {
                NewRoad(0, RoadClass.Local, 3f, new Vector2(0f, 0f), new Vector2(20f, 0f))
            }, settings, roadSettings));
            sb.AppendLine(RunDemo("zero-length-road", new List<RoadPolyline>
            {
                NewRoad(0, RoadClass.Local, 6f, new Vector2(5f, 5f), new Vector2(5f, 5f))
            }, settings, roadSettings));

            // Transitive welding: four separate road ends 0.95 m apart (2.85 m across the chain) become
            // one degree-4 node. The cluster diameter (2.85 m) exceeds the 1.5 m weld radius, so it is
            // reported as oversized even though every individual pair was inside the radius.
            var fan = new List<RoadPolyline>();
            for (var i = 0; i < 4; i++)
            {
                var start = new Vector2(i * 0.95f, 0f);
                fan.Add(NewRoad(i, RoadClass.Local, 6f, start,
                    start + new Vector2(0f, 1f) * (20f + i * 3f)));
            }

            var fanGraph = TrafficLaneGraphBuilder.Build(fan, settings);
            var fanOld = CreateGraph();
            PolylineRoadGraphBuilder.PopulateGraph(fanOld, fan, roadSettings);
            var fanOldTopology = TopologyBuilder.FromOld(fanOld, out _);
            var fanOurTopology = TopologyBuilder.FromOurs(fanGraph, out _, out _, out _);
            sb.AppendLine("DEMO chain-4x0.95m | old: " + fanOldTopology.Short() +
                          " | ours: " + fanOurTopology.Short() +
                          " | oursOversizedClusters=" + fanGraph.OversizedClusterCount +
                          " | oursMaxClusterDiameter=" + X(fanGraph.MaxClusterDiameterMeters) +
                          " | diff: " + Topology.Differences(fanOldTopology, fanOurTopology));

            // Zero width: the fallback width is class-based in the old builder, fixed in ours.
            var zeroWidth = NewRoad(0, RoadClass.Highway, 0f, new Vector2(0f, 0f), new Vector2(40f, 0f));
            var zeroGraph = CreateGraph();
            PolylineRoadGraphBuilder.PopulateGraph(zeroGraph, new[] { zeroWidth }, roadSettings);
            sb.AppendLine("zero-width-highway oldLaneCount=" +
                          (zeroGraph.Segments.Count > 0 ? zeroGraph.Segments[0].laneCount : 0) +
                          " oursLaneCount=" + settings.ResolveLaneCount(settings.ResolveRoadWidth(zeroWidth)) +
                          " oldWidth=" + (zeroGraph.Segments.Count > 0 ? X(zeroGraph.Segments[0].widthMeters) : "-") +
                          " oursWidth=" + X(settings.ResolveRoadWidth(zeroWidth)));

            var summary = sb.ToString();
            Console.Write(summary);
            File.WriteAllText(Path.Combine(outDir, "summary.txt"), summary);
            WriteCasesCsv(Path.Combine(outDir, "cases.csv"), results);
            WriteDisagreements(Path.Combine(outDir, "disagreements.txt"), results);
            return 0;
        }

        private static CaseResult Analyse(CrossCase c, TrafficLaneGraphSettings settings, RoadNetworkSettings roadSettings)
        {
            var result = new CaseResult { Case = c };
            var roads = c.Roads;

            var oldGraph = CreateGraph();
            PolylineRoadGraphBuilder.PopulateGraph(oldGraph, roads, roadSettings);
            var ourGraph = TrafficLaneGraphBuilder.Build(roads, settings);

            result.Old = TopologyBuilder.FromOld(oldGraph, out var oldIssues);
            result.OldVehicleSegments = oldGraph.Segments.Count(s => s != null && s.supportsVehicles);
            result.Ours = TopologyBuilder.FromOurs(ourGraph, out var laneRoadIndices,
                out result.DegreeFieldMismatches, out var ourIssues);
            result.Issues.AddRange(oldIssues);
            result.Issues.AddRange(ourIssues);

            // Road sets each builder actually consumes.
            var oldAccepted = new List<int>();
            for (var i = 0; i < roads.Count; i++)
                if (TopologyBuilder.IsValidForOld(roads[i])) oldAccepted.Add(i);
            var oursFiltered = oldAccepted.Where(i => TopologyBuilder.AcceptedByOurs(roads[i], settings)).ToList();
            var keptIndices = laneRoadIndices.OrderBy(i => i).ToList();

            result.FilterDropped = oldAccepted.Count - oursFiltered.Count;
            result.DedupeDropped = ourGraph.DroppedDuplicateRoadCount;
            result.LaneDropped = oursFiltered.Count - result.DedupeDropped - keptIndices.Count;

            var oldAcceptedRoads = oldAccepted.Select(i => roads[i]).ToList();
            var keptRoads = keptIndices.Where(i => i >= 0 && i < roads.Count).Select(i => roads[i]).ToList();

            // Independent models of both welding policies.
            result.OldPredicted = TopologyBuilder.FromPartition(
                oldAcceptedRoads, TopologyBuilder.PartitionByCells(oldAcceptedRoads));
            result.OursPredicted = TopologyBuilder.FromPartition(
                keptRoads, TopologyBuilder.PartitionByRadius(keptRoads, WeldRadius));
            result.OldModelOk = result.OldPredicted.SameAs(result.Old);
            result.OursModelOk = result.OursPredicted.SameAs(result.Ours);

            ClassifyMerges(keptRoads, result);

            result.Agree = result.Old.SameAs(result.Ours);
            if (result.FilterDropped > 0) result.Causes.Add("FILTER");
            if (result.DedupeDropped > 0) result.Causes.Add("DEDUPE");
            if (result.LaneDropped > 0) result.Causes.Add("LANE_DROP");
            if (result.StraddlePairs > 0) result.Causes.Add("OLD_STRADDLE");
            if (result.RadiusPairs > 0) result.Causes.Add("WELD_RADIUS");
            return result;
        }

        /// <summary>
        ///     Count endpoint pairs the old cell key keeps apart while OURS' radius welds them: <=0.5 m is
        ///     the known single-cell-quantise defect, (0.5, 1.5] m is the weld-radius policy difference.
        /// </summary>
        private static void ClassifyMerges(List<RoadPolyline> keptRoads, CaseResult result)
        {
            var endpointCount = keptRoads.Count * 2;
            if (endpointCount == 0) return;
            var cells = TopologyBuilder.PartitionByCells(keptRoads);
            var positions = new Vector2[endpointCount];
            for (var r = 0; r < keptRoads.Count; r++)
            {
                positions[r * 2] = keptRoads[r].pointsXZ[0];
                positions[r * 2 + 1] = keptRoads[r].pointsXZ[^1];
            }

            var radiusSq = WeldRadius * WeldRadius;
            for (var i = 0; i < endpointCount; i++)
            for (var j = i + 1; j < endpointCount; j++)
            {
                var dx = positions[i].x - positions[j].x;
                var dz = positions[i].y - positions[j].y;
                var distanceSq = dx * dx + dz * dz;
                if (distanceSq > radiusSq) continue;
                if (cells[i] == cells[j]) continue;
                var distance = Math.Sqrt(distanceSq);
                if (distance <= 0.5 + 1e-6)
                {
                    result.StraddlePairs++;
                    if (distance < result.MinStraddleGap) result.MinStraddleGap = distance;
                }
                else
                {
                    result.RadiusPairs++;
                    if (distance < result.MinRadiusGap) result.MinRadiusGap = distance;
                }
            }
        }

        private static string RunDemo(string name, List<RoadPolyline> roads,
            TrafficLaneGraphSettings settings, RoadNetworkSettings roadSettings)
        {
            var graph = CreateGraph();
            PolylineRoadGraphBuilder.PopulateGraph(graph, roads, roadSettings);
            var old = TopologyBuilder.FromOld(graph, out _);
            var ours = TopologyBuilder.FromOurs(TrafficLaneGraphBuilder.Build(roads, settings),
                out _, out var degreeMismatches, out _);
            return "DEMO " + name + " | old: " + old.Short() + " | ours: " + ours.Short() +
                   " | diff: " + Topology.Differences(old, ours) +
                   (degreeMismatches > 0 ? " | degreeFieldMismatch=" + degreeMismatches : string.Empty);
        }

        private static GameplayRoadGraph CreateGraph() => new();

        private static RoadPolyline NewRoad(int id, RoadClass roadClass, float width, params Vector2[] points)
        {
            return new RoadPolyline
            {
                id = id,
                roadClass = roadClass,
                widthMeters = width,
                pointsXZ = new List<Vector2>(points)
            };
        }

        private static void WriteCasesCsv(string path, List<CaseResult> results)
        {
            var sb = new StringBuilder(results.Count * 160);
            sb.AppendLine("id,family,seed,fair,agree,oldNodes,oursNodes,oldDegrees,oursDegrees," +
                          "oldComponents,oursComponents,oldDeadEnds,oursDeadEnds,oldJunctions,oursJunctions," +
                          "causes,filterDropped,dedupeDropped,laneDropped,straddlePairs,radiusPairs,modelOk");
            foreach (var r in results)
            {
                sb.Append(r.Case.Id).Append(',')
                    .Append(r.Case.Family).Append(',')
                    .Append(r.Case.Seed).Append(',')
                    .Append(r.Case.Fair ? 1 : 0).Append(',')
                    .Append(r.Agree ? 1 : 0).Append(',')
                    .Append(r.Old.NodeCount).Append(',')
                    .Append(r.Ours.NodeCount).Append(',')
                    .Append('"').Append(r.Old.DegreeKey()).Append('"').Append(',')
                    .Append('"').Append(r.Ours.DegreeKey()).Append('"').Append(',')
                    .Append(r.Old.ComponentCount).Append(',')
                    .Append(r.Ours.ComponentCount).Append(',')
                    .Append(r.Old.DeadEnds).Append(',')
                    .Append(r.Ours.DeadEnds).Append(',')
                    .Append(r.Old.Junctions).Append(',')
                    .Append(r.Ours.Junctions).Append(',')
                    .Append(r.CauseKey).Append(',')
                    .Append(r.FilterDropped).Append(',')
                    .Append(r.DedupeDropped).Append(',')
                    .Append(r.LaneDropped).Append(',')
                    .Append(r.StraddlePairs).Append(',')
                    .Append(r.RadiusPairs).Append(',')
                    .Append(r.OldModelOk && r.OursModelOk ? 1 : 0)
                    .AppendLine();
            }

            File.WriteAllText(path, sb.ToString());
        }

        private static void WriteDisagreements(string path, List<CaseResult> results)
        {
            var sb = new StringBuilder();
            foreach (var r in results.Where(x => !x.Agree))
            {
                sb.AppendLine(r.Case.Describe());
                sb.AppendLine("  causes=" + r.CauseKey +
                              " filter=" + r.FilterDropped + " dedupe=" + r.DedupeDropped +
                              " laneDropped=" + r.LaneDropped +
                              " straddlePairs=" + r.StraddlePairs + " radiusPairs=" + r.RadiusPairs);
                sb.AppendLine("  old : " + r.Old.Short());
                sb.AppendLine("  ours: " + r.Ours.Short());
                sb.AppendLine("  diff: " + Topology.Differences(r.Old, r.Ours));
            }

            File.WriteAllText(path, sb.ToString());
        }

        public static string DescribeRoads(IReadOnlyList<RoadPolyline> roads)
        {
            if (roads == null) return "roads=null";
            var sb = new StringBuilder();
            sb.Append("roads=").Append(roads.Count).Append(' ');
            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (road == null)
                {
                    sb.Append("[null] ");
                    continue;
                }

                sb.Append('[').Append(i).Append(':').Append(road.roadClass)
                    .Append(" w=").Append(X(road.widthMeters)).Append(' ');
                if (road.pointsXZ == null)
                {
                    sb.Append("points=null] ");
                    continue;
                }

                for (var p = 0; p < road.pointsXZ.Count; p++)
                {
                    if (p > 0) sb.Append("->");
                    sb.Append('(').Append(X(road.pointsXZ[p].x)).Append(',')
                        .Append(X(road.pointsXZ[p].y)).Append(')');
                }

                sb.Append("] ");
            }

            return sb.ToString().TrimEnd();
        }

        private static string Histogram(IEnumerable<string> keys)
        {
            var counts = new Dictionary<string, int>();
            foreach (var key in keys)
            {
                counts.TryGetValue(key, out var n);
                counts[key] = n + 1;
            }

            if (counts.Count == 0) return "{}";
            return "{" + string.Join(", ", counts.OrderByDescending(k => k.Value).ThenBy(k => k.Key)
                .Select(k => k.Key + "=" + k.Value)) + "}";
        }

        private static string Pct(int part, int whole) =>
            whole == 0 ? "n/a" : (100.0 * part / whole).ToString("0.0", CultureInfo.InvariantCulture) + "%";

        private static string X(float value) => value.ToString("0.####", CultureInfo.InvariantCulture);

        private static string X(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

        private static string FindProjectDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Crosscheck.csproj"))) dir = dir.Parent;
            return dir?.FullName ?? Directory.GetCurrentDirectory();
        }
    }
}
