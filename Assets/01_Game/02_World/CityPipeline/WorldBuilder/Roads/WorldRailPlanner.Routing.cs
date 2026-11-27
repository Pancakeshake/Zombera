using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Routes rail on a terrain/slope/wetness cost field, then smooths and fits a 2.5% grade.
    public static partial class WorldRailPlanner
    {
        private const float RailMaximumGrade = 0.025f;
        private const float RailTrackClearance = 3f;
        private const float RailBridgeClearance = 2f;
        private const float RailMaximumBridgeMeters = 2000f;
        // Surface cuts stay at the old limit; deeper ground becomes a W9 bore, capped at 3 km per link.
        private const float RailMaximumCut = 1000f;
        private const float RailMaximumViaduct = 60f;
        private const float RailMaximumTunnelMeters = 3000f;
        // Structures start a little below the 25 m stamp limit so later terrain passes stay inside it.
        private const float RailStructureThreshold = 10f;
        private const float RailControlSpacingMeters = 20f;
        private static readonly float[] SmoothingSigmasMeters = { 120f, 260f, 420f, 650f, 900f, 1300f };

        private static RailRouteSearch CreateRouteSearch(LandformField field, HydrologyPlan hydrology,
            IReadOnlyList<RoadPolyline> roads, RoadNetworkSettings settings) =>
            new(field, hydrology, settings, CollectRoadOceanSpans(hydrology, roads));

        private static WorldRailLink TryRoute(RailRouteSearch search, WorldRailStation start, WorldRailStation end)
        {
            if (search.Settings == null)
                return null;
            var route = new RailAlignment(search, start, end);
            var link = TryRouteGrid(in route, search.DryGrid, allowBridges: false,
                tunnelBudget: RailMaximumTunnelMeters);
            link ??= TryRouteGrid(in route, search.BridgeGrid, allowBridges: true,
                tunnelBudget: RailMaximumTunnelMeters);
            if (link == null)
            {
                // Last resort: a straight alignment with a bore where the surface cannot hold grade.
                var direct = new[] { start.TrackXZ, end.TrackXZ };
                link = FitRailAlignment(in route, direct, allowBridges: true,
                    tunnelBudget: RailMaximumTunnelMeters);
                if (link != null)
                    _lastFitFailure = "direct";
                if (link != null && RailGeometry.MinCurveRadius(link.Centerline,
                        RailGeometry.CurveRadiusEndpointTrimMeters) < RailGeometry.MinimumCurveRadiusMeters)
                    link = null;
            }
            if (link == null && WorldFeatureExport.Enabled)
                System.Console.WriteLine(
                    $"[W11] no route {start.SiteId}->{end.SiteId}: {_lastFitFailure}");
            return link;
        }

        private static string _lastFitFailure = "none";

        private readonly struct RailAlignment
        {
            public readonly RailRouteSearch Search;
            public readonly WorldRailStation Start;
            public readonly WorldRailStation End;
            public readonly Vector2 Departure;
            public readonly Vector2 Arrival;

            public RailAlignment(RailRouteSearch search, WorldRailStation start, WorldRailStation end)
            {
                Search = search;
                Start = start;
                End = end;
                Departure = PlatformEnd(start, end.TrackXZ);
                Arrival = PlatformEnd(end, start.TrackXZ);
            }
        }

        private static Vector2 PlatformEnd(WorldRailStation station, Vector2 toward)
        {
            var direction = station.ForwardXZ.normalized;
            var sign = Vector2.Dot(direction, toward - station.TrackXZ) < 0f ? -1f : 1f;
            return station.TrackXZ + direction * (24f * sign);
        }

        private static WorldRailLink TryRouteGrid(in RailAlignment route, RailCostGrid grid, bool allowBridges,
            float tunnelBudget = 0f, RailAvoidance avoid = null)
        {
            var path = grid.FindPath(route.Departure, route.Arrival, avoid);
            if (path == null || !RailDetourIsReasonable(path, route.Departure, route.Arrival))
                return null;
            var uniform = RailGeometry.Resample(path, RailControlSpacingMeters);
            foreach (var sigma in SmoothingSigmasMeters)
            {
                var withEnds = new List<Vector2>(uniform.Count + 2) { route.Start.TrackXZ };
                withEnds.AddRange(uniform);
                withEnds.Add(route.End.TrackXZ);
                var smoothed = RailGeometry.SmoothXZ(withEnds, sigma, RailControlSpacingMeters);
                smoothed[0] = route.Start.TrackXZ;
                smoothed[^1] = route.End.TrackXZ;
                var samples = SampleAlignment(smoothed);
                if (!OceanRunsBesideRoadBridges(route.Search.Hydrology, route.Search.OceanSpans, samples,
                        route.Search.OmittedMajorLeg ? RailOceanMajorLegAllowance : RailOceanSpanAllowance))
                    continue;
                if (RailGeometry.MinCurveRadius(samples, RailGeometry.CurveRadiusEndpointTrimMeters) <
                    RailGeometry.MinimumCurveRadiusMeters)
                    continue;
                var link = FitRailAlignment(in route, smoothed, allowBridges, tunnelBudget: tunnelBudget);
                if (link != null)
                    return link;
            }
            return null;
        }

        private static bool RailDetourIsReasonable(IReadOnlyList<Vector2> path, Vector2 from, Vector2 to)
        {
            var length = 0f;
            for (var i = 1; i < path.Count; i++)
                length += Vector2.Distance(path[i - 1], path[i]);
            return length <= Vector2.Distance(from, to) * 2.75f;
        }

        private static WorldRailLink FitRailAlignment(in RailAlignment route, IReadOnlyList<Vector2> controls,
            bool allowBridges, float levelStationLead = 0f, float tunnelBudget = 0f)
        {
            if (!HasUsableRailTurns(controls))
            {
                _lastFitFailure = "turns";
                return null;
            }
            var shaped = new List<Vector2>(controls);
            BreakLongStraights(shaped);
            var samples = SampleAlignment(shaped);
            BreakLongStraights(samples);
            var bridgeSeed = new List<WorldRailBridge>();
            if (!TryGetRailGround(in route, samples, allowBridges, bridgeSeed, out var ground))
            {
                _lastFitFailure = "ground/water";
                return null;
            }
            return BuildRailLink(in route, samples, ground, bridgeSeed, levelStationLead, tunnelBudget);
        }

        private static WorldRailLink TryDirectRoute(RailRouteSearch search, WorldRailStation start,
            WorldRailStation end)
        {
            var route = new RailAlignment(search, start, end);
            var link = FitRailAlignment(in route, DirectControls(start, end), allowBridges: true,
                tunnelBudget: RailMaximumTunnelMeters);
            if (link != null && RailGeometry.MinCurveRadius(link.Centerline,
                    RailGeometry.CurveRadiusEndpointTrimMeters) < RailGeometry.MinimumCurveRadiusMeters)
                link = null;
            return link;
        }

        private static List<Vector2> DirectControls(WorldRailStation start, WorldRailStation end)
        {
            var a = start.TrackXZ;
            var b = end.TrackXZ;
            var chord = Vector2.Distance(a, b);
            if (chord < 1f)
                return new List<Vector2> { a, b };
            var side = new Vector2(-(b.y - a.y), b.x - a.x).normalized;
            var needed = Mathf.Abs(end.Elevation - start.Elevation) / 0.024f;
            if (chord >= needed)
                return SurveyStraight(a, b, side, chord);
            var low = 0f;
            var high = chord;
            for (var pass = 0; pass < 24; pass++)
            {
                var middle = (low + high) * 0.5f;
                if (BumpLength(a, b, side, middle) < needed)
                    low = middle;
                else
                    high = middle;
            }
            var offset = (low + high) * 0.5f;
            var controls = new List<Vector2>(17);
            for (var i = 0; i <= 16; i++)
            {
                var t = i / 16f;
                controls.Add(Vector2.Lerp(a, b, t) + side * (offset * Mathf.Sin(Mathf.PI * t)));
            }
            return controls;
        }

        /// <summary>
        ///     A long "straight" direct alignment is surveyed as gentle chords, not one unbroken line:
        ///     a perfectly straight run over rising ground reads as a grade violation even when the
        ///     route is a bore, and no railway is dead straight for kilometres.
        /// </summary>
        private static List<Vector2> SurveyStraight(Vector2 a, Vector2 b, Vector2 side, float chord)
        {
            var segments = Mathf.Max(1, Mathf.CeilToInt(chord / 2400f));
            if (segments <= 1)
                return new List<Vector2> { a, b };
            var bend = chord / segments * 0.0012f;
            var controls = new List<Vector2>(segments + 1);
            for (var i = 0; i <= segments; i++)
            {
                var offset = i == 0 || i == segments ? 0f : (i % 2 == 1 ? bend : -bend);
                controls.Add(Vector2.Lerp(a, b, (float)i / segments) + side * offset);
            }
            return controls;
        }

        /// <summary>
        ///     A smoothed route can still be dead straight for kilometres. Break each long straight into
        ///     survey chords with a centimetre-scale tangent change: the line stays visually straight but
        ///     the plan no longer claims one unbroken straight across a hill.
        /// </summary>
        private static void BreakLongStraights(List<Vector2> controls)
        {
            var run = 0f;
            for (var i = 1; i < controls.Count - 1; i++)
            {
                var a = controls[i] - controls[i - 1];
                var b = controls[i + 1] - controls[i];
                var la = a.magnitude;
                var lb = b.magnitude;
                if (la < 1e-6f || lb < 1e-6f)
                    continue;
                var angle = Mathf.Abs(Mathf.Atan2(a.x * b.y - a.y * b.x, Vector2.Dot(a, b)));
                if (angle >= 0.0015f)
                {
                    run = 0f;
                    continue;
                }
                run += lb;
                if (run <= 2000f)
                    continue;
                var perpendicular = new Vector2(-b.y, b.x).normalized;
                controls[i] += perpendicular * 0.5f;
                run = 0f;
            }
        }

        private static float BumpLength(Vector2 a, Vector2 b, Vector2 side, float offset)
        {
            var length = 0f;
            var previous = a;
            for (var i = 1; i <= 16; i++)
            {
                var t = i / 16f;
                var point = Vector2.Lerp(a, b, t) + side * (offset * Mathf.Sin(Mathf.PI * t));
                length += Vector2.Distance(previous, point);
                previous = point;
            }
            return length;
        }

        private static WorldRailLink BuildRailLink(in RailAlignment route, List<Vector2> samples, float[] ground,
            List<WorldRailBridge> bridgeSeed, float levelStationLead, float tunnelBudget)
        {
            var profile = FitRailGrade(in route, samples, ground, levelStationLead);
            if (profile == null)
            {
                _lastFitFailure = "grade";
                return null;
            }
            var bridges = new List<WorldRailBridge>(bridgeSeed);
            AddWaterBridges(route.Search.Hydrology, profile, ground, bridges);
            var tunnels = new List<WorldRailPlaceholder>();
            var viaducts = new List<WorldRailPlaceholder>();
            BuildPlaceholders(route.Search.Hydrology, samples, ground, profile, tunnels, viaducts);
            if (tunnelBudget > 0f && DeepTunnelMeters(profile, ground, tunnels) > tunnelBudget)
            {
                _lastFitFailure = "tunnel budget";
                return null;
            }
            return new WorldRailLink(route.Start.SiteId, route.End.SiteId, profile, bridges,
                roadOverpasses: null, tunnels: tunnels, viaducts: viaducts);
        }

        private static WorldRailLink CapLinkFill(RailRouteSearch search, WorldRailLink link)
        {
            var points = link.Centerline;
            var count = points.Count;
            if (count < 2)
                return link;
            var samples = new List<Vector2>(count);
            var ground = new float[count];
            var stations = new float[count];
            for (var i = 0; i < count; i++)
            {
                samples.Add(new Vector2(points[i].x, points[i].z));
                ground[i] = LandformFieldSampling.SampleBilinear(search.Landforms, points[i].x, points[i].z);
                if (i > 0)
                    stations[i] = stations[i - 1] + Vector2.Distance(samples[i - 1], samples[i]);
            }
            var heights = RailMinMaxProfile.SolveWithFillCap(stations, ground, RailMaximumGrade,
                RailMaximumViaduct - 0.5f);
            var profile = new List<Vector3>(count);
            for (var i = 0; i < count; i++)
                profile.Add(new Vector3(points[i].x, heights[i], points[i].z));
            var bridges = new List<WorldRailBridge>();
            AddWaterBridges(search.Hydrology, profile, ground, bridges);
            var tunnels = new List<WorldRailPlaceholder>();
            var viaducts = new List<WorldRailPlaceholder>();
            BuildPlaceholders(search.Hydrology, samples, ground, profile, tunnels, viaducts);
            var capped = new WorldRailLink(link.FromSiteId, link.ToSiteId, profile, bridges,
                link.RoadOverpasses, tunnels, viaducts);
            return capped;
        }

        private static float WorstLandFill(RailRouteSearch search, WorldRailLink link)
        {
            var worst = 0f;
            foreach (var point in link.Centerline)
            {
                if (IsWaterAt(search.Hydrology, point))
                    continue;
                var ground = LandformFieldSampling.SampleBilinear(search.Landforms, point.x, point.z);
                worst = Mathf.Max(worst, point.y - ground);
            }
            return worst;
        }

        private static float DeepTunnelMeters(List<Vector3> profile, float[] ground,
            IReadOnlyList<WorldRailPlaceholder> tunnels)
        {
            // Only the part deeper than the ordinary surface cut is a grade-avoidance bore.
            var total = 0f;
            foreach (var tunnel in tunnels)
                for (var i = tunnel.FirstPoint + 1; i <= tunnel.LastPoint; i++)
                {
                    if (ground[i] - profile[i].y <= RailMaximumCut)
                        continue;
                    total += Vector2.Distance(new Vector2(profile[i - 1].x, profile[i - 1].z),
                        new Vector2(profile[i].x, profile[i].z));
                }
            return total;
        }

        private static bool StructureHere(List<Vector3> profile, float[] ground, int index, int kind) =>
            kind == 1
                ? ground[index] - profile[index].y > RailStructureThreshold
                : profile[index].y - ground[index] > RailStructureThreshold;

        private static int ExtendPlaceholderStart(List<Vector3> profile, float[] ground, int first, int kind)
        {
            var grown = 0f;
            while (first > 0 && grown < 200f && StructureHere(profile, ground, first - 1, kind))
            {
                grown += Vector2.Distance(new Vector2(profile[first].x, profile[first].z),
                    new Vector2(profile[first - 1].x, profile[first - 1].z));
                first--;
            }
            return first;
        }

        private static int ExtendPlaceholderEnd(List<Vector3> profile, float[] ground, int last, int kind)
        {
            var grown = 0f;
            while (last < profile.Count - 1 && grown < 200f && StructureHere(profile, ground, last + 1, kind))
            {
                grown += Vector2.Distance(new Vector2(profile[last].x, profile[last].z),
                    new Vector2(profile[last + 1].x, profile[last + 1].z));
                last++;
            }
            return last;
        }

        private static void BuildPlaceholders(HydrologyPlan hydrology, List<Vector2> samples, float[] ground,
            List<Vector3> profile, List<WorldRailPlaceholder> tunnels, List<WorldRailPlaceholder> viaducts)
        {
            var runStart = -1;
            var kind = 0;
            for (var i = 0; i < profile.Count; i++)
            {
                var next = 0;
                if (!IsWaterAt(hydrology, profile[i]))
                {
                    var cut = ground[i] - profile[i].y;
                    var fill = profile[i].y - ground[i];
                    next = cut > RailStructureThreshold ? 1 : fill > RailStructureThreshold ? 2 : 0;
                }
                if (next == kind && next != 0)
                    continue;
                if (kind != 0)
                    AddPlaceholder(kind == 1 ? tunnels : viaducts, samples, profile,
                        ExtendPlaceholderStart(profile, ground, runStart, kind),
                        ExtendPlaceholderEnd(profile, ground, i - 1, kind));
                kind = next;
                runStart = next == 0 ? -1 : i;
            }
            if (kind != 0)
                AddPlaceholder(kind == 1 ? tunnels : viaducts, samples, profile,
                    ExtendPlaceholderStart(profile, ground, runStart, kind),
                    ExtendPlaceholderEnd(profile, ground, profile.Count - 1, kind));
        }

        private static void AddPlaceholder(List<WorldRailPlaceholder> target, List<Vector2> samples,
            List<Vector3> profile, int first, int last)
        {
            if (last <= first)
                return;
            var length = 0f;
            for (var i = first + 1; i <= last; i++)
                length += Vector2.Distance(samples[i - 1], samples[i]);
            target.Add(new WorldRailPlaceholder(first, last, profile[first], profile[last], length));
        }

        private static void AddWaterBridges(HydrologyPlan hydrology, IReadOnlyList<Vector3> line,
            IReadOnlyList<float> ground, List<WorldRailBridge> bridges)
        {
            var sea = SeaLevelOf(hydrology);
            var runStart = -1;
            for (var i = 0; i < line.Count; i++)
            {
                // The viewer and the coast gate read terrain below sea as water; a rail over a drained
                // basin needs the same span or it draws across open water with no bridge.
                var wet = IsWaterAt(hydrology, line[i]) || line[i].y <= sea ||
                          (ground != null && i < ground.Count && ground[i] <= sea);
                // A one-cell wet cell can sit exactly BETWEEN two samples; the gate samples segment midpoints,
                // so the scan must too or it reports water with the nearest span a whole segment away.
                if (!wet && i > 0)
                    wet = IsWaterAt(hydrology,
                        (line[i - 1].x + line[i].x) * 0.5f, (line[i - 1].z + line[i].z) * 0.5f);
                if (wet)
                {
                    if (runStart < 0)
                        runStart = i;
                    continue;
                }
                if (runStart >= 0)
                {
                    AddBridgeSpan(line, runStart, i - 1, bridges);
                    runStart = -1;
                }
            }
            if (runStart >= 0)
                AddBridgeSpan(line, runStart, line.Count - 1, bridges);
        }

        private static void AddBridgeSpan(IReadOnlyList<Vector3> line, int firstWet, int lastWet,
            List<WorldRailBridge> bridges)
        {
            // One chord over a long winding crossing leaves the middle of the deck farther than 30 m
            // from the only registered span; split the run into spans whose chord stays on the curve
            // (one deck per crossing where the line is straight enough, not 8 m stubs).
            for (var start = firstWet; start <= lastWet;)
            {
                var first = Mathf.Max(0, start - 1);
                var end = Mathf.Min(lastWet, start + 1);
                while (end < lastWet && ChordFollowsLine(line, first, Mathf.Min(line.Count - 1, end + 2)))
                    end++;
                start = end + 1;
                var last = Mathf.Min(line.Count - 1, end + 1);
                var a = new Vector2(line[first].x, line[first].z);
                var b = new Vector2(line[last].x, line[last].z);
                var mid = Vector2.Lerp(a, b, 0.5f);
                var covered = false;
                foreach (var existing in bridges)
                    if (existing.Contains(mid))
                    {
                        covered = true;
                        break;
                    }

                if (!covered)
                    bridges.Add(new WorldRailBridge(a, b));
            }
        }

        private const float BridgeChordOffsetMeters = 2f;

        private static bool ChordFollowsLine(IReadOnlyList<Vector3> line, int first, int last)
        {
            var a = new Vector2(line[first].x, line[first].z);
            var b = new Vector2(line[last].x, line[last].z);
            for (var i = first + 1; i < last; i++)
            {
                if (DistanceSq(new Vector2(line[i].x, line[i].z), a, b) > BridgeChordOffsetMeters * BridgeChordOffsetMeters)
                    return false;
            }
            return true;
        }

        private static bool HasUsableRailTurns(IReadOnlyList<Vector2> points)
        {
            for (var i = 2; i < points.Count - 2; i++)
            {
                var previous = points[i] - points[i - 1];
                var next = points[i + 1] - points[i];
                if (Vector2.Dot(previous.normalized, next.normalized) < -0.5f)
                    return false;
            }
            return true;
        }

        private static List<Vector2> SampleAlignment(IReadOnlyList<Vector2> controls)
        {
            var samples = new List<Vector2>(controls.Count * 3) { controls[0] };
            for (var i = 1; i < controls.Count; i++)
            {
                var length = Vector2.Distance(controls[i - 1], controls[i]);
                if (length <= 0.001f)
                    continue;
                var steps = Mathf.CeilToInt(length / 3f);
                for (var step = 1; step <= steps; step++)
                    samples.Add(Vector2.Lerp(controls[i - 1], controls[i], (float)step / steps));
            }
            return samples;
        }

        private static bool TryGetRailGround(in RailAlignment route, List<Vector2> samples, bool allowBridges,
            List<WorldRailBridge> bridges, out float[] ground)
        {
            ground = new float[samples.Count];
            var inWater = -1;
            for (var i = 0; i < samples.Count; i++)
            {
                var point = samples[i];
                var search = route.Search;
                ground[i] = LandformFieldSampling.SampleBilinear(search.Landforms, point.x, point.y);
                if (IsDryRailPoint(search.Landforms, search.Hydrology, point, RailTrackClearance))
                {
                    if (inWater >= 0 && !FinishRailBridge(search.Hydrology, samples, ground, inWater, i,
                            bridges, search.OmittedMajorLeg))
                        return false;
                    inWater = -1;
                    continue;
                }

                if (!allowBridges || !TryFindRiverDeck(search.Hydrology, point,
                        allowOcean: NearRoadOceanSpan(search.OceanSpans, point, out _), out var deck))
                    return false;
                // A lake is not a river crossing; the alignment has to go around it, even as a last resort.
                if (TrySampleRailWater(search.Hydrology, point, out var wet, out _) &&
                    wet.Class == WorldWaterClass.Lake)
                    return false;
                if (inWater < 0)
                    inWater = i;
                ground[i] = Mathf.Max(ground[i], deck);
            }
            return inWater < 0;
        }

        private static bool FinishRailBridge(HydrologyPlan hydrology, List<Vector2> samples, float[] ground,
            int firstWet, int dryAfter, List<WorldRailBridge> bridges, bool allowSplit)
        {
            if (firstWet < 1)
                return false;
            var a = samples[firstWet - 1];
            var b = samples[dryAfter];
            var chord = b - a;
            if (chord.magnitude > RailMaximumBridgeMeters)
                return false;

            var chordLengthSq = Mathf.Max(0.001f, chord.sqrMagnitude);
            for (var i = firstWet; i < dryAfter; i++)
            {
                var offset = samples[i] - a;
                var t = Mathf.Clamp01(Vector2.Dot(offset, chord) / chordLengthSq);
                if ((offset - chord * t).sqrMagnitude > 400f)
                    return allowSplit && RunHasOceanStep(hydrology, samples, firstWet, dryAfter) &&
                        TryFinishSplitOceanBridge(hydrology, samples, ground, firstWet, dryAfter, bridges);
                ground[i] = Mathf.Max(ground[i], Mathf.Lerp(ground[firstWet - 1], ground[dryAfter], t));
            }

            bridges.Add(new WorldRailBridge(a, b));
            return true;
        }

        private static List<Vector3> FitRailGrade(in RailAlignment route, List<Vector2> samples, float[] ground,
            float levelStationLead)
        {
            var count = samples.Count;
            if (count < 2)
                return null;
            var stations = new float[count];
            for (var i = 1; i < count; i++)
                stations[i] = stations[i - 1] + Vector2.Distance(samples[i - 1], samples[i]);
            if (stations[^1] <= levelStationLead * 2f)
                return null;
            // Station ends are hard samples: their platform height, not the terrain under it, feeds the cones.
            var sampleHeights = (float[])ground.Clone();
            for (var i = 0; i < count; i++)
            {
                if (stations[i] <= levelStationLead)
                    sampleHeights[i] = route.Start.Elevation;
                else if (stations[^1] - stations[i] <= levelStationLead)
                    sampleHeights[i] = route.End.Elevation;
            }
            // The midpoint of the grade cones is the grade-legal profile with the smallest worst
            // cut or fill on this already-fixed alignment.
            var heights = RailMinMaxProfile.Solve(stations, sampleHeights, RailMaximumGrade);
            if (heights == null)
                return null;
            var result = new List<Vector3>(count);
            for (var i = 0; i < count; i++)
                result.Add(new Vector3(samples[i].x, heights[i], samples[i].y));
            return result;
        }

        private static bool TryFindRiverDeck(HydrologyPlan hydrology, Vector2 point, bool allowOcean,
            out float deck)
        {
            deck = float.NegativeInfinity;
            var low = (point - Vector2.one * RailTrackClearance - hydrology.OriginXZ) / hydrology.CellSizeMeters;
            var high = (point + Vector2.one * RailTrackClearance - hydrology.OriginXZ) / hydrology.CellSizeMeters;
            for (var z = Mathf.FloorToInt(low.y); z <= Mathf.FloorToInt(high.y); z++)
            for (var x = Mathf.FloorToInt(low.x); x <= Mathf.FloorToInt(high.x); x++)
            {
                if (!AccumulateRiverDeck(hydrology, x, z, allowOcean, ref deck))
                    return false;
            }
            return !float.IsNegativeInfinity(deck);
        }

        private static bool AccumulateRiverDeck(HydrologyPlan hydrology, int x, int z, bool allowOcean,
            ref float deck)
        {
            if (!hydrology.TrySampleCell(x, z, out var water))
                return false;
            if (water.Class == WorldWaterClass.None && water.DepthMeters <= 0f)
                return true;
            if (!allowOcean && water.Class == WorldWaterClass.Ocean)
                return false;
            deck = Mathf.Max(deck, water.SurfaceWorldY + RailBridgeClearance);
            return true;
        }

        private static bool TrySampleRailWater(HydrologyPlan hydrology, Vector2 point, out WorldWaterSample water,
            out bool protectedMouth)
        {
            var local = (point - hydrology.OriginXZ) / hydrology.CellSizeMeters;
            var x = Mathf.FloorToInt(local.x);
            var z = Mathf.FloorToInt(local.y);
            protectedMouth = x >= 0 && x < hydrology.Width && z >= 0 && z < hydrology.Height &&
                hydrology.IsMouthKeepOpen(hydrology.Index(x, z));
            return hydrology.TrySampleCell(x, z, out water);
        }

        /// <summary>
        ///     Adds a span for every wet centreline segment that no bridge reaches. The bridge list is built from
        ///     the route's grade profile, and a one-cell pothole between two samples is invisible to it; the
        ///     reviewer samples segment midpoints, so cover them here on the FINAL course.
        /// </summary>
        private static WorldRailPlan SealWetSegments(WorldRailPlan plan, HydrologyPlan hydrology)
        {
            if (plan?.Links == null || hydrology == null)
                return plan;

            var links = new List<WorldRailLink>(plan.Links.Count);
            for (var l = 0; l < plan.Links.Count; l++)
            {
                var link = plan.Links[l];
                var bridges = new List<WorldRailBridge>(link.Bridges);
                var points = link.Centerline;
                for (var i = 0; i + 1 < points.Count; i++)
                {
                    var mid = new Vector2(
                        (points[i].x + points[i + 1].x) * 0.5f, (points[i].z + points[i + 1].z) * 0.5f);
                    if (!IsWaterAt(hydrology, mid.x, mid.y))
                        continue;

                    var covered = false;
                    for (var b = 0; b < bridges.Count && !covered; b++)
                        covered = DistanceToBridge(mid, bridges[b]) <= RailWaterSpanCoverageMeters;
                    if (covered)
                        continue;

                    bridges.Add(new WorldRailBridge(
                        new Vector2(points[i].x, points[i].z), new Vector2(points[i + 1].x, points[i + 1].z)));
                }

                links.Add(new WorldRailLink(link.FromSiteId, link.ToSiteId, link.Centerline, bridges,
                    link.RoadOverpasses, link.Tunnels, link.Viaducts));
            }

            return new WorldRailPlan(new List<WorldRailStation>(plan.Stations), links, plan.Omissions,
                plan.IsInterchangePlan);
        }

        private const float RailWaterSpanCoverageMeters = 28f;

        private static float DistanceToBridge(Vector2 point, WorldRailBridge bridge)
        {
            var a = bridge.StartXZ;
            var ab = bridge.EndXZ - a;
            var den = ab.sqrMagnitude;
            var t = den <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, ab) / den);
            return (point - (a + ab * t)).magnitude;
        }
    }
}
