using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>P-7: a merge across a valley must not cost the spans that pass alone (design review C8).</summary>
    public static partial class MountainTunnelScanner
    {
        private static void AddRoadBores(
            RoadNetworkRuntime roads,
            RoadPolyline road,
            LandformField landforms,
            IReadOnlyList<MountainTunnel> tunnels,
            List<MountainTunnel> result)
        {
            var points = ResampleHighway(road.pointsXZ, landforms.CellSize);
            var station = Stations(points);
            var ground = new float[points.Count];
            for (var i = 0; i < points.Count; i++)
                ground[i] = LandformFieldSampling.SampleBilinear(landforms, points[i].x, points[i].y);

            var spans = new List<int[]>(4);
            for (var i = 0; i < tunnels.Count; i++)
            {
                if (tunnels[i].RoadId != road.id)
                    continue;
                var a = NearestIndex(points, tunnels[i].EntryXZ);
                var b = NearestIndex(points, tunnels[i].ExitXZ);
                spans.Add(new[] { Mathf.Min(a, b), Mathf.Max(a, b) });
            }

            if (spans.Count == 0)
                return;
            AffectedRoads.Add(road.id);
            spans.Sort((x, y) => x[0].CompareTo(y[0]));
            var group = new List<int[]>(4) { spans[0] };
            var start = spans[0][0];
            var end = spans[0][1];
            for (var i = 1; i <= spans.Count; i++)
            {
                if (i < spans.Count && station[spans[i][0]] - station[end] < BoreMergeGapMeters)
                {
                    end = Mathf.Max(end, spans[i][1]);
                    group.Add(spans[i]);
                    continue;
                }

                AddMergedBore(roads, road, landforms, points, ground, start, end, group, result);
                if (i < spans.Count)
                {
                    group.Clear();
                    start = spans[i][0];
                    end = spans[i][1];
                    group.Add(spans[i]);
                }
            }
        }

        private static void AddMergedBore(
            RoadNetworkRuntime roads,
            RoadPolyline road,
            LandformField landforms,
            IReadOnlyList<Vector2> points,
            float[] ground,
            int start,
            int end,
            List<int[]> group,
            List<MountainTunnel> result)
        {
            var reason = BoreDropReason(roads, road, landforms, points, ground, start, end, out var kept);
            if (reason == null)
            {
                result.Add(kept);
                return;
            }

            if (group.Count == 1)
            {
                RecordBoreDrop(road, landforms, points, ground, start, end, reason);
                return;
            }

            var keptCount = 0;
            for (var i = 0; i < group.Count; i++)
            {
                var span = group[i];
                var spanReason = BoreDropReason(
                    roads, road, landforms, points, ground, span[0], span[1], out var spanKept);
                if (spanReason == null)
                {
                    result.Add(spanKept);
                    keptCount++;
                }
                else
                {
                    RecordBoreDrop(road, landforms, points, ground, span[0], span[1], spanReason);
                }
            }

            BoreReport.Add("road=" + road.id + " start=" + start + " end=" + end +
                           " length=" + Vector2.Distance(points[start], points[end]).ToString("F0") +
                           " dropped=" + reason + " split=" + keptCount + "/" + group.Count);
        }

        private static string BoreDropReason(
            RoadNetworkRuntime roads,
            RoadPolyline road,
            LandformField landforms,
            IReadOnlyList<Vector2> points,
            float[] ground,
            int start,
            int end,
            out MountainTunnel kept)
        {
            kept = default;
            var length = Vector2.Distance(points[start], points[end]);
            if (length < BoreMinLengthMeters)
                return "short";

            var tunnel = BoreTunnel(road, points, ground, start, end);
            if (BoreCoverFraction(landforms, tunnel) < BoreRequiredCoverFraction)
                return "cover";
            if (HasBoreConflict(roads, road.id, points[start], points[end], out var conflictRoadId))
                return "junction with=" + conflictRoadId;

            kept = new MountainTunnel(
                tunnel.StableId,
                tunnel.RoadId,
                tunnel.EntryXZ,
                tunnel.ExitXZ,
                tunnel.EntryWorldY,
                tunnel.ExitWorldY,
                tunnel.LengthMeters,
                BorePeakCover(landforms, tunnel),
                tunnel.DaylightMeters);
            return null;
        }

        private static void RecordBoreDrop(
            RoadPolyline road,
            LandformField landforms,
            IReadOnlyList<Vector2> points,
            float[] ground,
            int start,
            int end,
            string reason)
        {
            CutSpans.Add(new[] { points[start], points[end] });
            var line = "road=" + road.id + " start=" + start + " end=" + end +
                       " length=" + Vector2.Distance(points[start], points[end]).ToString("F0");
            if (reason == "cover")
            {
                var tunnel = BoreTunnel(road, points, ground, start, end);
                line += " cover=" + BoreCoverFraction(landforms, tunnel).ToString("F2");
            }

            BoreReport.Add(line + " dropped=" + reason);
        }

        private static MountainTunnel BoreTunnel(
            RoadPolyline road, IReadOnlyList<Vector2> points, float[] ground, int start, int end) =>
            new(
                HashBore(road.id, points[start], points[end]),
                road.id,
                points[start],
                points[end],
                ground[start],
                ground[end],
                Vector2.Distance(points[start], points[end]),
                0f,
                Mathf.Max(2f, 0f));
    }
}
