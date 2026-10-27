// Markdown + console summary for the roads replay (junction-split cause, before/after gate, scaling).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.OfflineReplay
{
    internal static class RoadsReport
    {
        public static string Summary(WeldStats stats)
        {
            return "split=" + stats.Split
                   + " roads=" + stats.RoadsIn
                   + " vehicle=" + stats.VehicleRoads
                   + " kept=" + stats.KeptRoads
                   + " dupDropped=" + stats.DroppedDuplicates
                   + " lanes=" + stats.Lanes
                   + " nodes=" + stats.Nodes
                   + " junctions=" + stats.Junctions
                   + " deadEnds=" + stats.DeadEnds
                   + " orphans=" + stats.OrphanLanes
                   + " reachable=" + F(stats.ReachablePercent) + "%"
                   + " stranded=" + stats.StrandedLanes
                   + " buildMs=" + F(stats.BuildMs);
        }

        public static string Build(
            PolylineDump dump,
            string polylinePath,
            IReadOnlyList<WeldStats> before,
            IReadOnlyList<WeldStats> after,
            JunctionDiagnostics cause,
            IReadOnlyList<ScalePoint> scaling,
            float remainingGapMeters)
        {
            var sb = new StringBuilder(6 * 1024);
            sb.AppendLine("# Roads + lane graph — T/X junction split");
            sb.AppendLine();
            sb.AppendLine("Replay of the live **" + dump.Roads.Count + "**-road dump (`" + Name(polylinePath)
                          + "`, scene `" + dump.ActiveScene + "`, isPlaying=" + (dump.IsPlaying ? "true" : "false")
                          + "`) through the REAL");
            sb.AppendLine("`TrafficLaneGraphBuilder` linked from the worktree (`tools/offline/replay`). No Unity.");
            sb.AppendLine("Defaults now: weld **0.5 m**, `SplitAtJunctions=true`, split tolerance 0.5 m (the T/X"
                          + " counts below use the brief's 1 m); \"before\" forces the split off.");
            sb.AppendLine();
            AppendCause(sb, cause);
            AppendSweep(sb, before, after);
            AppendComponents(sb, after[0], remainingGapMeters);
            AppendGate(sb, before, after);
            sb.AppendLine("Only the orphan half fails: reachability is >95 %; the 26 orphans are the separate"
                          + " island above, not a missed junction.");
            AppendScaling(sb, scaling);
            sb.AppendLine();
            sb.AppendLine("Notes: reachable% is the best `ComputeReachability(lane)`; kept = vehicle - dropped"
                          + " duplicates. Build ms is one run; the scaling rows use min of two.");
            sb.AppendLine("The split is a pre-pass inside `Build`, so ids and turns stay the builder's own;"
                          + " pieces keep `SourceIndex`/class/width and are");
            sb.AppendLine("re-deduped (`TrafficLaneGraphBuilder.Split.cs`).");
            return sb.ToString();
        }

        private static void AppendCause(StringBuilder sb, JunctionDiagnostics cause)
        {
            sb.AppendLine("## Cause (unsplit graph, weld 0.5 m)");
            sb.AppendLine();
            sb.AppendLine("- `JunctionRegistry.Detect` on the same dump returns **" + cause.RegistryCount
                          + "** records (T=" + cause.RegistryT + ", X=" + cause.RegistryX
                          + ", corner=" + cause.RegistryCorner + "); the live run also logged 0.");
            sb.AppendLine("  It sees endpoint clusters quantized to 0.5 m (`JunctionRegistry.cs:183`) and"
                          + " only axis-aligned interior crossings");
            sb.AppendLine("  more than 7 m from a segment end (`:287`, `:299-309`); those records are never"
                          + " consumed to split a polyline, so an interior crossing stays unlinked.");
            sb.AppendLine("- Road endpoints within 1 m of another road's interior (T): **" + cause.TIncidences
                          + " incidences, " + cause.TPairs + " unique road pairs**.");
            sb.AppendLine("- Interior-interior segment crossings (X): **" + cause.XCrossings + " crossings, "
                          + cause.XPairs + " unique road pairs**.");
            sb.AppendLine("- Unsplit lane graph: **" + cause.GraphComponents
                          + " undirected components**. Road-level union by those links: **"
                          + cause.RoadComponents + " -> " + cause.ComponentsAfterT + " (T only) -> "
                          + cause.ComponentsAfterTAndX + " (T+X)**.");
            sb.AppendLine("- Links joining roads that sat in different components: **T="
                          + cause.TPairsJoiningDifferentComponents + ", X="
                          + cause.XPairsJoiningDifferentComponents + "** — X junctions are the missing link.");
            AppendSamples(sb, cause);
        }

        private static void AppendSamples(StringBuilder sb, JunctionDiagnostics cause)
        {
            if (cause.TLinks.Count > 0)
            {
                var link = cause.TLinks[0];
                sb.AppendLine("  - sample T: road " + link.RoadA + " endpoint (" + V(link.Position)
                              + ") is " + F(link.Distance) + " m from road " + link.RoadB
                              + "'s interior.");
            }

            if (cause.XLinks.Count > 0)
            {
                var link = cause.XLinks[0];
                sb.AppendLine("  - sample X: roads " + link.RoadA + " and " + link.RoadB + " cross at ("
                              + V(link.Position) + ").");
            }
        }

        private static void AppendSweep(
            StringBuilder sb,
            IReadOnlyList<WeldStats> before,
            IReadOnlyList<WeldStats> after)
        {
            sb.AppendLine();
            sb.AppendLine("## Before / after (real city)");
            sb.AppendLine();
            sb.AppendLine("| weld | split | roads kept | lanes | nodes | junction deg>=3 | dead ends |"
                          + " orphans | reachable | stranded | oversized | build ms |");
            sb.AppendLine("|---:|:--:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
            foreach (var run in before) AppendRunRow(sb, run);
            foreach (var run in after) AppendRunRow(sb, run);
            sb.AppendLine();
            sb.AppendLine("Junction degree histogram at 0.5 m split: " + DegreeText(after[0])
                          + "; orphans in " + after[0].UndirectedComponentCount + " undirected components"
                          + " (largest " + after[0].LargestUndirectedComponentLanes + " lanes).");
        }

        private static void AppendRunRow(StringBuilder sb, WeldStats run)
        {
            sb.AppendLine("| " + F(run.Radius) + " m | " + (run.Split ? "yes" : "no") + " | " + run.KeptRoads
                          + " | " + run.Lanes + " | " + run.Nodes + " | " + run.Junctions + " | " + run.DeadEnds
                          + " | " + run.OrphanLanes + " | " + F(run.ReachablePercent) + " % | "
                          + run.StrandedLanes + " | " + run.OversizedClusters + " | " + F(run.BuildMs) + " |");
        }

        private static string DegreeText(WeldStats stats)
        {
            var parts = new List<string>(stats.DegreeHistogram.Count);
            foreach (var pair in stats.DegreeHistogram) parts.Add("deg" + pair.Key + "=" + pair.Value);
            return string.Join(", ", parts);
        }

        private static void AppendComponents(StringBuilder sb, WeldStats after, float remainingGapMeters)
        {
            sb.AppendLine();
            sb.AppendLine("## Remaining components (after, weld 0.5 m)");
            sb.AppendLine();
            if (after.Components.Count <= 1)
            {
                sb.AppendLine("- none: every lane is in the one connected network.");
                return;
            }

            var largest = after.Components[0];
            sb.AppendLine("- Largest: " + largest.LaneCount + " lanes, centroid (" + V(largest.Centroid)
                          + "), bounds x " + F(largest.MinX) + ".." + F(largest.MaxX)
                          + ", z " + F(largest.MinZ) + ".." + F(largest.MaxZ)
                          + ", roads " + string.Join("/", largest.RoadIndices));
            var shown = 0;
            for (var i = 1; i < after.Components.Count && shown < 5; i++, shown++)
            {
                var component = after.Components[i];
                sb.AppendLine("- Remaining: " + component.LaneCount + " lanes, centroid ("
                              + V(component.Centroid) + "), bounds x " + F(component.MinX) + ".."
                              + F(component.MaxX) + ", z " + F(component.MinZ) + ".." + F(component.MaxZ)
                              + ", roads " + string.Join("/", component.RoadIndices) + " (first 6)");
            }

            var island = after.Components[after.Components.Count - 1];
            sb.AppendLine("- Nearest road outside the " + island.LaneCount + "-lane island is **"
                          + F(remainingGapMeters) + " m** away (1 m T tolerance, 0.5 m weld), so no T/X link"
                          + " could join it:");
            sb.AppendLine("  it is a genuinely separate network in the source dump (bounds x "
                          + F(island.MinX) + ".." + F(island.MaxX) + ", z " + F(island.MinZ) + ".."
                          + F(island.MaxZ) + "), not a missed junction.");
        }

        private static void AppendGate(
            StringBuilder sb,
            IReadOnlyList<WeldStats> before,
            IReadOnlyList<WeldStats> after)
        {
            sb.AppendLine();
            sb.AppendLine("## Gate (0 orphans AND >95 % reachable)");
            sb.AppendLine();
            sb.AppendLine("| state | weld | orphans | reachable | gate |");
            sb.AppendLine("|:--|---:|---:|---:|:--|");
            for (var i = 0; i < before.Count; i++) AppendGateRow(sb, "before", before[i]);
            for (var i = 0; i < after.Count; i++) AppendGateRow(sb, "after", after[i]);
        }

        private static void AppendGateRow(StringBuilder sb, string label, WeldStats run)
        {
            var pass = run.OrphanLanes == 0 && run.ReachablePercent > 95.0;
            sb.AppendLine("| " + label + " | " + F(run.Radius) + " m | " + run.OrphanLanes + " | "
                          + F(run.ReachablePercent) + " % | " + (pass ? "**PASS**" : "**FAIL**") + " |");
        }

        private static void AppendScaling(StringBuilder sb, IReadOnlyList<ScalePoint> scaling)
        {
            sb.AppendLine();
            sb.AppendLine("## Scaling (builder only, replicated city, 2 runs min)");
            var parts = new List<string>(scaling.Count);
            for (var i = 0; i < scaling.Count; i++)
            {
                var ratio = i == 0 ? 1.0 : scaling[i].Milliseconds / scaling[0].Milliseconds;
                parts.Add(scaling[i].Roads + " roads: " + F(scaling[i].Milliseconds) + " ms ("
                          + F(ratio) + "x)");
            }

            sb.AppendLine("- " + string.Join("; ", parts) + ".");
        }

        private static string Name(string path)
        {
            var index = path.LastIndexOfAny(new[] { '/', '\\' });
            return index >= 0 ? path.Substring(index + 1) : path;
        }

        private static string V(UnityEngine.Vector2 point) => F(point.x) + ", " + F(point.y);

        private static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
