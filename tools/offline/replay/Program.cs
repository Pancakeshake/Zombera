// Offline replay of the GrandPlan roads gate: loads the live polyline dump, runs the REAL
// TrafficLaneGraphBuilder, and writes artifacts/.../roads-after.md + roads-after.svg.
//
// dotnet run --project tools/offline/replay -p:ZomberaProjectRoot=A:\Zombera-grandplan -- \
//   --polylines <json> --out <dir> [--id roads-after]

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.OfflineReplay
{
    internal static class Program
    {
        private const string DefaultPolylines = @"A:\Zombera\artifacts\grandplan-live\polylines.json";
        private const string DefaultOutDir = @"A:\Zombera\artifacts\agent-bridge\grandplan\live";

        private static readonly float[] SweepRadii = { 0.5f, 0.75f, 1.0f, 1.5f };
        private static readonly int[] ScaleFactors = { 1, 2, 4 };

        public static int Main(string[] args)
        {
            var polylinePath = ArgValue(args, "--polylines") ?? DefaultPolylines;
            var outDir = ArgValue(args, "--out") ?? DefaultOutDir;
            var id = ArgValue(args, "--id") ?? "roads-after";
            if (!File.Exists(polylinePath))
            {
                Console.Error.WriteLine("missing polylines: " + polylinePath);
                return 2;
            }

            var dump = PolylineDump.Load(polylinePath);
            if (dump.Roads.Count == 0)
            {
                Console.Error.WriteLine("polylines.json contains no roads (edit-mode cache was empty?)");
                return 3;
            }

            Directory.CreateDirectory(outDir);
            var before = new List<WeldStats>();
            var after = new List<WeldStats>();
            foreach (var radius in SweepRadii)
            {
                before.Add(GraphStats.Measure(dump.Roads, radius, splitAtJunctions: false));
                after.Add(GraphStats.Measure(dump.Roads, radius, splitAtJunctions: true));
            }

            var unsplitBaseline = before[0];
            var splitBaseline = after[0];
            var cause = JunctionDiagnostics.Analyze(dump.Roads, unsplitBaseline.Graph);
            var remainingGap = JunctionDiagnostics.SmallestComponentGap(dump.Roads, splitBaseline.Graph);
            var scaling = MeasureScaling(dump.Roads);

            File.WriteAllText(Path.Combine(outDir, id + ".md"),
                RoadsReport.Build(dump, polylinePath, before, after, cause, scaling, remainingGap));
            SvgDump.Write(
                Path.Combine(outDir, id + ".svg"),
                dump.Roads,
                splitBaseline,
                "GrandPlan roads replay (weld " + F(splitBaseline.Radius) + " m, split=" + splitBaseline.Split + ")");

            Console.WriteLine("before: " + RoadsReport.Summary(unsplitBaseline));
            Console.WriteLine("after:  " + RoadsReport.Summary(splitBaseline));
            Console.WriteLine("cause: T pairs=" + cause.TPairs + " X pairs=" + cause.XPairs
                              + " components " + cause.GraphComponents + " -> " + cause.ComponentsAfterTAndX
                              + " (T only " + cause.ComponentsAfterT + ")"
                              + " registry=" + cause.RegistryCount);
            return 0;
        }

        /// <summary>Replicates the city N times far apart so the builder's scaling can be measured.</summary>
        private static List<ScalePoint> MeasureScaling(IReadOnlyList<RoadPolyline> roads)
        {
            var points = new List<ScalePoint>(ScaleFactors.Length);
            foreach (var factor in ScaleFactors)
            {
                var replicated = new List<RoadPolyline>(roads.Count * factor);
                for (var copy = 0; copy < factor; copy++) AddTranslatedCopy(roads, replicated, copy * 40000f);
                var best = double.MaxValue;
                for (var run = 0; run < 2; run++)
                    best = Math.Min(best, GraphStats.BuildMilliseconds(replicated));
                points.Add(new ScalePoint { Roads = replicated.Count, Milliseconds = best });
            }

            return points;
        }

        private static void AddTranslatedCopy(
            IReadOnlyList<RoadPolyline> roads,
            List<RoadPolyline> target,
            float offsetX)
        {
            foreach (var road in roads)
            {
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2) continue;
                var copy = new RoadPolyline
                {
                    id = road.id,
                    roadClass = road.roadClass,
                    widthMeters = road.widthMeters,
                    preserveWorldPath = road.preserveWorldPath,
                    curvedMarkers = road.curvedMarkers
                };
                foreach (var point in road.pointsXZ)
                    copy.pointsXZ.Add(new Vector2(point.x + offsetX, point.y));
                target.Add(copy);
            }
        }

        private static string ArgValue(string[] args, string name)
        {
            for (var i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        private static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    internal sealed class ScalePoint
    {
        public int Roads;
        public double Milliseconds;
    }
}
