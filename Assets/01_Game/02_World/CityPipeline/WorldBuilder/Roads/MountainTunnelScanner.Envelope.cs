using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Brief 32 T2 — envelope-driven tunnels. The scanner runs unchanged first (pass 1). Then, per highway,
    ///     the P2 slope/cut/fill envelope is solved once with those scanner tunnels as hard pins (pass 2); each
    ///     infeasible span that is cut-led, long enough, grade-feasible and never daylights is converted into a
    ///     <see cref="MountainTunnel" /> with its portals on the envelope's feasible boundary stations. The
    ///     merged set is what the existing carve is then run with (<c>CarveAndBake</c>), which re-solves the
    ///     envelope with the new portals pinned.
    ///     <para>
    ///     Pure cut/fill spans stay untouched: a gorge needs a viaduct, not a bore. Every rejected span is
    ///     recorded in <see cref="LastReport" /> with its reason.
    ///     </para>
    /// </summary>
    public static partial class MountainTunnelScanner
    {
        /// <summary>Why each candidate span was or was not converted, newest run (diagnostics only).</summary>
        public static readonly List<string> LastReport = new();

        public static List<MountainTunnel> ScanWithEnvelope(
            RoadNetworkRuntime roads,
            LandformField landforms,
            RoadNetworkSettings settings,
            IReadOnlyList<CityFlattenPad> pads,
            IReadOnlyList<WaterCrossing> crossings,
            float seaLevelWorldY,
            OrogenPlan orogen = null)
        {
            var tunnels = Scan(roads, landforms, settings, pads, crossings, seaLevelWorldY, orogen);
            LastReport.Clear();
            if (roads?.Roads == null || landforms == null || settings == null ||
                !settings.enableMountainTunnels)
            {
                ExportTunnelAudit(roads, landforms, pads, crossings, orogen, seaLevelWorldY, settings, tunnels);
                return tunnels;
            }

            AddGradeTunnels(roads, landforms, settings, pads, crossings, seaLevelWorldY, orogen, tunnels);
            var merged = new List<MountainTunnel>(tunnels);
            for (var i = 0; i < roads.Roads.Count; i++)
            {
                var road = roads.Roads[i];
                if (road?.roadClass != RoadClass.Highway || road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;
                ConvertRoad(road, landforms, settings, pads, crossings, tunnels, merged);
            }

            var ruled = ApplyBoreRules(roads, landforms, merged);
            ExportTunnelAudit(roads, landforms, pads, crossings, orogen, seaLevelWorldY, settings, ruled);
            return ruled;
        }

        private static void ConvertRoad(
            RoadPolyline road,
            LandformField landforms,
            RoadNetworkSettings settings,
            IReadOnlyList<CityFlattenPad> pads,
            IReadOnlyList<WaterCrossing> crossings,
            List<MountainTunnel> scannerTunnels,
            List<MountainTunnel> merged)
        {
            var spans = new List<HighwayProfileEnvelope.InfeasibleSpan>();
            var bed = HighwayCorridorCarver.BuildCorridorProfile(
                landforms, road, settings, pads, scannerTunnels, crossings, spans);
            if (bed == null || !bed.IsValid || spans.Count == 0)
                return;

            var points = bed.PointsXZ;
            var station = Stations(points);
            var ground = new float[points.Count];
            for (var i = 0; i < points.Count; i++)
                ground[i] = LandformFieldSampling.SampleBilinear(landforms, points[i].x, points[i].y);

            var maxCut = settings.maxHighwayCutMeters > 0f ? settings.maxHighwayCutMeters : 15f;
            var maxFill = settings.maxHighwayFillMeters > 0f ? settings.maxHighwayFillMeters : 6f;
            for (var s = 0; s < spans.Count; s++)
            {
                var span = spans[s];
                var reason = TryConvert(
                    road, settings, span, points, station, ground, bed, pads, crossings, merged, maxCut, maxFill);
                LastReport.Add("road=" + road.id + " span=" + span.StartStationMeters.ToString("F1") + "-" +
                               span.EndStationMeters.ToString("F1") + " cut=" + span.CutNeededMeters.ToString("F1") +
                               " fill=" + span.FillNeededMeters.ToString("F1") + " " + reason);
            }
        }

        private static string TryConvert(
            RoadPolyline road,
            RoadNetworkSettings settings,
            HighwayProfileEnvelope.InfeasibleSpan span,
            IReadOnlyList<Vector2> points,
            float[] station,
            float[] ground,
            PolylineHeightProfile bed,
            IReadOnlyList<CityFlattenPad> pads,
            IReadOnlyList<WaterCrossing> crossings,
            List<MountainTunnel> merged,
            float maxCut,
            float maxFill)
        {
            var rejection = RejectBeforePortals(span, settings, maxCut, maxFill);
            if (rejection != null)
                return rejection;

            var left = Mathf.Max(0, span.FirstStation - 1);
            var right = Mathf.Min(points.Count - 1, span.LastStation + 1);
            if (right - left < 2)
                return "skipped: no room for portals";

            var daylight = Mathf.Max(2f, settings.tunnelPortalDaylightMeters);
            var minLength = Mathf.Max(settings.tunnelMinLengthMeters, 48f);
            if (!LongestFreeRange(
                    merged, road.id, points, pads, crossings, settings.tunnelPadExclusionMeters,
                    ref left, ref right, minLength))
                return "skipped: only already-tunnelled, pad-excluded or too-short station ranges";
            left = PullOutward(left, points, ground, bed, daylight, -1);
            right = PullOutward(right, points, ground, bed, daylight, 1);
            var entryY = bed.SampleHeightAlongPath(points[left]);
            var exitY = bed.SampleHeightAlongPath(points[right]);
            var horizontal = Vector2.Distance(points[left], points[right]);
            if (horizontal < 1f)
                return "skipped: zero-length bore";

            var grade = Mathf.Atan(Mathf.Abs(exitY - entryY) / horizontal) * Mathf.Rad2Deg;
            if (grade > settings.maxHighwayRoadSlopeDegrees + 0.01f)
                return "skipped: interior grade " + grade.ToString("F1") + "deg";

            rejection = RejectPortalZone(points, settings, pads, crossings, left, right);
            if (rejection != null)
                return rejection;

            var peak = PeakCover(ground, points, left, right, entryY, exitY);

            var length = station[right] - station[left];
            if (length < minLength)
                return "skipped: portal-extended bore too short";
            if (length > settings.tunnelMaxLengthMeters)
                return "skipped: longer than tunnelMaxLengthMeters";

            var hasher = new StableHash64();
            hasher.Append(road.id);
            hasher.Append(points[left].x);
            hasher.Append(points[left].y);
            hasher.Append(points[right].x);
            hasher.Append(points[right].y);
            merged.Add(new MountainTunnel(
                hasher.Finalize(),
                road.id,
                points[left],
                points[right],
                entryY,
                exitY,
                length,
                peak,
                daylight));
            return "converted length=" + length.ToString("F0") + "m peakCover=" + peak.ToString("F1") + "m";
        }

        /// <summary>Walk outward while the envelope's bed still sits under ≥ daylight metres of rock.</summary>
        private static int PullOutward(
            int index,
            IReadOnlyList<Vector2> points,
            float[] ground,
            PolylineHeightProfile bed,
            float daylight,
            int step)
        {
            var cursor = index;
            while (cursor + step >= 0 && cursor + step < points.Count)
            {
                var next = cursor + step;
                var cover = ground[next] - bed.SampleHeightAlongPath(points[next]);
                if (cover < daylight)
                    break;
                cursor = next;
            }

            return cursor;
        }

        /// <summary>Bore-axis ceiling above the portal-to-portal line; the brief gates the portals, not the bore.</summary>
        private static float PeakCover(
            float[] ground, IReadOnlyList<Vector2> points, int left, int right, float entryY, float exitY)
        {
            var horizontal = Vector2.Distance(points[left], points[right]);
            var peak = float.NegativeInfinity;
            for (var i = left; i <= right; i++)
            {
                var t = horizontal > 0.01f ? Vector2.Distance(points[left], points[i]) / horizontal : 0f;
                peak = Mathf.Max(peak, ground[i] - Mathf.Lerp(entryY, exitY, Mathf.Clamp01(t)));
            }

            return peak;
        }

        private static string RejectPortalZone(
            IReadOnlyList<Vector2> points,
            RoadNetworkSettings settings,
            IReadOnlyList<CityFlattenPad> pads,
            IReadOnlyList<WaterCrossing> crossings,
            int left,
            int right)
        {
            if (IsNearPadExclusion(pads, points[left], settings.tunnelPadExclusionMeters) ||
                IsNearPadExclusion(pads, points[right], settings.tunnelPadExclusionMeters))
                return "skipped: pad exclusion";
            return OverlapsWaterCrossing(points[left], points[right], crossings)
                ? "skipped: water overlap"
                : null;
        }

        private static string RejectBeforePortals(
            HighwayProfileEnvelope.InfeasibleSpan span,
            RoadNetworkSettings settings,
            float maxCut,
            float maxFill)
        {
            if (span.FillNeededMeters > span.CutNeededMeters)
                return "skipped: fill-led (viaduct candidate)";
            var largest = Mathf.Max(span.CutNeededMeters, span.FillNeededMeters);
            var smallest = Mathf.Min(span.CutNeededMeters, span.FillNeededMeters);
            if (span.CutNeededMeters > maxCut && span.FillNeededMeters > maxFill &&
                largest > 0f && smallest / largest > 0.5f)
                return "skipped: mixed cut+fill (viaduct candidate)";
            if (span.CutNeededMeters <= maxCut)
                return "skipped: cut within " + maxCut.ToString("F0") + "m cap";
            return span.LengthMeters < Mathf.Max(settings.tunnelMinLengthMeters, 48f)
                ? "skipped: shorter than tunnelMinLengthMeters"
                : null;
        }

        /// <summary>
        ///     Shrink the candidate bore to the longest station range not already inside an existing scanner
        ///     tunnel. A span can legitimately extend beyond a tunnel the scanner already bored; rejecting the
        ///     whole span there is what left the long cut chords unconverted.
        /// </summary>
        private static bool LongestFreeRange(
            List<MountainTunnel> tunnels,
            int roadId,
            IReadOnlyList<Vector2> points,
            IReadOnlyList<CityFlattenPad> pads,
            IReadOnlyList<WaterCrossing> crossings,
            float padExclude,
            ref int left,
            ref int right,
            float minLength)
        {
            var occupied = new List<int[]>();
            if (tunnels != null)
            {
                for (var i = 0; i < tunnels.Count; i++)
                {
                    var tunnel = tunnels[i];
                    if (tunnel.RoadId != 0 && tunnel.RoadId != roadId)
                        continue;
                    var a = NearestIndex(points, tunnel.EntryXZ);
                    var b = NearestIndex(points, tunnel.ExitXZ);
                    occupied.Add(new[] { Mathf.Min(a, b), Mathf.Max(a, b) });
                }
            }

            AddPadRanges(occupied, points, pads, padExclude, left, right);
            AddCrossingRanges(occupied, points, crossings, roadId);

            occupied.Sort((x, y) => x[0].CompareTo(y[0]));
            var best = BestInterval(occupied, left, right);
            if (best == null || best[1] - best[0] < 2)
                return false;
            left = Mathf.Max(left, best[0]);
            right = Mathf.Min(right, best[1]);
            return Vector2.Distance(points[left], points[right]) >= minLength;
        }

        private static int[] BestInterval(List<int[]> occupied, int left, int right)
        {
            int[] best = null;
            var cursor = left;
            for (var i = 0; i <= occupied.Count; i++)
            {
                var limit = i < occupied.Count ? occupied[i][0] - 1 : right;
                var candidate = new[] { cursor, Mathf.Min(limit, right) };
                if (best == null || candidate[1] - candidate[0] > best[1] - best[0])
                    best = candidate;
                if (i < occupied.Count)
                    cursor = Mathf.Max(cursor, occupied[i][1] + 1);
            }

            return best;
        }

        /// <summary>Pad aprons are a no-tunnel zone: the portal must sit outside them, not delete the span.</summary>
        private static void AddPadRanges(
            List<int[]> occupied,
            IReadOnlyList<Vector2> points,
            IReadOnlyList<CityFlattenPad> pads,
            float padExclude,
            int left,
            int right)
        {
            if (pads == null || pads.Count == 0)
                return;
            var runStart = -1;
            for (var i = left; i <= right; i++)
            {
                var excluded = IsNearPadExclusion(pads, points[i], padExclude);
                if (excluded && runStart < 0)
                    runStart = i;
                if (excluded || runStart < 0)
                    continue;
                occupied.Add(new[] { runStart, i - 1 });
                runStart = -1;
            }

            if (runStart >= 0)
                occupied.Add(new[] { runStart, right });
        }

        private static void AddCrossingRanges(
            List<int[]> occupied,
            IReadOnlyList<Vector2> points,
            IReadOnlyList<WaterCrossing> crossings,
            int roadId)
        {
            if (crossings == null)
                return;
            for (var i = 0; i < crossings.Count; i++)
            {
                var crossing = crossings[i];
                if (crossing.RoadId != roadId)
                    continue;
                var a = NearestIndex(points, crossing.EntryXZ);
                var b = NearestIndex(points, crossing.ExitXZ);
                occupied.Add(new[] { Mathf.Min(a, b) - 1, Mathf.Max(a, b) + 1 });
            }
        }

        private static int NearestIndex(IReadOnlyList<Vector2> points, Vector2 target)
        {
            var best = 0;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < points.Count; i++)
            {
                var distance = Vector2.Distance(points[i], target);
                if (distance >= bestDistance)
                    continue;
                bestDistance = distance;
                best = i;
            }

            return best;
        }

        private static float[] Stations(IReadOnlyList<Vector2> points)
        {
            var station = new float[points.Count];
            for (var i = 1; i < points.Count; i++)
                station[i] = station[i - 1] + Vector2.Distance(points[i - 1], points[i]);
            return station;
        }
    }
}
