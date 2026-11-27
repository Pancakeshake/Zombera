using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     A10: a highway that would climb a mountain range over 8% grade gets a bore. The coverage pass only
    ///     bores spans whose natural surface sits above the endpoint-lerp bed, which leaves many ridge faces
    ///     exposed. This pass walks every highway vertex-to-vertex, keeps the over-grade runs whose midpoint is
    ///     mountain rock, and bores each run that is not already covered by a coverage tunnel.
    /// </summary>
    public static partial class MountainTunnelScanner
    {
        /// <summary>Exposed highway grade allowed through a range (rise / run).</summary>
        public const float HighwayGradeLimit = 0.08f;

        private const float GradeMountainCoreMask = 0.15f;
        private const float GradeMountainMinAboveSeaMeters = 60f;
        // shortcut: short over-grade stubs at polyline junctions still get a bore; merge stubs only if
        // junctions ever need one continuous portal pair.
        private const float GradeTunnelMinLengthMeters = 12f;

        /// <summary>Why each over-grade range run was or was not bored (offline diagnostics).</summary>
        public static readonly List<string> GradeReport = new();

        public static void AddGradeTunnels(
            RoadNetworkRuntime roads,
            LandformField landforms,
            RoadNetworkSettings settings,
            IReadOnlyList<CityFlattenPad> pads,
            IReadOnlyList<WaterCrossing> crossings,
            float seaLevelWorldY,
            OrogenPlan orogen,
            List<MountainTunnel> results)
        {
            GradeReport.Clear();
            for (var r = 0; r < roads.Roads.Count; r++)
            {
                var road = roads.Roads[r];
                if (road?.roadClass != RoadClass.Highway || road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;
                AddGradeTunnelsForRoad(
                    road, landforms, settings, pads, crossings, seaLevelWorldY, orogen, results);
            }
        }

        private static void AddGradeTunnelsForRoad(
            RoadPolyline road,
            LandformField landforms,
            RoadNetworkSettings settings,
            IReadOnlyList<CityFlattenPad> pads,
            IReadOnlyList<WaterCrossing> crossings,
            float seaLevelWorldY,
            OrogenPlan orogen,
            List<MountainTunnel> results)
        {
            var points = ResampleHighway(road.pointsXZ, landforms.CellSize);
            var count = points.Count;
            var station = Stations(points);
            var ground = new float[count];
            for (var i = 0; i < count; i++)
                ground[i] = LandformFieldSampling.SampleBilinear(landforms, points[i].x, points[i].y);

            var mountain = new bool[count];
            var overGrade = new bool[count];
            for (var i = 1; i < count; i++)
            {
                var length = station[i] - station[i - 1];
                if (length < 0.5f)
                    continue;
                var mid = (points[i - 1] + points[i]) * 0.5f;
                mountain[i] = IsRangeSegment(
                    points[i - 1], points[i], Mathf.Max(ground[i - 1], ground[i]), mid,
                    pads, crossings, seaLevelWorldY, orogen, settings);
                overGrade[i] = mountain[i] &&
                               Mathf.Abs(ground[i] - ground[i - 1]) / length > HighwayGradeLimit &&
                               !IsAlreadyBored(points, i, road.id, results);
            }

            var cursor = 1;
            while (cursor < count)
            {
                if (!mountain[cursor])
                {
                    cursor++;
                    continue;
                }

                var firstOver = -1;
                var lastOver = -1;
                while (cursor < count && mountain[cursor])
                {
                    if (overGrade[cursor])
                    {
                        if (firstOver < 0)
                            firstOver = cursor;
                        lastOver = cursor;
                    }

                    cursor++;
                }

                if (firstOver < 0)
                    continue;
                TryAddGradeTunnel(
                    road.id, points, firstOver - 1, lastOver, ground, settings, pads, crossings, results);
            }
        }

        private static List<Vector2> ResampleHighway(IReadOnlyList<Vector2> source, float cellSize)
        {
            var points = new List<Vector2>(source.Count * 4);
            var spacing = Mathf.Clamp(Mathf.Max(8f, cellSize), 4f, 24f);
            points.Add(source[0]);
            for (var i = 1; i < source.Count; i++)
            {
                var a = source[i - 1];
                var b = source[i];
                var length = Vector2.Distance(a, b);
                var steps = Mathf.Max(1, Mathf.RoundToInt(length / spacing));
                for (var k = 1; k <= steps; k++)
                    points.Add(Vector2.Lerp(a, b, k / (float)steps));
            }

            return points;
        }

        private static bool IsRangeSegment(
            Vector2 a,
            Vector2 b,
            float groundY,
            Vector2 mid,
            IReadOnlyList<CityFlattenPad> pads,
            IReadOnlyList<WaterCrossing> crossings,
            float seaLevelWorldY,
            OrogenPlan orogen,
            RoadNetworkSettings settings)
        {
            var padExclude = settings.tunnelPadExclusionMeters;
            if (IsNearPadExclusion(pads, a, padExclude) || IsNearPadExclusion(pads, b, padExclude))
                return false;
            if (OverlapsWaterCrossing(a, b, crossings))
                return false;
            return IsMountainRock(mid, groundY, seaLevelWorldY, orogen, settings);
        }

        private static bool IsMountainRock(
            Vector2 point,
            float groundY,
            float seaLevelWorldY,
            OrogenPlan orogen,
            RoadNetworkSettings settings)
        {
            if (orogen != null && orogen.SampleOrogenCoreMask(point.x, point.y) >= GradeMountainCoreMask)
                return true;
            var minAboveSea = Mathf.Max(
                GradeMountainMinAboveSeaMeters, settings.tunnelMinPeakElevationAboveSeaMeters);
            return groundY >= seaLevelWorldY + minAboveSea;
        }

        private static bool IsAlreadyBored(
            IReadOnlyList<Vector2> points, int index, int roadId, IReadOnlyList<MountainTunnel> results)
        {
            for (var i = 0; i < results.Count; i++)
            {
                var tunnel = results[i];
                if (tunnel.RoadId != roadId)
                    continue;
                var entry = NearestIndex(points, tunnel.EntryXZ);
                var exit = NearestIndex(points, tunnel.ExitXZ);
                if (index >= Mathf.Min(entry, exit) && index <= Mathf.Max(entry, exit))
                    return true;
            }

            return false;
        }

        private static void TryAddGradeTunnel(
            int roadId,
            IReadOnlyList<Vector2> points,
            int start,
            int end,
            float[] ground,
            RoadNetworkSettings settings,
            IReadOnlyList<CityFlattenPad> pads,
            IReadOnlyList<WaterCrossing> crossings,
            List<MountainTunnel> results)
        {
            var minLength = GradeTunnelMinLengthMeters;
            var padExclude = settings.tunnelPadExclusionMeters;
            while (start < end && IsNearPadExclusion(pads, points[start], padExclude))
                start++;
            while (end > start && IsNearPadExclusion(pads, points[end], padExclude))
                end--;
            var length = Vector2.Distance(points[start], points[end]);
            var padEntry = IsNearPadExclusion(pads, points[start], padExclude);
            var padExit = IsNearPadExclusion(pads, points[end], padExclude);
            var water = OverlapsWaterCrossing(points[start], points[end], crossings);
            var report = "road=" + roadId + " start=" + start + " end=" + end +
                         " length=" + length.ToString("F0", CultureInfo.InvariantCulture) +
                         " pad=" + (padEntry || padExit) + " water=" + water;

            // A short ridge face still needs a full bore: walk both mouths outward until the bore is long
            // enough, never across a pad apron or a water crossing.
            while (length < minLength)
            {
                var moved = false;
                if (start > 0 && !IsNearPadExclusion(pads, points[start - 1], padExclude))
                {
                    start--;
                    moved = true;
                }

                if (end < points.Count - 1 && !IsNearPadExclusion(pads, points[end + 1], padExclude))
                {
                    end++;
                    moved = true;
                }

                if (!moved)
                    break;
                length = Vector2.Distance(points[start], points[end]);
            }

            if (length < minLength)
            {
                GradeReport.Add(report + " rejected=short");
                return;
            }
            if (padEntry || padExit)
            {
                GradeReport.Add(report + " rejected=pad");
                return;
            }
            if (water)
            {
                GradeReport.Add(report + " rejected=water");
                return;
            }

            var entryY = ground[start];
            var exitY = ground[end];
            var peakCover = 0f;
            for (var i = start; i <= end; i++)
            {
                var t = length > 0.01f ? Vector2.Distance(points[start], points[i]) / length : 0f;
                peakCover = Mathf.Max(peakCover, ground[i] - Mathf.Lerp(entryY, exitY, Mathf.Clamp01(t)));
            }

            var hasher = new StableHash64();
            hasher.Append(0x47524144UL);
            hasher.Append(roadId);
            hasher.Append(points[start].x);
            hasher.Append(points[start].y);
            hasher.Append(points[end].x);
            hasher.Append(points[end].y);
            results.Add(new MountainTunnel(
                hasher.Finalize(),
                roadId,
                points[start],
                points[end],
                entryY,
                exitY,
                length,
                peakCover,
                Mathf.Max(2f, settings.tunnelPortalDaylightMeters)));
            GradeReport.Add(report + " added");
        }

        /// <summary>
        ///     Writes the drawn/mappable tunnel set and the exposed-grade audit for the offline overlay and gate.
        ///     Covered segments are recomputed here from the emitted tunnels, not from the planner's intent.
        /// </summary>
        private static void ExportTunnelAudit(
            RoadNetworkRuntime roads,
            LandformField landforms,
            IReadOnlyList<CityFlattenPad> pads,
            IReadOnlyList<WaterCrossing> crossings,
            OrogenPlan orogen,
            float seaLevelWorldY,
            RoadNetworkSettings settings,
            IReadOnlyList<MountainTunnel> tunnels)
        {
            var samples = new StringBuilder(1 << 16);
            var sampleCount = 0;
            var rangeCount = 0;
            var exposedOverGrade = 0;
            if (roads?.Roads != null && landforms != null)
            {
                for (var r = 0; r < roads.Roads.Count; r++)
                {
                    var road = roads.Roads[r];
                    if (road?.roadClass != RoadClass.Highway || road.pointsXZ == null ||
                        road.pointsXZ.Count < 2)
                        continue;
                    var points = ResampleHighway(road.pointsXZ, landforms.CellSize);
                    for (var i = 1; i < points.Count; i++)
                    {
                        var length = Vector2.Distance(points[i - 1], points[i]);
                        if (length < 0.5f)
                            continue;
                        var groundA = LandformFieldSampling.SampleBilinear(
                            landforms, points[i - 1].x, points[i - 1].y);
                        var groundB = LandformFieldSampling.SampleBilinear(
                            landforms, points[i].x, points[i].y);
                        var mid = (points[i - 1] + points[i]) * 0.5f;
                        var mountain = IsRangeSegment(
                            points[i - 1], points[i], Mathf.Max(groundA, groundB), mid,
                            pads, crossings, seaLevelWorldY, orogen, settings);
                        var grade = Mathf.Abs(groundB - groundA) / length;
                        var covered = IsAlreadyBored(points, i, road.id, tunnels);
                        if (mountain)
                            rangeCount++;
                        if (grade > HighwayGradeLimit && mountain && !covered)
                            exposedOverGrade++;
                        if (samples.Length > 0)
                            samples.Append(',');
                        samples.Append('[')
                            .Append(road.id).Append(',')
                            .Append(F(points[i - 1].x)).Append(',').Append(F(points[i - 1].y)).Append(',')
                            .Append(F(points[i].x)).Append(',').Append(F(points[i].y)).Append(',')
                            .Append(F(grade)).Append(',')
                            .Append(mountain ? '1' : '0').Append(',')
                            .Append(covered ? '1' : '0').Append(']');
                        sampleCount++;
                    }
                }
            }

            var json = new StringBuilder(samples.Length + 1024);
            var boresUnderMinCover = 0;
            var boresUnderMinLength = 0;
            var junctionsInsideBores = 0;
            for (var i = 0; i < tunnels.Count; i++)
            {
                if (BoreCoverFraction(landforms, tunnels[i]) < BoreRequiredCoverFraction)
                    boresUnderMinCover++;
                if (tunnels[i].LengthMeters < BoreMinLengthMeters)
                    boresUnderMinLength++;
                if (HasBoreConflict(
                        roads, tunnels[i].RoadId, tunnels[i].EntryXZ, tunnels[i].ExitXZ, out _))
                    junctionsInsideBores++;
            }

            json.Append("{\"stage\":\"ResolveMountainTunnels\",\"logged\":true,\"seaLevelWorldY\":")
                .Append(F(seaLevelWorldY))
                .Append(",\"tunnelCount\":").Append(tunnels.Count)
                .Append(",\"boresUnderMinCover\":").Append(boresUnderMinCover)
                .Append(",\"boresUnderMinLength\":").Append(boresUnderMinLength)
                .Append(",\"junctionsInsideBores\":").Append(junctionsInsideBores)
                .Append(",\"highwaySampleCount\":").Append(sampleCount)
                .Append(",\"rangeSampleCount\":").Append(rangeCount)
                .Append(",\"exposedOverGradeThroughRange\":").Append(exposedOverGrade)
                .Append(",\"affectedRoads\":[");
            var firstAffected = true;
            if (roads?.Roads != null)
            {
                for (var i = 0; i < roads.Roads.Count; i++)
                {
                    var road = roads.Roads[i];
                    if (road == null || !AffectedRoads.Contains(road.id))
                        continue;
                    if (!firstAffected)
                        json.Append(',');
                    json.Append(road.id);
                    firstAffected = false;
                }
            }

            json.Append("],\"cutSpans\":[");
            for (var i = 0; i < CutSpans.Count; i++)
            {
                if (i > 0)
                    json.Append(',');
                json.Append('[')
                    .Append(F(CutSpans[i][0].x)).Append(',').Append(F(CutSpans[i][0].y)).Append(',')
                    .Append(F(CutSpans[i][1].x)).Append(',').Append(F(CutSpans[i][1].y)).Append(']');
            }

            json.Append("],\"tunnels\":[");
            for (var i = 0; i < tunnels.Count; i++)
            {
                if (i > 0)
                    json.Append(',');
                var tunnel = tunnels[i];
                json.Append("{\"stableId\":").Append(tunnel.StableId)
                    .Append(",\"roadId\":").Append(tunnel.RoadId)
                    .Append(",\"entry\":[").Append(F(tunnel.EntryXZ.x)).Append(',').Append(F(tunnel.EntryXZ.y))
                    .Append("],\"exit\":[").Append(F(tunnel.ExitXZ.x)).Append(',').Append(F(tunnel.ExitXZ.y))
                    .Append("],\"entryY\":").Append(F(tunnel.EntryWorldY))
                    .Append(",\"exitY\":").Append(F(tunnel.ExitWorldY))
                    .Append(",\"lengthMeters\":").Append(F(tunnel.LengthMeters))
                    .Append(",\"peakCoverMeters\":").Append(F(tunnel.PeakCoverMeters))
                    .Append(",\"coverFraction\":").Append(F(BoreCoverFraction(landforms, tunnel)))
                    .Append(",\"junctionsInsideBore\":")
                    .Append(HasBoreConflict(roads, tunnel.RoadId, tunnel.EntryXZ, tunnel.ExitXZ, out _)
                        ? "true"
                        : "false")
                    .Append('}');
            }

            json.Append("],\"samples\":[").Append(samples).Append("],\"gradeRuns\":[");
            for (var i = 0; i < GradeReport.Count; i++)
            {
                if (i > 0)
                    json.Append(',');
                json.Append('"').Append(GradeReport[i]).Append('"');
            }

            json.Append("]}");
            WorldFeatureExport.Write("w9_tunnels", json.ToString());
            if (WorldFeatureExport.Enabled)
            {
                System.Console.WriteLine(
                    "[W9] tunnel stage logged: tunnels=" + tunnels.Count +
                    " samples=" + sampleCount + " range=" + rangeCount +
                    " exposedOverGrade=" + exposedOverGrade);
                LogBoreDrops();
            }
        }

        private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);
    }
}
