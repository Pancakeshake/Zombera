#if UNITY_EDITOR
// WorldProbeCatalog.FenceTraversalAudit.cs
// S2 go/no-go probe for fence traversal. Read-only: it reads the scene hierarchy, collider geometry and the
// NavMesh, and writes only its report through WorldProbeRunner. It never touches a scene, asset or dirty flag.
//
// BUDGET: the registry declares a piece budget; the collector stops at it, and planning is capped per cell
// (2,000 pieces) so the O(n^2) planner can never run unbounded inside a call.
//
// WHY NOT Collider.bounds: far-state pieces have their collider DISABLED and that property is empty for them.
// Every piece goes through FencePieceInputReader, which reads BoxCollider or mesh bounds instead.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Interiors;
using Zombera.Traversal;
using Zombera.World;
namespace Zombera.Editor
{
    /// <summary>Registered, budget-bounded world probes.</summary>
    public static partial class WorldProbeCatalog
    {
        public const string FenceTraversalAuditProbe = "fence-traversal-audit";
        private const int DefaultFenceTraversalAuditBudget = 60000;
        private const int MaxPlanPieces = 2000;
        private const int MaxEndpointRuns = 500;
        private const float LinkEstimateRadius = 40f;
        private sealed class FenceAuditData
        {
            public readonly List<Transform> Containers = new();
            public readonly List<Collider> Pieces = new();
            public readonly List<FencePieceInput> Inputs = new();
            public readonly List<List<FencePieceInput>> Groups = new();
            public readonly SortedDictionary<FencePieceKind, int> Kinds = new();
            public readonly SortedDictionary<string, int> ColliderTypes = new();
            public readonly Dictionary<string, int> UnknownNames = new(StringComparer.Ordinal);
            public List<FenceRun> Runs = new();
        }
        private static EditorJobResult RunFenceTraversalAudit(int sampleBudget)
        {
            var budget = Mathf.Max(1000, sampleBudget);
            var tuning = new TraversalTuning();
            var report = new StringBuilder();
            var data = new FenceAuditData();
            if (!CollectFenceAuditData(data, budget))
            {
                return EditorJobResult.Failure(
                    "no CityNamedAreas/Fences containers found - run this in a built world scene", report.ToString());
            }
            report.AppendLine("probe=" + FenceTraversalAuditProbe
                              + " pieceBudget=" + budget
                              + " piecesRead=" + data.Pieces.Count
                              + " hardStop=" + (data.Pieces.Count >= budget));
            AppendFenceKindCensus(report, data);
            AppendFenceGroupCensus(report, data);
            AppendFenceGeometryCensus(report, data);
            AppendFenceRunCensus(report, data, tuning);
            AppendFenceEndpointCensus(report, data, tuning);
            return EditorJobResult.Success(report.ToString());
        }
        // ---------------------------------------------------------------- collection
        private static bool CollectFenceAuditData(FenceAuditData data, int budget)
        {
            var areas = GameObject.Find("CityNamedAreas");
            if (areas == null)
            {
                return false;
            }
            var transforms = areas.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < transforms.Length; i++)
            {
                var candidate = transforms[i];
                if (candidate == null || !string.Equals(candidate.name, "Fences", StringComparison.Ordinal))
                {
                    continue;
                }
                data.Containers.Add(candidate);
                if (data.Pieces.Count >= budget)
                {
                    continue;
                }
                CollectGroup(data, candidate, budget);
            }
            return data.Containers.Count > 0;
        }
        private static void CollectGroup(FenceAuditData data, Transform container, int budget)
        {
            var proxy = container.Find("FenceProxy");
            var colliders = container.GetComponentsInChildren<Collider>(true);
            var group = new List<FencePieceInput>(colliders.Length);
            for (var i = 0; i < colliders.Length && data.Pieces.Count < budget; i++)
            {
                var collider = colliders[i];
                if (collider == null || (proxy != null && collider.transform.IsChildOf(proxy)))
                {
                    continue;
                }
                var input = FencePieceInputReader.Read(collider);
                data.Pieces.Add(collider);
                data.Inputs.Add(input);
                group.Add(input);
                data.Kinds[input.Kind] = data.Kinds.TryGetValue(input.Kind, out var kindCount)
                    ? kindCount + 1
                    : 1;
                var typeName = collider.GetType().Name;
                data.ColliderTypes[typeName] = data.ColliderTypes.TryGetValue(typeName, out var typeCount)
                    ? typeCount + 1
                    : 1;
                if (input.Kind == FencePieceKind.Unknown)
                {
                    var name = collider.transform.name;
                    data.UnknownNames[name] = data.UnknownNames.TryGetValue(name, out var nameCount)
                        ? nameCount + 1
                        : 1;
                }
            }
            if (group.Count > 0)
            {
                data.Groups.Add(group);
            }
        }
        // ---------------------------------------------------------------- pieces and groups
        private static void AppendFenceKindCensus(StringBuilder report, FenceAuditData data)
        {
            report.AppendLine();
            report.AppendLine("[pieces]");
            report.AppendLine("  totalFencePieces=" + data.Pieces.Count);
            foreach (var pair in data.Kinds)
            {
                report.AppendLine("  kind." + pair.Key + "=" + pair.Value);
            }
            report.AppendLine("  unknownNames top 20:");
            var names = new List<KeyValuePair<string, int>>(data.UnknownNames);
            names.Sort((a, b) => b.Value.CompareTo(a.Value));
            for (var i = 0; i < names.Count && i < 20; i++)
            {
                report.AppendLine("    x" + names[i].Value + "  " + names[i].Key);
            }
            if (names.Count == 0)
            {
                report.AppendLine("    (none)");
            }
        }
        private static void AppendFenceGroupCensus(StringBuilder report, FenceAuditData data)
        {
            var sizes = new List<int>(data.Groups.Count);
            for (var i = 0; i < data.Groups.Count; i++)
            {
                sizes.Add(data.Groups[i].Count);
            }
            report.AppendLine();
            report.AppendLine("[groups]");
            report.AppendLine("  groups=" + sizes.Count
                              + " piecesPerGroup min=" + Minimum(sizes)
                              + " median=" + MedianInt(sizes)
                              + " max=" + Maximum(sizes));
        }
        // ---------------------------------------------------------------- geometry
        private static void AppendFenceGeometryCensus(StringBuilder report, FenceAuditData data)
        {
            var heights = new List<float>(data.Inputs.Count);
            var lengths = new List<float>(data.Inputs.Count);
            var vertical = 0;
            for (var i = 0; i < data.Inputs.Count; i++)
            {
                var piece = data.Inputs[i];
                heights.Add(piece.Height);
                lengths.Add(piece.Length);
                if (piece.Height > piece.Length)
                {
                    vertical++;
                }
            }
            report.AppendLine();
            report.AppendLine("[colliders and geometry]");
            report.AppendLine("  colliderTypes: " + DescribeCounts(data.ColliderTypes));
            report.AppendLine("  longAxisVertical(height>length)=" + vertical + " of " + data.Inputs.Count);
            AppendHistogram(report, "height", heights, 0.25f);
            AppendHistogram(report, "length", lengths, 0.5f);
        }
        // ---------------------------------------------------------------- runs
        private static void AppendFenceRunCensus(StringBuilder report, FenceAuditData data, TraversalTuning tuning)
        {
            var output = new List<FenceRun>();
            var scratch = new List<int>();
            var runs = new List<FenceRun>();
            var cellPieces = new List<FencePieceInput>();
            var cells = new Dictionary<long, List<int>>();
            var pool = new Stack<List<int>>();
            var total = Stopwatch.StartNew();
            FenceCellPartition.Fill(data.Inputs, cells, pool);
            var worstCellCount = 0;
            var worstCellMs = 0d;
            var truncatedCells = 0;
            foreach (var bucket in cells.Values)
            {
                if (bucket.Count > worstCellCount)
                {
                    worstCellCount = bucket.Count;
                }
                var take = Mathf.Min(bucket.Count, MaxPlanPieces);
                if (take < bucket.Count)
                {
                    truncatedCells++;
                }
                cellPieces.Clear();
                for (var i = 0; i < take; i++)
                {
                    cellPieces.Add(data.Inputs[bucket[i]]);
                }
                var cellWatch = Stopwatch.StartNew();
                FenceRunPlanner.Plan(cellPieces, output, scratch, tuning);
                cellWatch.Stop();
                if (cellWatch.Elapsed.TotalMilliseconds > worstCellMs)
                {
                    worstCellMs = cellWatch.Elapsed.TotalMilliseconds;
                }
                runs.AddRange(output);
            }
            total.Stop();
            report.AppendLine();
            report.AppendLine("[runs via FenceCellPartition, 32 m cells]");
            report.AppendLine("  cells=" + cells.Count + " truncatedCells=" + truncatedCells
                              + " worstSingleCellPieces=" + worstCellCount);
            report.AppendLine("  totalRuns=" + runs.Count);
            report.AppendLine("  timing totalMs=" + total.Elapsed.TotalMilliseconds.ToString("F2")
                              + " worstCellMs=" + worstCellMs.ToString("F2"));
            AppendRunShape(report, runs);
            AppendLargestGroupPlan(report, data, tuning);
            data.Runs = runs;
        }
        private static void AppendRunShape(StringBuilder report, List<FenceRun> runs)
        {
            var counts = new List<int>(runs.Count);
            var widths = new List<float>(runs.Count);
            for (var i = 0; i < runs.Count; i++)
            {
                counts.Add(runs[i].PieceCount);
                widths.Add(Vector3.Distance(runs[i].Start, runs[i].End));
            }
            report.AppendLine("  piecesPerRun min=" + Minimum(counts)
                              + " median=" + MedianInt(counts)
                              + " max=" + Maximum(counts));
            AppendHistogram(report, "runWidth", widths, 0.5f);
        }
        private static void AppendLargestGroupPlan(StringBuilder report, FenceAuditData data, TraversalTuning tuning)
        {
            List<FencePieceInput> largest = null;
            for (var i = 0; i < data.Groups.Count; i++)
            {
                if (largest == null || data.Groups[i].Count > largest.Count)
                {
                    largest = data.Groups[i];
                }
            }
            if (largest == null)
            {
                report.AppendLine("  largestGroupUnpartitioned=none");
                return;
            }
            var take = Mathf.Min(largest.Count, MaxPlanPieces);
            var subset = new List<FencePieceInput>(take);
            for (var i = 0; i < take; i++)
            {
                subset.Add(largest[i]);
            }
            var output = new List<FenceRun>();
            var scratch = new List<int>();
            var watch = Stopwatch.StartNew();
            FenceRunPlanner.Plan(subset, output, scratch, tuning);
            watch.Stop();
            report.AppendLine("  largestGroupUnpartitioned pieces=" + take
                              + " groupPieces=" + largest.Count
                              + " ms=" + watch.Elapsed.TotalMilliseconds.ToString("F2")
                              + " runs=" + output.Count);
        }
        // ---------------------------------------------------------------- endpoints
        private static void AppendFenceEndpointCensus(
            StringBuilder report,
            FenceAuditData data,
            TraversalTuning tuning)
        {
            report.AppendLine();
            report.AppendLine("[endpoints]");
            var triangulation = NavMesh.CalculateTriangulation();
            var triangles = triangulation.indices != null ? triangulation.indices.Length / 3 : 0;
            if (triangles == 0)
            {
                report.AppendLine("navmesh=none");
                return;
            }
            var centre = ResolveAuditCentre(data, out var centreSource);
            report.AppendLine("  centre=" + FenceAuditV3(centre) + " source=" + centreSource
                              + " navMeshTriangles=" + triangles);
            var nearest = NearestRuns(data.Runs, centre, MaxEndpointRuns);
            var accepted = 0;
            var noSample = 0;
            var snapTooFar = 0;
            var wrongSide = 0;
            var heightDifference = 0;
            var radius = tuning.MaxSnapDistance * 2f;
            for (var i = 0; i < nearest.Count; i++)
            {
                var run = nearest[i];
                TraversalEndpoints.ForRun(run, 0.5f, tuning.EndpointReach, out var a, out var b);
                if (!NavMesh.SamplePosition(a, out var hitA, radius, NavMesh.AllAreas)
                    || !NavMesh.SamplePosition(b, out var hitB, radius, NavMesh.AllAreas))
                {
                    noSample++;
                    continue;
                }
                if (SnapTooFar(a, hitA.position, tuning) || SnapTooFar(b, hitB.position, tuning))
                {
                    snapTooFar++;
                    continue;
                }
                var wall = (run.Start + run.End) * 0.5f;
                if (!TraversalEndpoints.AcceptSample(a, hitA.position, wall, run.Normal, 1f, tuning)
                    || !TraversalEndpoints.AcceptSample(b, hitB.position, wall, run.Normal, -1f, tuning))
                {
                    wrongSide++;
                    continue;
                }
                if (!TraversalEndpoints.AcceptPair(hitA.position, hitB.position, tuning))
                {
                    heightDifference++;
                    continue;
                }
                accepted++;
            }
            var sampled = nearest.Count;
            report.AppendLine("  runsTested=" + sampled + " accepted=" + accepted
                              + (sampled > 0 ? " (" + (100f * accepted / sampled).ToString("F1") + "%)" : string.Empty));
            report.AppendLine("  rejected noSample=" + noSample + " snapTooFar=" + snapTooFar
                              + " wrongSide=" + wrongSide + " heightDifference=" + heightDifference);
            report.AppendLine("  linksWithin" + LinkEstimateRadius.ToString("F0") + "m="
                              + CountLinksWithin(data.Runs, centre, LinkEstimateRadius));
        }
        private static Vector3 ResolveAuditCentre(FenceAuditData data, out string source)
        {
            var count = HouseRegistry.HouseCount;
            for (var id = 1; id <= count + 8 && id <= 512; id++)
            {
                if (HouseRegistry.TryGetHouse(id, out var house) && house.IsValid)
                {
                    source = "HouseRegistry(id=" + id + ")";
                    return house.WorldBounds.center;
                }
            }
            source = "firstFenceGroup";
            return data.Containers.Count > 0 ? data.Containers[0].position : Vector3.zero;
        }
        private static List<FenceRun> NearestRuns(List<FenceRun> runs, Vector3 centre, int max)
        {
            var ordered = new List<FenceRun>(runs);
            ordered.Sort((a, b) => PlanarDistance(a, centre).CompareTo(PlanarDistance(b, centre)));
            if (ordered.Count > max)
            {
                ordered.RemoveRange(max, ordered.Count - max);
            }
            return ordered;
        }
        private static int CountLinksWithin(List<FenceRun> runs, Vector3 centre, float radius)
        {
            var count = 0;
            for (var i = 0; i < runs.Count; i++)
            {
                if (PlanarDistance(runs[i], centre) <= radius)
                {
                    count++;
                }
            }
            return count;
        }
        private static float PlanarDistance(FenceRun run, Vector3 centre)
        {
            var midpoint = (run.Start + run.End) * 0.5f;
            var dx = midpoint.x - centre.x;
            var dz = midpoint.z - centre.z;
            return Mathf.Sqrt((dx * dx) + (dz * dz));
        }
        private static bool SnapTooFar(Vector3 requested, Vector3 sampled, TraversalTuning tuning)
        {
            var dx = sampled.x - requested.x;
            var dz = sampled.z - requested.z;
            return (dx * dx) + (dz * dz) > tuning.MaxSnapDistance * tuning.MaxSnapDistance;
        }
        // ---------------------------------------------------------------- helpers
        private static void AppendHistogram(StringBuilder report, string label, List<float> values, float step)
        {
            var counts = new SortedDictionary<int, int>();
            for (var i = 0; i < values.Count; i++)
            {
                var bucket = Mathf.Max(0, Mathf.FloorToInt(values[i] / step));
                counts[bucket] = counts.TryGetValue(bucket, out var seen) ? seen + 1 : 1;
            }
            var line = new StringBuilder();
            foreach (var pair in counts)
            {
                if (line.Length > 0)
                {
                    line.Append(", ");
                }
                var from = pair.Key * step;
                line.Append(from.ToString("F2")).Append('-').Append((from + step).ToString("F2"))
                    .Append('=').Append(pair.Value);
            }
            report.AppendLine("  " + label + " histogram(" + step.ToString("F2") + "m): "
                              + (line.Length > 0 ? line.ToString() : "(none)"));
        }
        private static string DescribeCounts(SortedDictionary<string, int> counts)
        {
            if (counts.Count == 0)
            {
                return "(none)";
            }
            var builder = new StringBuilder();
            foreach (var pair in counts)
            {
                if (builder.Length > 0)
                {
                    builder.Append(", ");
                }
                builder.Append(pair.Key).Append('=').Append(pair.Value);
            }
            return builder.ToString();
        }
        private static int Minimum(List<int> values)
        {
            if (values.Count == 0) return 0;
            var min = int.MaxValue;
            for (var i = 0; i < values.Count; i++) min = Mathf.Min(min, values[i]);
            return min;
        }
        private static int Maximum(List<int> values)
        {
            if (values.Count == 0) return 0;
            var max = int.MinValue;
            for (var i = 0; i < values.Count; i++) max = Mathf.Max(max, values[i]);
            return max;
        }
        private static int MedianInt(List<int> values)
        {
            if (values.Count == 0) return 0;
            var copy = new List<int>(values);
            copy.Sort();
            return copy[copy.Count / 2];
        }
        private static string FenceAuditV3(Vector3 value) =>
            "(" + value.x.ToString("F2") + "," + value.y.ToString("F2") + "," + value.z.ToString("F2") + ")";
    }
}
#endif
