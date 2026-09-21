// RiverWaterLiveProbe.cs
//
// The bounded live probe for the river routing / precision carve work: it reads the world that is ALREADY built in
// the editor and writes the numbers a green unit test cannot supply - the achieved width, grade, obstacle
// clearance, terrain delta and ocean overlap of a real generated world.
//
// WHY IT IS A QUEUED JOB. Any MCP call that outlives the client timeout is re-queued and re-executed about ten
// times, and a world-sized measurement would trip that. EditorJobQueue runs on EditorApplication.update with no
// MCP request in flight, refuses a second job rather than queueing one behind the first, and reports through
// artifacts/jobs/last-job.txt - which is the file to read, not the console.
//
// EVERY LOOP IS BUDGETED INSIDE ITSELF. Terrain is reached through the tile CATALOG by arithmetic, never by
// scanning Terrain.activeTerrains, and each sampling loop stops at a declared cap and says so in the report, so an
// exhausted budget can never be mistaken for a clean measurement.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.Roads;

namespace Zombera.Editor.CityPipeline
{
    /// <summary>Measures the live generated world's river routing and carve against the width/grade contract.</summary>
    public static partial class RiverWaterLiveProbe
    {
        private const string ArtifactDir = "artifacts/river-water";
        private const string ProbeFile = "probe.txt";

        /// <summary>Hard cap on river controls visited by the clearance and elevation sweeps.</summary>
        private const int MaxControlSamples = 400;

        /// <summary>
        ///     Hard cap on cross-section stations sampled for the terrain-delta ladder.
        /// </summary>
        /// <remarks>
        ///     RAISED FROM 40, WHICH WAS HIDING THE THING IT MEASURES. The ladder walked `i += 4` and stopped at 40
        ///     stations, so on a 383-control course it only ever looked at the FIRST ~160 controls - and a canyon the
        ///     user could see in the terrain was outside that window, while the reported worst case stayed a gentle
        ///     6.44 m. A cap that reports "trimmedByBudget=True" is not a measurement of the course; it is a
        ///     measurement of its beginning. 512 covers every control the plan can produce at
        ///     <see cref="MaxControlSamples" /> plus headroom, and the ladder is four reads per station.
        /// </remarks>
        private const int MaxOverlayStations = 4096;

        /// <summary>Hard cap on baked-terrain reads, so the probe stays a measurement and not a terrain sweep.</summary>
        private const int MaxTerrainReads = 60;

        public static string ReportPath =>
            Path.Combine(Directory.GetCurrentDirectory(), ArtifactDir, ProbeFile);

        /// <summary>Queues the probe against whatever the editor currently has built.</summary>
        public static bool Queue(out string error) =>
            EditorJobQueue.TryBegin("river-water live probe", Inspect, out error);

        /// <summary>
        ///     Queues a full hydrology build followed IMMEDIATELY by the probe, in one job.
        /// </summary>
        /// <remarks>
        ///     One job, not two, and deliberately so. A failed build restores the live-edit snapshot and clears the
        ///     artifacts, so a probe queued afterwards finds an empty world and can only report "nothing to measure"
        ///     - which is exactly what happened the first time this was run as a separate job on a failing carve. The
        ///     inspector has to see the artifacts WHILE they are alive, including when the stage failed, because a
        ///     failed carve is precisely when its numbers matter most.
        /// </remarks>
        public static bool QueueBuildAndProbe(int worldSeed, out string error) =>
            EditorJobQueue.TryBegin(
                "river-water build+probe",
                () => RunBuildThenProbe(worldSeed),
                out error);

        private static EditorJobResult RunBuildThenProbe(int worldSeed)
        {
            var ok = Zombera.Editor.WorldBuilderHubPipelineRunner.TryRunHydrologyWaterVerifySync(
                worldSeed,
                null,
                out var buildError,
                timeoutSeconds: 900f,
                prerequisitesOnly: true);

            // Inspect regardless of the build's verdict: the point of the probe is to describe the world the build
            // actually produced, and a failed stage still produced one.
            var result = Inspect();
            var prefix = "buildOk=" + ok + " buildError=" + (buildError ?? "(none)") + "\n";
            var combined = prefix + (result.Details ?? string.Empty);
            Write(combined);

            return new EditorJobResult(ok, combined, ok ? null : buildError);
        }

        private static EditorJobResult Inspect()
        {
            var text = new StringBuilder();
            text.Append("river-water live probe\n");
            text.Append("utc=").Append(DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)).Append('\n');

            var service = ResolveService();
            if (service == null)
                return Fail(text, "no WorldBuilderService: build the world first (CoastIterationLoop.QueueCarveStep)");

            var artifacts = service.Artifacts;
            var plan = artifacts?.Hydrology;
            var field = artifacts?.Landforms;
            if (plan == null || field == null)
                return Fail(text, "no hydrology plan or landform field in the artifacts");

            var profile = service.Profile?.Hydrology;
            if (profile == null)
                return Fail(text, "no HydrologyProfile on the service");

            var footprint = plan.FootprintPlan;
            var overlay = artifacts.InlandWaterOverlay;

            AppendHeader(text, service, plan, profile);
            AppendRoute(text);
            AppendRivers(text, plan, profile, field);
            AppendElevations(text, footprint, profile, field);
            AppendObstacleClearance(text, plan, field, profile);
            AppendFailureProfiles(text, field, footprint, profile);
            AppendBedProfile(text, field, footprint, profile);
            AppendTerrainDeltas(text, field, footprint, overlay, profile);
            AppendOceanOverlap(text, plan, field, profile);
            AppendMouthCorridor(text, plan, field, profile, overlay);
            AppendTerrainReadback(text, service, plan, field, profile);
            AppendCrossSections(text, service, plan, field, profile);

            var report = text.ToString();
            Write(report);
            return EditorJobResult.Success(report);
        }

        private static EditorJobResult Fail(StringBuilder text, string reason)
        {
            text.Append("FAILED: ").Append(reason).Append('\n');
            var report = text.ToString();
            Write(report);
            return EditorJobResult.Failure(reason, report);
        }

        private static WorldBuilderService ResolveService()
        {
            var builder = UnityEngine.Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(
                FindObjectsInactive.Include);
            return builder == null ? null : WorldBuilderStackProvisioner.TryGetForBuilder(builder);
        }

        private static void AppendHeader(
            StringBuilder text, WorldBuilderService service, HydrologyPlan plan, HydrologyProfile profile)
        {
            text.Append("--- profile / algorithm ---\n");
            text.Append("seed=").Append(service.Session.Seed).Append('\n');
            text.Append("cellSize=").Append(profile.CellSizeMeters.ToString("F2")).Append('\n');
            text.Append("seaLevel=").Append(profile.SeaLevelWorldY.ToString("F2")).Append('\n');
            text.Append("hydrologyAlgorithmVersion=").Append(profile.HydrologyAlgorithmVersion).Append('\n');
            text.Append("renderedWidthMeters=").Append(profile.RiverWidthMeters.ToString("F2")).Append('\n');
            text.Append("carveOpeningWidthMeters=").Append(profile.CarveOpeningWidthMeters.ToString("F2")).Append('\n');
            text.Append("concealedOverlapPerBankMeters=")
                .Append(profile.ConcealedEdgeOverlapMeters.ToString("F3")).Append('\n');
            text.Append("maxDownstreamGrade=").Append(profile.MaxDownstreamGrade.ToString("F4")).Append('\n');
            text.Append("routeApronPenalty=").Append(profile.RouteApronPenaltyPerMeter.ToString("F2"))
                .Append(" routeMaxLocalRelief=").Append(profile.RouteMaxLocalReliefMeters.ToString("F1"))
                .Append(" routeReliefPenalty=").Append(profile.RouteReliefPenaltyPerMeter.ToString("F2"))
                .Append(" routeLateralPenalty=").Append(profile.RouteLateralPenaltyPerMeter.ToString("F2"))
                .Append('\n');
            text.Append("routingProfileBound=")
                .Append(profile.RiverRouting != null ? profile.RiverRouting.name : "(none; defaults apply)")
                .Append('\n');
            text.Append("carveShoulderMeters=").Append(profile.CarveShoulderWidthMeters.ToString("F2")).Append('\n');
            text.Append("bankFreeboardMeters=").Append(profile.InlandWaterBankFreeboardMeters.ToString("F2"))
                .Append('\n');
            text.Append("fieldGrid=").Append(plan.Width).Append('x').Append(plan.Height).Append('\n');
            text.Append("waterCeiling=")
                .Append((profile.SeaLevelWorldY + profile.MaxWaterSurfaceElevationAboveSeaMeters).ToString("F1"))
                .Append('\n');
        }

        private static void AppendRoute(StringBuilder text)
        {
            var route = RiverRouteDiagnosticsCache.Last;
            text.Append("\n--- route (HydrologySolver) ---\n");
            text.Append("routed=").Append(route.routed).Append('\n');
            text.Append("source=").Append(route.source ?? "(none)").Append('\n');
            text.Append("mouth=").Append(route.mouth ?? "(none)").Append('\n');
            text.Append("lengthMeters=").Append(route.lengthMeters.ToString("F1")).Append('\n');
            text.Append("minObstacleClearanceMeters=")
                .Append(route.minObstacleClearanceMeters.ToString("F2")).Append('\n');
            text.Append("controlCount=").Append(route.controlCount).Append('\n');
            text.Append("searchStatesExpanded=").Append(route.searchStatesExpanded).Append('\n');
            text.Append("sourceReliefAtRoutingMeters=").Append(route.sourceReliefMeters.ToString("F1")).Append('\n');
            text.Append("spansRetainedUnsmoothed=").Append(route.spansRetainedUnsmoothed).Append('\n');
            text.Append("omissionReason=")
                .Append(string.IsNullOrEmpty(route.omissionReason) ? "(none)" : route.omissionReason).Append('\n');
        }

        /// <summary>
        ///     Width contract per river: every control must render ONE width and carve ONE opening, and the course
        ///     must end in an ocean overlap control.
        /// </summary>
        private static void AppendRivers(
            StringBuilder text, HydrologyPlan plan, HydrologyProfile profile, LandformField field)
        {
            text.Append("\n--- rivers ---\n");
            var rivers = plan.Rivers ?? Array.Empty<RiverPolyline>();
            text.Append("riverCount=").Append(rivers.Length).Append('\n');

            for (var r = 0; r < rivers.Length; r++)
            {
                var river = rivers[r];
                if (river?.PointsXZ == null || river.PointsXZ.Length == 0)
                    continue;

                var minWidth = float.MaxValue;
                var maxWidth = 0f;
                var widthCount = Mathf.Min(river.WidthMeters.Length, MaxControlSamples);
                for (var i = 0; i < widthCount; i++)
                {
                    minWidth = Mathf.Min(minWidth, river.WidthMeters[i]);
                    maxWidth = Mathf.Max(maxWidth, river.WidthMeters[i]);
                }

                var overlapControls = 0;
                for (var i = 0; i < river.PointsXZ.Length && i < MaxControlSamples; i++)
                {
                    if (river.InOceanAtPoint != null && i < river.InOceanAtPoint.Length && river.InOceanAtPoint[i])
                        overlapControls++;
                }

                text.Append("river[").Append(r).Append("] stableId=").Append(river.StableId)
                    .Append(" controls=").Append(river.PointsXZ.Length)
                    .Append(" hasOceanMouth=").Append(river.HasOceanMouth)
                    .Append(" widthMin=").Append(minWidth.ToString("F2"))
                    .Append(" widthMax=").Append(maxWidth.ToString("F2"))
                    .Append(" oceanOverlapControls=").Append(overlapControls)
                    .Append('\n');
                text.Append("  widthContract=")
                    .Append(Mathf.Abs(minWidth - profile.RiverWidthMeters) < 0.01f &&
                            Mathf.Abs(maxWidth - profile.RiverWidthMeters) < 0.01f
                        ? "OK (uniform at the profile width)"
                        : "VIOLATION (a control is not at the profile width)")
                    .Append('\n');

                // THE MOUTH IS THE LAST CONTROL STILL ON LAND, NOT THE LAST CONTROL. The router deliberately appends a
                // control one rendered half-width INSIDE the sea so the ribbon overlaps the ocean instead of stopping at
                // it, and that control's ground is below sea level BY DESIGN - so asking "is the mouth at sea level?"
                // about it reports OFF for every correct river. That is exactly what it did: this line said
                // mouthAtSeaLevel=OFF with terminalGroundY=-8.00 while the elevation section further down said
                // atSeaLevel=OK about the same course, because the two resolve "mouth" differently.
                var mouthIndex = river.PointsXZ.Length - 1;
                for (var i = river.PointsXZ.Length - 1; i >= 0; i--)
                {
                    if (river.InOceanAtPoint != null && i < river.InOceanAtPoint.Length && river.InOceanAtPoint[i])
                        continue;
                    mouthIndex = i;
                    break;
                }

                var mouth = river.PointsXZ[mouthIndex];
                var groundAtMouth = LandformFieldSampling.SampleBilinear(field, mouth.x, mouth.y);
                var terminal = river.PointsXZ[river.PointsXZ.Length - 1];
                var groundAtTerminal = LandformFieldSampling.SampleBilinear(field, terminal.x, terminal.y);
                text.Append("  mouthControl=").Append(mouthIndex).Append(" of ").Append(river.PointsXZ.Length - 1)
                    .Append(" mouthGroundY=").Append(groundAtMouth.ToString("F2"))
                    .Append(" seaLevel=").Append(profile.SeaLevelWorldY.ToString("F2"))
                    .Append(" mouthAtSeaLevel=")
                    .Append(Mathf.Abs(groundAtMouth - profile.SeaLevelWorldY) <= 2f ? "OK" : "OFF")
                    .Append('\n');
                text.Append("  terminalOverlapGroundY=").Append(groundAtTerminal.ToString("F2"))
                    .Append(" (the appended ocean-overlap control; below sea level is correct for it)\n");
            }
        }

        /// <summary>
        ///     The downstream contract over the finished footprint: no rise, no fall faster than the grade, and a
        ///     mouth solved to exact sea level.
        /// </summary>
        private static void AppendElevations(
            StringBuilder text, InlandWaterFootprintPlan footprint, HydrologyProfile profile, LandformField field)
        {
            text.Append("\n--- solved elevations ---\n");
            if (footprint == null)
            {
                text.Append("footprint=(none)\n");
                return;
            }

            var grade = profile.MaxDownstreamGrade;
            var worstRise = 0f;
            var worstGrade = 0f;
            var worstGradeAt = Vector2.zero;
            var mouthDelta = 0f;
            var runs = 0;
            var samples = 0;
            var onTerrainFloor = 0;
            var boundedControls = 0;
            var worstSurfaceAboveFloor = 0f;
            string flowLine = null;
            string sourceDump = null;

            var features = footprint.Features;
            for (var f = 0; features != null && f < features.Count; f++)
            {
                var feature = features[f];
                if (feature == null || !feature.IsRiver || feature.Points.Count < 2)
                    continue;

                runs++;
                var points = feature.Points;
                var limit = Mathf.Min(points.Count - 1, MaxControlSamples);
                for (var i = 0; i < limit; i++)
                {
                    samples++;
                    var drop = points[i].SurfaceWorldY - points[i + 1].SurfaceWorldY;
                    if (drop < 0f)
                        worstRise = Mathf.Max(worstRise, -drop);
                    var step = Vector2.Distance(points[i].CenterXZ, points[i + 1].CenterXZ);
                    if (step <= 0.01f)
                        continue;
                    var slope = drop / step;
                    if (slope > worstGrade)
                    {
                        worstGrade = slope;
                        worstGradeAt = points[i].CenterXZ;
                    }
                }

                mouthDelta = Mathf.Max(
                    mouthDelta,
                    Mathf.Abs(points[points.Count - 1].SurfaceWorldY - profile.SeaLevelWorldY));

                // FLOW PROFILE, for the first river run. Flow is a MOTION property, so no still frame can show whether
                // it follows the water's own fall - and the rendered flow lives in CPU volume data this probe cannot
                // reach. This applies the RENDERER'S OWN RULE (the square root of the local surface gradient, clamped to
                // the authored window) to the fitted surfaces, so a regression back to the positional ramp it replaced
                // would show here as an even, straight-line progression instead of one that tracks the ground.
                if (flowLine == null && points.Count >= 2)
                    flowLine = DescribeFlowProfile(points, profile);
                if (sourceDump == null && points.Count >= 2)
                    sourceDump = DescribeSourceCascade(field, points);

                // How the level was SET, not just what it is: a control standing on its terrain floor is bounded by
                // the ground, while one above it was raised by the clamp's floor. That is the difference between a
                // shallow terrain-following channel and a graded ditch, and the two look identical in the levels.
                var bounded = Mathf.Min(points.Count, MaxControlSamples);
                for (var i = 0; i < bounded; i++)
                {
                    var floor = points[i].SurfaceFloorWorldY;
                    if (float.IsNegativeInfinity(floor))
                        continue;
                    boundedControls++;
                    var above = points[i].SurfaceWorldY - floor;
                    if (above <= 0.0005f)
                        onTerrainFloor++;
                    else
                        worstSurfaceAboveFloor = Mathf.Max(worstSurfaceAboveFloor, above);
                }
            }

            text.Append("riverRuns=").Append(runs).Append(" elevationSamples=").Append(samples).Append('\n');
            text.Append("worstUpstreamRise=").Append(worstRise.ToString("F4"))
                .Append(" (a rise is EXPECTED while the surface follows the terrain; it is only an error on a\n")
                .Append("     graded surface, where FollowTerrain is off and this must be 0)\n");
            text.Append("worstGrade=").Append(worstGrade.ToString("F5"))
                .Append(" at (").Append(worstGradeAt.x.ToString("F0")).Append(',')
                .Append(worstGradeAt.y.ToString("F0")).Append(") profileGrade=").Append(grade.ToString("F5"))
                .Append(" overProfileGrade=").Append(worstGrade <= grade + 0.0005f ? "no" : "yes").Append('\n');
            text.Append("terrainFloorControls=").Append(onTerrainFloor).Append(" of ").Append(boundedControls)
                .Append(" bounded controls sit ON the terrain floor (the grade clamp could not cut below them)")
                .Append('\n');
            text.Append("worstSurfaceAboveTerrainFloorMeters=").Append(worstSurfaceAboveFloor.ToString("F2"))
                .Append(" (0 means every level is exactly ground - ditchDepth)\n");
            text.Append("note=exceeding the profile grade is EXPECTED, not a violation, while the surface follows the\n")
                .Append("     terrain: the level is the ground less the ditch depth, and ground may fall faster than the\n")
                .Append("     profile grade. The bound that governs the carve is terrainFloorControls above; the grade\n")
                .Append("     line is kept only to show how far the ground's own fall departs from the profile's.\n");
            if (flowLine != null)
                text.Append(flowLine);
            if (sourceDump != null)
                text.Append(sourceDump);
            text.Append("worstMouthDeltaFromSeaLevel=").Append(mouthDelta.ToString("F4"))
                .Append(" atSeaLevel=").Append(mouthDelta <= 0.05f ? "OK" : "OFF").Append('\n');
        }

        /// <summary>
        ///     The speed the renderer derives along the reach, sampled at eight stations from source to mouth.
        /// </summary>
        /// <remarks>
        ///     Uses the SHIPPED speed window (0.75 to 4 m/s) because this probe has no water profile to read it from;
        ///     that is stated rather than buried, since a retuned window would change the absolutes here without
        ///     changing the shape the line exists to show.
        /// </remarks>
        private static string DescribeFlowProfile(
            List<InlandWaterFootprintPlan.Point> points, HydrologyProfile profile)
        {
            const float MinSpeed = 0.75f;
            const float MaxSpeed = 4f;
            const int Stations = 8;
            _ = profile;

            // The renderer's rule: speed is placed by how far the water has FALLEN, as a fraction of the reach's total
            // fall. Reported because flow is a motion property no still frame can judge, and because the local-gradient
            // rule this replaced looked plausible and measured as a step function.
            var sourceY = points[0].SurfaceWorldY;
            var totalFall = Mathf.Max(0.001f, sourceY - points[points.Count - 1].SurfaceWorldY);

            var text = new StringBuilder("flowProfile m/s, 8 stations source->mouth (0.75..4.00 window):");
            for (var s = 0; s < Stations; s++)
            {
                var i = Mathf.Clamp(Mathf.RoundToInt(s / (float)(Stations - 1) * (points.Count - 1)), 0, points.Count - 1);
                var t = Mathf.Clamp01((sourceY - points[i].SurfaceWorldY) / totalFall);
                text.Append(' ').Append(Mathf.Lerp(MinSpeed, MaxSpeed, t).ToString("F2"));
            }

            return text.Append('\n').ToString();
        }

        /// <summary>
        ///     The first controls of a reach: the fitted level against BOTH the ground under it and the clamp's own floor.
        /// </summary>
        /// <remarks>
        ///     Written for a measured defect: the rendered river was exhaustive-measured as 19.8% / 20.0% buried along its
        ///     EDGE lanes - which is the designed concealed band - but with every worst case clustered in one 30x60 m
        ///     patch at roughly (6159, 5815), which is the reach's own SOURCE, where the probe separately reports
        ///     worstGrade=0.64. This dump exists to say WHICH constraint binds there, because a level too low and terrain
        ///     too high need opposite fixes and look identical in the levels alone.
        ///     <para>
        ///     <c>aboveFloor</c> is the discriminator. Zero means the solve drove the level down onto its floor and
        ///     stopped, so the LEVEL is what binds; a positive value means the clamp had room and the level came from
        ///     somewhere else. <c>level-ground</c> then says whether water is currently under the ground there.
        ///     </para>
        ///     <para>
        ///     The ground column is read from the field the probe HOLDS, which is POST-carve - the probe has no pre-carve
        ///     snapshot. So it answers "is the water under the ground now", not "was it before the carve"; the carve's own
        ///     raise passes mean those can differ, and the column is labelled for what it is.
        ///     </para>
        /// </remarks>
        private static string DescribeSourceCascade(
            LandformField field, List<InlandWaterFootprintPlan.Point> points)
        {
            const int Count = 20;
            var limit = Mathf.Min(Count, points.Count);
            var text = new StringBuilder();
            text.Append("sourceCascade: first ").Append(limit)
                .Append(" controls of the first river run (ground is POST-carve)\n");
            // g0/gL/gR are the ground at the centre and one rendered half-width either side, so the BED DIG can be
            // separated from the BANK shape: bedY is surface - requested clearance, and a g0 far below bedY means the
            // carve dug past the bed it was asked for, while a g0 above bedY means the water is buried instead.
            text.Append("   i        centerXZ   levelY    floorY   groundY      gL      g0      gR      bedY   digPastBed  skipped   role\n");
            for (var i = 0; i < limit; i++)
            {
                var point = points[i];
                if (point == null)
                    continue;

                var ground = LandformFieldSampling.SampleBilinear(field, point.CenterXZ.x, point.CenterXZ.y);
                var floor = point.SurfaceFloorWorldY;

                // Cross-section sample either side, using the local tangent so the offsets are perpendicular to the
                // channel rather than to the world axes.
                Vector2 tangent;
                if (points.Count >= 3)
                {
                    var previous = points[Mathf.Max(0, i - 1)];
                    var next = points[Mathf.Min(points.Count - 1, i + 1)];
                    tangent = (next.CenterXZ - previous.CenterXZ).normalized;
                }
                else
                {
                    tangent = Vector2.right;
                }

                var normal = new Vector2(-tangent.y, tangent.x);
                var reach = Mathf.Max(1f, point.TargetWetHalfWidthMeters);
                var left = LandformFieldSampling.SampleBilinear(
                    field, point.CenterXZ.x + normal.x * reach, point.CenterXZ.y + normal.y * reach);
                var right = LandformFieldSampling.SampleBilinear(
                    field, point.CenterXZ.x - normal.x * reach, point.CenterXZ.y - normal.y * reach);
                var bedY = point.SurfaceWorldY - point.RequestedBedClearanceMeters;

                text.Append(i.ToString().PadLeft(4)).Append("  ")
                    .Append(point.CenterXZ.x.ToString("F0").PadLeft(7)).Append(',')
                    .Append(point.CenterXZ.y.ToString("F0").PadLeft(6)).Append("  ")
                    .Append(point.SurfaceWorldY.ToString("F2").PadLeft(8)).Append("  ")
                    .Append(FormatOptional(floor).PadLeft(8)).Append("  ")
                    .Append(ground.ToString("F2").PadLeft(8)).Append("  ")
                    .Append(left.ToString("F2").PadLeft(7)).Append("  ")
                    .Append(ground.ToString("F2").PadLeft(7)).Append("  ")
                    .Append(right.ToString("F2").PadLeft(7)).Append("  ")
                    .Append(bedY.ToString("F2").PadLeft(8)).Append("  ")
                    .Append((bedY - ground).ToString("F2").PadLeft(10))
                    .Append("  ").Append(point.CarveSkipped ? "SKIPPED" : "-")
                    .Append(point.InOceanOverlap ? " OCEAN" : "")
                    .Append("  ").Append(point.Role)
                    .Append('\n');
            }

            return text.ToString();
        }

        private static string FormatOptional(float value) =>
            float.IsNaN(value) || float.IsInfinity(value) ? "n/a" : value.ToString("F2");

        /// <summary>
        ///     How close the routed controls come to each kind of HARD exclusion: a pad core cell, and terrain above
        ///     the water ceiling. Re-derived here rather than read from the router, so the probe cannot agree with the
        ///     router by construction.
        /// </summary>
        private static void AppendObstacleClearance(
            StringBuilder text, HydrologyPlan plan, LandformField field, HydrologyProfile profile)
        {
            text.Append("\n--- obstacle clearance ---\n");
            var ceiling = profile.SeaLevelWorldY + profile.MaxWaterSurfaceElevationAboveSeaMeters;
            var rivers = plan.Rivers ?? Array.Empty<RiverPolyline>();
            var sweptRadius = profile.RiverWidthMeters * 0.5f + profile.CarveShoulderWidthMeters;
            var bestPad = float.MaxValue;
            var bestPadXZ = Vector2.zero;
            var bestBarrier = float.MaxValue;
            var bestBarrierXZ = Vector2.zero;
            var padsInsideRibbon = 0;
            var barriersInsideRibbon = 0;
            var bestIndex = -1;
            var bestRiver = -1;
            var visited = 0;
            var trimmed = false;

            for (var r = 0; r < rivers.Length; r++)
            {
                var points = rivers[r]?.PointsXZ;
                for (var i = 0; points != null && i < points.Length; i++)
                {
                    if (visited >= MaxControlSamples)
                    {
                        trimmed = true;
                        break;
                    }

                    visited++;
                    NearestExclusionSplit(plan, field, ceiling, points[i], out var pad, out var barrier);
                    if (pad < sweptRadius - profile.CellSizeMeters)
                        padsInsideRibbon++;
                    if (barrier < sweptRadius - profile.CellSizeMeters)
                        barriersInsideRibbon++;

                    if (pad < bestPad)
                    {
                        bestPad = pad;
                        bestPadXZ = points[i];
                    }

                    if (barrier < bestBarrier)
                    {
                        bestBarrier = barrier;
                        bestBarrierXZ = points[i];
                        bestIndex = i;
                        bestRiver = r;
                    }
                }
            }

            text.Append("controlsVisited=").Append(visited)
                .Append(" trimmedByBudget=").Append(trimmed).Append('\n');
            text.Append("sweptRadiusMeters=").Append(sweptRadius.ToString("F2")).Append('\n');
            text.Append("padClearanceMeters=")
                .Append(Describe(bestPad)).Append(" atXZ=(")
                .Append(bestPadXZ.x.ToString("F1")).Append(',').Append(bestPadXZ.y.ToString("F1"))
                .Append(") controlsInsideRibbon=").Append(padsInsideRibbon)
                .Append(" verdict=").Append(Verdict(bestPad, sweptRadius, profile.CellSizeMeters)).Append('\n');
            text.Append("barrierClearanceMeters=")
                .Append(Describe(bestBarrier)).Append(" atRiver=").Append(bestRiver)
                .Append(" atControl=").Append(bestIndex)
                .Append(" atXZ=(").Append(bestBarrierXZ.x.ToString("F1")).Append(',')
                .Append(bestBarrierXZ.y.ToString("F1"))
                .Append(") controlsInsideRibbon=").Append(barriersInsideRibbon)
                .Append(" verdict=").Append(Verdict(bestBarrier, sweptRadius, profile.CellSizeMeters)).Append('\n');
            text.Append("minClearanceBreakdown=")
                .Append(NearestExclusion(plan, field, profile, bestBarrierXZ))
                .Append(" (pad/cliff distances at the narrowest barrier control)\n");
           

            // The cliff guard's own check, re-derived: a source standing in a slot canyon means the relief
            // exclusion never fired, and that is the difference between a route and a route along a wall.
            text.Append("sourceLocalReliefMeters=").Append(MeasureRelief(field, Rivers(rivers))).Append('\n');
        }

        private static Vector2 Rivers(RiverPolyline[] rivers) =>
            rivers != null && rivers.Length > 0 && rivers[0]?.PointsXZ != null && rivers[0].PointsXZ.Length > 0
                ? rivers[0].PointsXZ[0]
                : Vector2.zero;

        /// <summary>
        ///     Height spread across the 5x5 neighbourhood of the cell containing <paramref name="worldXZ" /> - the
        ///     same window the router's cliff guard uses.
        /// </summary>
        private static string MeasureRelief(LandformField field, Vector2 worldXZ)
        {
            const int Window = 2;
            var cx = Mathf.FloorToInt((worldXZ.x - field.OriginXZ.x) / field.CellSize);
            var cz = Mathf.FloorToInt((worldXZ.y - field.OriginXZ.y) / field.CellSize);
            var min = float.MaxValue;
            var max = float.MinValue;
            for (var dz = -Window; dz <= Window; dz++)
            {
                for (var dx = -Window; dx <= Window; dx++)
                {
                    var x = cx + dx;
                    var z = cz + dz;
                    if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                        continue;
                    var y = field.WorldHeights[field.Index(x, z)];
                    if (y < min) min = y;
                    if (y > max) max = y;
                }
            }

            return max > min ? (max - min).ToString("F1") : "0.0";
        }

        /// <summary>
        ///     Metres from a control to the nearest cell of each kind of hard exclusion, searched to a fixed radius
        ///     and reported separately.
        /// </summary>
        /// <remarks>
        ///     PADS AND BARRIERS ARE NOT THE SAME CONTRACT, so they must not share one verdict. The router inflates
        ///     the pad core by the swept ribbon before searching (HydrologyRiverRouter.Masks.BuildHardMask), so a pad
        ///     can never be nearer than the ribbon radius and a violation there is a real routing bug. Terrain
        ///     barriers - ground over the ceiling, cliff-relief ground and the mountain edge bands - are added to the
        ///     same wall UN-INFLATED, so the search may legally walk one cell away from a mountain edge while the
        ///     44 m ribbon overlaps it. The two numbers name different defects and one aggregate minimum names
        ///     neither.
        /// </remarks>
        private static void NearestExclusionSplit(
            HydrologyPlan plan,
            LandformField field,
            float ceiling,
            Vector2 worldXZ,
            out float padMeters,
            out float barrierMeters)
        {
            padMeters = float.MaxValue;
            barrierMeters = float.MaxValue;
            var pads = plan.PadProtectionMask;
            const int Radius = 12;
            var cx = Mathf.FloorToInt((worldXZ.x - field.OriginXZ.x) / field.CellSize);
            var cz = Mathf.FloorToInt((worldXZ.y - field.OriginXZ.y) / field.CellSize);
            for (var dz = -Radius; dz <= Radius; dz++)
            {
                for (var dx = -Radius; dx <= Radius; dx++)
                {
                    var x = cx + dx;
                    var z = cz + dz;
                    if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                        continue;

                    var index = field.Index(x, z);
                    var distance = Vector2.Distance(worldXZ, field.CellCenterXZ(x, z));
                    if (pads != null && index < pads.Length && pads[index])
                        padMeters = Mathf.Min(padMeters, distance);
                    if (field.WorldHeights[index] > ceiling)
                        barrierMeters = Mathf.Min(barrierMeters, distance);
                }
            }
        }

        /// <summary>
        ///     The coarse field across the bed at up to three REPORTED failures, with the section the carve was asked
        ///     to dig.
        /// </summary>
        /// <remarks>
        ///     Separate from the sampled ladder because the failing control is the one place the answer is: a
        ///     shortfall is either the dig never reaching there, the surface sitting above the local ground, or the
        ///     bilinear kernel averaging in an undug neighbour. Those need opposite fixes and the reported sample
        ///     position is what tells them apart.
        /// </remarks>
        private static void AppendFailureProfiles(
            StringBuilder text, LandformField field, InlandWaterFootprintPlan footprint, HydrologyProfile profile)
        {
            text.Append("\n--- reported failure profiles ---\n");
            var issues = footprint?.Report?.Issues;
            if (issues == null || issues.Count == 0)
            {
                text.Append("(no reported issues)\n");
                return;
            }

            var dumped = 0;
            for (var i = 0; i < issues.Count && dumped < 3; i++)
            {
                var issue = issues[i];
                if (issue.Failure != InlandWaterFootprintFailure.BedClearance)
                    continue;
                if (!TryFindPoint(footprint.Features, issue.StableId, issue.PointIndex, out var point))
                    continue;

                dumped++;
                var section = RiverCrossSection.At(point, profile, field.CellSize, true);
                var normal = InlandWaterFootprintPlan.ResolveBankDirection(
                    FindFeature(footprint.Features, issue.StableId).Points, issue.PointIndex);

                text.Append("issue[").Append(dumped).Append("] ").Append(issue.Failure)
                    .Append(" control=").Append(issue.PointIndex)
                    .Append(" role=").Append(point.Role)
                    .Append(" measured=").Append(issue.MeasuredMeters.ToString("F2"))
                    .Append(" limit=").Append(issue.LimitMeters.ToString("F2"))
                    .Append(" at (").Append(point.CenterXZ.x.ToString("F0")).Append(',')
                    .Append(point.CenterXZ.y.ToString("F0")).Append(')')
                    .Append(" sampleAt (").Append(issue.HasSampleXZ ? issue.SampleXZ.x.ToString("F0") : "?")
                    .Append(',').Append(issue.HasSampleXZ ? issue.SampleXZ.y.ToString("F0") : "?").Append(")\n");
                text.Append("  surface=").Append(section.SurfaceWorldY.ToString("F2"))
                    .Append(" bedY=").Append(section.BedWorldY.ToString("F2"))
                    .Append(" clearance=").Append(point.RequestedBedClearanceMeters.ToString("F2"))
                    .Append(" bedR=").Append(section.BedRadius.ToString("F2"))
                    .Append(" excavatedR=").Append(point.DugBedHalfWidthMeters.ToString("F2"))
                    .Append(" designedInteriorR=").Append(point.BedHalfWidthMeters.ToString("F2"))
                    .Append(" shorelineR=").Append(section.ShorelineRadius.ToString("F2"))
                    .Append('\n');

                AppendLadder(text, field, point, normal, section);
            }

            if (dumped == 0)
                text.Append("(no bed-clearance issues)\n");
        }

        private static InlandWaterFootprintPlan.Feature FindFeature(
            System.Collections.Generic.IReadOnlyList<InlandWaterFootprintPlan.Feature> features, ulong stableId)
        {
            for (var f = 0; features != null && f < features.Count; f++)
            {
                if (features[f] != null && features[f].StableId == stableId)
                    return features[f];
            }

            return null;
        }

        private static bool TryFindPoint(
            System.Collections.Generic.IReadOnlyList<InlandWaterFootprintPlan.Feature> features,
            ulong stableId,
            int pointIndex,
            out InlandWaterFootprintPlan.Point point)
        {
            point = null;
            var feature = FindFeature(features, stableId);
            if (feature == null || pointIndex < 0 || pointIndex >= feature.Points.Count)
                return false;
            point = feature.Points[pointIndex];
            return true;
        }

        /// <summary>
        ///     Field height and clearance at TWO-metre steps either side of a failing control, bilinear AND
        ///     containing-cell.
        /// </summary>
        /// <remarks>
        ///     Fine on purpose. The one-cell ladder steps 15 m at a time and cannot show where the excavated bed
        ///     actually ENDS, which is the single fact that separates "the dig never reached here" from "the kernel
        ///     averaged in an undug neighbour". The containing-cell row is what tells the two apart: a cell dug to the
        ///     bed floor reads the bed even when the bilinear sample does not.
        /// </remarks>
        private static void AppendLadder(
            StringBuilder text,
            LandformField field,
            InlandWaterFootprintPlan.Point point,
            Vector2 normal,
            in RiverCrossSection section)
        {
            const int HalfSpanMeters = 20;
            text.Append("  offsetM:");
            for (var m = -HalfSpanMeters; m <= HalfSpanMeters; m += 2)
                text.Append(' ').Append(m);
            text.Append("\n  fieldY :");
            for (var m = -HalfSpanMeters; m <= HalfSpanMeters; m += 2)
            {
                var probe = point.CenterXZ + normal * m;
                text.Append(' ').Append(
                    LandformFieldSampling.SampleBilinear(field, probe.x, probe.y).ToString("F1"));
            }

            text.Append("\n  clear  :");
            for (var m = -HalfSpanMeters; m <= HalfSpanMeters; m += 2)
            {
                var probe = point.CenterXZ + normal * m;
                var y = LandformFieldSampling.SampleBilinear(field, probe.x, probe.y);
                text.Append(' ').Append((section.SurfaceWorldY - y).ToString("F1"));
            }

            text.Append("\n  cellY  :");
            for (var m = -HalfSpanMeters; m <= HalfSpanMeters; m += 2)
            {
                var probe = point.CenterXZ + normal * m;
                var x = Mathf.Clamp(
                    Mathf.FloorToInt((probe.x - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
                var z = Mathf.Clamp(
                    Mathf.FloorToInt((probe.y - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
                text.Append(' ').Append(field.WorldHeights[field.Index(x, z)].ToString("F1"));
            }

            text.Append('\n');
        }

        /// <summary>
        ///     The coarse field's own height across the bed at a few stations, next to what the cross-section asked for.
        /// </summary>
        /// <remarks>
        ///     This is the dump that answers "the gate says the bed is 0.3 m clear - what did the carve actually
        ///     produce". A bed narrower than one planning cell cannot be held by a bilinear kernel, so the ladder
        ///     shows whether the shortfall is a missed dig or a kernel blend with an undug neighbour.
        /// </remarks>
        private static void AppendBedProfile(
            StringBuilder text, LandformField field, InlandWaterFootprintPlan footprint, HydrologyProfile profile)
        {
            text.Append("\n--- coarse bed profile ---\n");
            var features = footprint?.Features;
            var stations = 0;

            for (var f = 0; features != null && f < features.Count; f++)
            {
                var feature = features[f];
                if (feature == null || !feature.IsRiver || feature.Points.Count < 2)
                    continue;

                // Every 40th control, so the dump spans the course rather than one reach.
                for (var i = 0; i < feature.Points.Count && stations < 6; i += 40)
                {
                    stations++;
                    var point = feature.Points[i];
                    var section = RiverCrossSection.At(point, profile, field.CellSize, true);
                    var heightmapSection = RiverCrossSection.At(point, profile, 1.953125f, true);
                    var normal = InlandWaterFootprintPlan.ResolveBankDirection(feature.Points, i);

                    text.Append("station[").Append(stations - 1).Append("] at (")
                        .Append(point.CenterXZ.x.ToString("F0")).Append(',')
                        .Append(point.CenterXZ.y.ToString("F0")).Append(") role=").Append(point.Role)
                        .Append('\n');
                    text.Append("  coarseRaster: surface=").Append(section.SurfaceWorldY.ToString("F2"))
                        .Append(" bedY=").Append(section.BedWorldY.ToString("F2"))
                        .Append(" clearance=").Append(point.RequestedBedClearanceMeters.ToString("F2"))
                        .Append(" bedR=").Append(section.BedRadius.ToString("F2"))
                        .Append(" shorelineR=").Append(section.ShorelineRadius.ToString("F2"))
                        .Append(" bankR=").Append(section.BankRadius.ToString("F2"))
                        .Append(" openingWidth=").Append((section.ShorelineRadius * 2f).ToString("F2"))
                        .Append('\n');
                    text.Append("  heightmap   : bedR=").Append(heightmapSection.BedRadius.ToString("F2"))
                        .Append(" bedFractionOfOpening=")
                        .Append((heightmapSection.BedRadius /
                                 Mathf.Max(0.01f, heightmapSection.ShorelineRadius)).ToString("F3"))
                        .Append(" outerBlend=")
                        .Append((heightmapSection.BankRadius - heightmapSection.ConcealedRadius).ToString("F2"))
                        .Append('\n');

                    text.Append("  offset:");
                    for (var k = -4; k <= 4; k++)
                        text.Append(' ').Append((k * field.CellSize).ToString("F0"));
                    text.Append("\n  fieldY:");
                    for (var k = -4; k <= 4; k++)
                    {
                        var probe = point.CenterXZ + normal * (k * field.CellSize);
                        var y = LandformFieldSampling.SampleBilinear(field, probe.x, probe.y);
                        text.Append(' ').Append(y.ToString("F1"));
                    }

                    text.Append("\n  clear :");
                    for (var k = -4; k <= 4; k++)
                    {
                        var probe = point.CenterXZ + normal * (k * field.CellSize);
                        var y = LandformFieldSampling.SampleBilinear(field, probe.x, probe.y);
                        text.Append(' ').Append((section.SurfaceWorldY - y).ToString("F1"));
                    }

                    text.Append('\n');
                }
            }

            if (stations == 0)
                text.Append("(no river features)\n");
        }

        /// <summary>
        ///     The terrain-delta ladder across the cross-section: the overlay's own change to the baked height at
        ///     the bed, at the opening edge, at the rendered edge and at the shoulder, plus beyond it.
        /// </summary>
        /// <remarks>
        ///     This is what proves the precision overlay is doing the work the coarse field cannot: the bed is cut
        ///     well below the coarse field, the change TAPERS to zero across the 24 m shoulder, and beyond the
        ///     shoulder the overlay has no opinion at all.
        /// </remarks>
        private static void AppendTerrainDeltas(
            StringBuilder text,
            LandformField field,
            InlandWaterFootprintPlan footprint,
            InlandWaterHeightmapOverlay overlay,
            HydrologyProfile profile)
        {
            text.Append("\n--- terrain delta ladder (overlay vs coarse field) ---\n");
            if (overlay == null)
            {
                text.Append("overlay=(none)\n");
                return;
            }

            text.Append("overlaySegments=").Append(overlay.SegmentCount)
                .Append(" overlayTiles=").Append(overlay.TileCount).Append('\n');

            var features = footprint?.Features;
            var stations = 0;
            var samples = 0;
            var trimmed = false;
            var bedMaxDrop = 0f;
            var bedWorstStation = -1;
            var bedWorstXZ = Vector2.zero;
            var bedWorstSurfaceY = 0f;
            var bedWorstCoarseY = 0f;
            var bedWorstCarveSkipped = false;
            var bedWorstOceanOverlap = false;
            var bedWorstRole = InlandWaterFootprintPlan.PointRole.None;
            var bedWorstSourceIndex = -1;
            var bedWorstPlanGroundY = 0f;
            var bedStationsOver5 = 0;
            var bedStationsOver15 = 0;
            var edgeMaxDelta = 0f;
            var shoulderMaxDelta = 0f;
            var beyondMaxDelta = 0f;
            var beyondMaxDeltaOutside = 0f;
            var beyondInEnvelope = 0;
            var beyondSamples = 0;
            var ignoreEnvelope = 0;
            var ignoreOutside = 0f;

            for (var f = 0; features != null && f < features.Count; f++)
            {
                var feature = features[f];
                if (feature == null || !feature.IsRiver || feature.Points.Count < 2)
                    continue;

                for (var i = 0; i < feature.Points.Count; i++)
                {
                    if (stations >= MaxOverlayStations)
                    {
                        trimmed = true;
                        break;
                    }

                    stations++;
                    var point = feature.Points[i];
                    var section = RiverCrossSection.At(point, profile, field.CellSize, true);
                    var normal = InlandWaterFootprintPlan.ResolveBankDirection(feature.Points, i);

                    // The first three bands are SUPPOSED to be in the envelope, so they do not feed the
                    // beyond-shoulder check; only the outermost band does.
                    // PER STATION, SO THE MAXIMUM CAN BE ATTRIBUTED. A bare maximum cannot tell a single hard station
                    // on a long course from a systematic regression, and those need opposite responses - so the worst
                    // station is recorded with its position, and the count of stations past two thresholds is kept.
                    var stationBedDrop = 0f;
                    samples += MeasureLadder(
                        field, overlay, point.CenterXZ, normal, section, 0f,
                        ref stationBedDrop, ref ignoreOutside, ref ignoreEnvelope);
                    if (stationBedDrop > bedMaxDrop)
                    {
                        bedMaxDrop = stationBedDrop;
                        bedWorstStation = i;
                        bedWorstXZ = point.CenterXZ;
                        // WHAT THE DEEP CUT IS MADE OF, because `bedDugMaxMeters` alone cannot say. The overlay's
                        // target is the cross-section's bed level, so `surface` against the coarse ground at the SAME
                        // spot separates the two possible causes: a level solved far below its ground (a level
                        // problem) from ground far above the level (a terrain problem). Without these two numbers the
                        // reading is a magnitude with no attribution.
                        bedWorstSurfaceY = point.SurfaceWorldY;
                        bedWorstCoarseY = LandformFieldSampling.SampleBilinear(
                            field, point.CenterXZ.x, point.CenterXZ.y);
                        // AND WHICH FLAG OWNS ITS LEVEL. `CarveSkipped` means the plan classed this cell as ocean or
                        // lake, so the carve leaves it alone; `InOceanOverlap` is the router's ribbon-into-the-sea
                        // marker, which pins the level to sea level. They are INDEPENDENT flags and only one of them
                        // can explain a level pinned near sea level over 138 m of ground.
                        bedWorstCarveSkipped = point.CarveSkipped;
                        bedWorstOceanOverlap = point.InOceanOverlap;
                        // AND WHOSE CONTROL IT IS. A level that is not terrain-following has to have been set by
                        // something other than the solve, and the candidates are named by these three: an INSERTED
                        // control was created by repair AFTER `SolveRiverElevations` and never saw a base level, a
                        // SourceIndex outside the routed course says the same thing, and the plan-side centreline
                        // ground says whether the solve even saw the ground a bilinear read reports.
                        bedWorstRole = point.Role;
                        bedWorstSourceIndex = point.SourceIndex;
                        bedWorstPlanGroundY = PlanCentrelineGround(field, point.CenterXZ);
                    }

                    if (stationBedDrop > 5f)
                        bedStationsOver5++;
                    if (stationBedDrop > 15f)
                        bedStationsOver15++;
                    samples += MeasureLadder(
                        field, overlay, point.CenterXZ, normal, section, section.ShorelineRadius,
                        ref edgeMaxDelta, ref ignoreOutside, ref ignoreEnvelope);
                    samples += MeasureLadder(
                        field, overlay, point.CenterXZ, normal, section, section.BankRadius - 1f,
                        ref shoulderMaxDelta, ref ignoreOutside, ref ignoreEnvelope);
                    beyondSamples += MeasureLadder(
                        field, overlay, point.CenterXZ, normal, section,
                        section.BankRadius + field.CellSize * 4f,
                        ref beyondMaxDelta, ref beyondMaxDeltaOutside, ref beyondInEnvelope);
                }
            }

            text.Append("stations=").Append(stations).Append(" samples=").Append(samples)
                .Append(" trimmedByBudget=").Append(trimmed).Append('\n');
            text.Append("bedDugMaxMeters=").Append(bedMaxDrop.ToString("F2"))
                .Append(" at station=").Append(bedWorstStation)
                .Append(" xz=(").Append(bedWorstXZ.x.ToString("F0")).Append(',')
                .Append(bedWorstXZ.y.ToString("F0")).Append(')')
                .Append(" stationsOver5m=").Append(bedStationsOver5)
                .Append(" stationsOver15m=").Append(bedStationsOver15)
                .Append(" of ").Append(stations)
                .Append(" (positive means the overlay cut the bed below the coarse field)")
                .Append('\n');
            text.Append("bedWorstSurfaceY=").Append(bedWorstSurfaceY.ToString("F2"))
                .Append(" bedWorstCoarseGroundY=").Append(bedWorstCoarseY.ToString("F2"))
                .Append(" surfaceMinusGround=").Append((bedWorstSurfaceY - bedWorstCoarseY).ToString("F2"))
                .Append(" carveSkipped=").Append(bedWorstCarveSkipped)
                .Append(" oceanOverlap=").Append(bedWorstOceanOverlap)
                .Append(" role=").Append(bedWorstRole)
                .Append(" sourceIndex=").Append(bedWorstSourceIndex)
                .Append(" planCentrelineGround=").Append(bedWorstPlanGroundY.ToString("F2"))
                .Append(" (a level FAR below its ground is a level problem; ground far above the level is a\n")
                .Append("     terrain problem, and the two need opposite fixes)\n");
            text.Append("atOpeningEdgeMaxDeltaMeters=").Append(edgeMaxDelta.ToString("F2")).Append('\n');
            text.Append("atShoulderEdgeMaxDeltaMeters=").Append(shoulderMaxDelta.ToString("F2"))
                .Append(" (must taper toward 0)\n");
            text.Append("beyondShoulderMaxDeltaMeters=").Append(beyondMaxDelta.ToString("F4"))
                .Append(" samples=").Append(beyondSamples)
                .Append(" stillInSomeEnvelope=").Append(beyondInEnvelope)
                .Append('\n');
            text.Append("beyondShoulderMaxDeltaOutsideEnvelopeMeters=").Append(beyondMaxDeltaOutside.ToString("F4"))
                .Append(" outsideEnvelopeUntouched=")
                .Append(beyondMaxDeltaOutside <= 0.01f ? "OK" : "OVER-REACH")
                .Append('\n');
            text.Append("note=beyondShoulderMaxDelta counts EVERY sample at shoulder plus four cells, including ones\n")
                .Append("     a NEIGHBOURING station's trench legitimately reaches. The OUTSIDE-ENVELOPE line is the\n")
                .Append("     one to judge: those samples are past every segment's influence, so any cut there is\n")
                .Append("     over-reach and zero is the only correct value.\n");
        }

        private static string Describe(float meters) =>
            meters == float.MaxValue ? "n/a (none within the search radius)" : meters.ToString("F2");

        /// <summary>
        ///     One cell of slack, because the distance is measured to a CELL CENTRE: a control standing on the far
        ///     corner of a cell cleared to the ribbon radius is legitimately one cell short of it in the Euclidean
        ///     measure the search works in.
        /// </summary>
        private static string Verdict(float meters, float sweptRadius, float cellSize) =>
            meters == float.MaxValue || meters > sweptRadius - cellSize ? "OK" : "VIOLATION";

        /// <summary>
        ///     The plan's own <c>SampleCenterlineGround</c>, reproduced because that method is private.
        /// </summary>
        /// <remarks>
        ///     The question it answers is whether the PLAN saw the ground a bilinear read at the same position
        ///     reports. If this returns ~138 m while the control's level is 10 m, then the level did not come from the
        ///     solve at all, and `role` / `sourceIndex` say who set it instead.
        /// </remarks>
        private static float PlanCentrelineGround(LandformField field, Vector2 centerXZ)
        {
            var radius = field.CellSize * 0.5f;
            var minY = float.MaxValue;
            var minX = Mathf.FloorToInt((centerXZ.x - radius - field.OriginXZ.x) / field.CellSize);
            var maxX = Mathf.CeilToInt((centerXZ.x + radius - field.OriginXZ.x) / field.CellSize);
            var minZ = Mathf.FloorToInt((centerXZ.y - radius - field.OriginXZ.y) / field.CellSize);
            var maxZ = Mathf.CeilToInt((centerXZ.y + radius - field.OriginXZ.y) / field.CellSize);
            var radiusSq = radius * radius;

            for (var z = minZ; z <= maxZ; z++)
            {
                if (z < 0 || z >= field.Height)
                    continue;
                for (var x = minX; x <= maxX; x++)
                {
                    if (x < 0 || x >= field.Width)
                        continue;
                    var cell = field.CellCenterXZ(x, z);
                    if ((cell - centerXZ).sqrMagnitude > radiusSq)
                        continue;
                    var y = field.WorldHeights[z * field.Width + x];
                    if (y < minY)
                        minY = y;
                }
            }

            var center = LandformFieldSampling.SampleBilinear(field, centerXZ.x, centerXZ.y);
            return minY == float.MaxValue ? center : Mathf.Max(minY, center - field.CellSize);
        }

        private static int MeasureLadder(
            LandformField field,
            InlandWaterHeightmapOverlay overlay,
            Vector2 centerXZ,
            Vector2 normal,
            in RiverCrossSection section,
            float offsetMeters,
            ref float worst,
            ref float worstOutsideEnvelope,
            ref int inEnvelopeCount)
        {
            var count = 0;
            for (var side = -1; side <= 1; side += 2)
            {
                var probe = centerXZ + normal * (offsetMeters * side);
                var coarse = LandformFieldSampling.SampleBilinear(field, probe.x, probe.y);
                var overlaid = overlay.Resolve(probe.x, probe.y, coarse, out var inEnvelope);
                var delta = coarse - overlaid;
                if (inEnvelope)
                {
                    inEnvelopeCount++;
                }
                else if (delta > worstOutsideEnvelope)
                {
                    // ONLY a sample no segment's envelope reached is evidence of over-reach, so the verdict below
                    // has to be taken from this accumulator and not from the worst delta overall.
                    worstOutsideEnvelope = delta;
                }

                if (delta > worst)
                    worst = delta;
                count++;
            }

            return count;
        }

        /// <summary>
        ///     The mouth's OWN connection: the terminal control must sit in the ocean mask, and the ground there must
        ///     be at the sea's level rather than a raised bank across the meeting.
        /// </summary>
        private static void AppendOceanOverlap(
            StringBuilder text, HydrologyPlan plan, LandformField field, HydrologyProfile profile)
        {
            text.Append("\n--- ocean overlap ---\n");
            var rivers = plan.Rivers ?? Array.Empty<RiverPolyline>();
            var withOverlap = 0;
            var mouthInOcean = 0;
            var worstBankAboveSea = 0f;

            for (var r = 0; r < rivers.Length; r++)
            {
                var river = rivers[r];
                if (river?.PointsXZ == null || river.PointsXZ.Length < 2)
                    continue;

                var last = river.PointsXZ.Length - 1;
                var overlap = river.PointsXZ[last];
                var hasOverlap = river.InOceanAtPoint != null &&
                                 last < river.InOceanAtPoint.Length &&
                                 river.InOceanAtPoint[last];
                if (hasOverlap)
                    withOverlap++;

                if (IsOceanAt(plan, overlap))
                    mouthInOcean++;
                else
                    continue;

                // A bank standing above the sea AT the overlap is the wall the suppressed concealed bank exists to
                // prevent, so the ground there is the number worth reporting. BOTH the bilinear sample and the
                // containing CELL, because they answer different questions: the sample blends four cells and can read
                // a bank that is not there, while the cell is what the carve actually wrote. The plan's own depth is
                // the third opinion - the carve's record of how deep it believes the water is at that cell.
                var ground = LandformFieldSampling.SampleBilinear(field, overlap.x, overlap.y);
                var cell = ResolveCell(field, overlap);
                var cellY = field.WorldHeights[field.Index(cell.x, cell.y)];
                var plannedDepth = ResolveDepth(plan, cell);
                worstBankAboveSea = Mathf.Max(worstBankAboveSea, cellY - profile.SeaLevelWorldY);
                text.Append("  overlap bilinear=").Append(ground.ToString("F2"))
                    .Append(" cell=").Append(cellY.ToString("F2"))
                    .Append(" plannedDepth=").Append(plannedDepth.ToString("F2"))
                    .Append(" cellAt=(").Append(cell.x).Append(',').Append(cell.y).Append(")\n");
            }

            text.Append("rivers=").Append(rivers.Length)
                .Append(" withOceanOverlapControl=").Append(withOverlap)
                .Append(" overlapCellInOceanMask=").Append(mouthInOcean).Append('\n');
            text.Append("worstOverlapGroundAboveSeaLevel=").Append(worstBankAboveSea.ToString("F2"))
                .Append(" bankSuppressedAtMouth=")
                .Append(worstBankAboveSea <= 1f ? "OK" : "BANK STANDS ABOVE THE SEA").Append('\n');
        }

        private static bool IsOceanAt(HydrologyPlan plan, Vector2 worldXZ)
        {
            if (plan?.WaterClass == null)
                return false;
            var cell = ResolveCell(plan, worldXZ);
            if (cell.x < 0 || cell.y < 0 || cell.x >= plan.Width || cell.y >= plan.Height)
                return false;
            return plan.WaterClass[plan.Index(cell.x, cell.y)] == WorldWaterClass.Ocean;
        }

        private static Vector2Int ResolveCell(LandformField field, Vector2 worldXZ) => new(
            Mathf.FloorToInt((worldXZ.x - field.OriginXZ.x) / field.CellSize),
            Mathf.FloorToInt((worldXZ.y - field.OriginXZ.y) / field.CellSize));

        private static Vector2Int ResolveCell(HydrologyPlan plan, Vector2 worldXZ) => new(
            Mathf.FloorToInt((worldXZ.x - plan.OriginXZ.x) / plan.CellSizeMeters),
            Mathf.FloorToInt((worldXZ.y - plan.OriginXZ.y) / plan.CellSizeMeters));

        /// <summary>The plan's own recorded water depth at a cell, or 0 when it holds none.</summary>
        private static float ResolveDepth(HydrologyPlan plan, Vector2Int cell)
        {
            if (plan?.DepthMeters == null)
                return 0f;
            if (cell.x < 0 || cell.y < 0 || cell.x >= plan.Width || cell.y >= plan.Height)
                return 0f;
            return plan.DepthMeters[plan.Index(cell.x, cell.y)];
        }

        /// <summary>
        ///     Reads the ACTUAL baked Terrain heightmap at a few bed samples, which is the only evidence that the
        ///     overlay reached the terrain rather than only the planning field.
        /// </summary>
        private static void AppendTerrainReadback(
            StringBuilder text,
            WorldBuilderService service,
            HydrologyPlan plan,
            LandformField field,
            HydrologyProfile profile)
        {
            text.Append("\n--- baked terrain readback ---\n");
            var catalog = service.TileCatalog;
            var session = service.Session;
            if (catalog == null)
            {
                text.Append("skipped: no tile catalog or session\n");
                return;
            }

            var rivers = plan.Rivers ?? Array.Empty<RiverPolyline>();
            var reads = 0;
            var insideTolerance = 0;
            var worstError = 0f;
            var worstErrorLogged = 0f;
            string worstDetail = null;
            var trimmed = false;

            for (var r = 0; r < rivers.Length && !trimmed; r++)
            {
                var points = rivers[r]?.PointsXZ;
                for (var i = 0; points != null && i < points.Length; i += 12)
                {
                    if (reads >= MaxTerrainReads)
                    {
                        trimmed = true;
                        break;
                    }

                    reads++;
                    var probe = points[i];
                    var coarse = LandformFieldSampling.SampleBilinear(field, probe.x, probe.y);
                    var expected = service.Artifacts.InlandWaterOverlay != null
                        ? service.Artifacts.InlandWaterOverlay.Resolve(probe.x, probe.y, coarse)
                        : coarse;
                    var actual = ReadTerrainWorldY(catalog, session, probe);
                    if (float.IsNaN(actual))
                        continue;

                    var error = Mathf.Abs(actual - expected);
                    worstError = Mathf.Max(worstError, error);
                    if (error <= 1.0f)
                        insideTolerance++;
                    if (error > worstErrorLogged)
                    {
                        worstErrorLogged = error;
                        worstDetail = DescribeTerrainReadback(catalog, session, probe, coarse, expected, actual);
                    }
                }
            }

            text.Append("terrainReads=").Append(reads).Append(" trimmedByBudget=").Append(trimmed).Append('\n');
            text.Append("withinOneMeterOfExpected=").Append(insideTolerance).Append('/').Append(reads).Append('\n');
            text.Append("worstErrorMeters=").Append(worstError.ToString("F2")).Append('\n');
            text.Append("worstDetail=").Append(worstDetail ?? "(none)").Append('\n');
            text.Append("note=heightmap sample spacing is ~1.95 m and vertical quantisation is 3.125 m/unit, so a\n")
                .Append("     sub-metre cross-section is expected to land within about one sample of the target.\n");
        }

        /// <summary>
        ///     Every input of a terrain readback, for the worst one.
        /// </summary>
        /// <remarks>
        ///     The metric once reported a 1.5 million metre error and said nothing about why. A number that big cannot
        ///     come from the terrain, so the answer is always in the ARITHMETIC - which tile was picked, what the
        ///     terrain's own transform and size were, and what the normalized height actually read. Printing those
        ///     costs one probe run and replaces guessing at an unrunnable metric.
        /// </remarks>
        private static string DescribeTerrainReadback(
            WorldTileCatalog catalog,
            WorldMapSession session,
            Vector2 worldXZ,
            float coarse,
            float expected,
            float actual)
        {
            var tileSize = Mathf.Max(1f, session.TileSizeMeters);
            var origin = session.WorldOriginXZ;
            var coord = new WorldTileCoord(
                Mathf.FloorToInt((worldXZ.x - origin.x) / tileSize),
                Mathf.FloorToInt((worldXZ.y - origin.y) / tileSize));
            if (!catalog.TryGetTile(coord, out var info) ||
                !WorldTileInfoUtility.TryGetLiveTerrain(info, out var terrain) ||
                terrain?.terrainData == null)
                return "tile=" + coord.X + "," + coord.Z + " terrain=missing";

            var data = terrain.terrainData;
            var position = terrain.transform.position;
            var res = data.heightmapResolution;
            var u = Mathf.Clamp01((worldXZ.x - position.x) / data.size.x);
            var v = Mathf.Clamp01((worldXZ.y - position.z) / data.size.z);
            var hx = Mathf.Clamp(Mathf.RoundToInt(u * (res - 1)), 0, res - 1);
            var hy = Mathf.Clamp(Mathf.RoundToInt(v * (res - 1)), 0, res - 1);
            return "tile=" + coord.X + "," + coord.Z +
                   " at=" + worldXZ.x.ToString("F0") + "," + worldXZ.y.ToString("F0") +
                   " terrainPos=" + position.x.ToString("F0") + "," + position.y.ToString("F1") + "," +
                   position.z.ToString("F0") +
                   " size=" + data.size.x.ToString("F0") + "," + data.size.y.ToString("F0") + "," +
                   data.size.z.ToString("F0") +
                   " res=" + res +
                   " uvh=" + u.ToString("F4") + "/" + v.ToString("F4") + "/" +
                   data.GetHeight(hx, hy).ToString("F4") +
                   " coarse=" + coarse.ToString("F2") +
                   " expected=" + expected.ToString("F2") +
                   " actual=" + actual.ToString("F2");
        }

        private static float ReadTerrainWorldY(
            WorldTileCatalog catalog, WorldMapSession session, Vector2 worldXZ)
        {
            var tileSize = Mathf.Max(1f, session.TileSizeMeters);
            var origin = session.WorldOriginXZ;
            var coord = new WorldTileCoord(
                Mathf.FloorToInt((worldXZ.x - origin.x) / tileSize),
                Mathf.FloorToInt((worldXZ.y - origin.y) / tileSize));
            if (!catalog.TryGetTile(coord, out var info) ||
                !WorldTileInfoUtility.TryGetLiveTerrain(info, out var terrain) ||
                terrain?.terrainData == null)
                return float.NaN;

            var data = terrain.terrainData;
            var position = terrain.transform.position;
            var res = data.heightmapResolution;
            if (res < 2)
                return float.NaN;

            var u = Mathf.Clamp01((worldXZ.x - position.x) / data.size.x);
            var v = Mathf.Clamp01((worldXZ.y - position.z) / data.size.z);
            var x = Mathf.Clamp(Mathf.RoundToInt(u * (res - 1)), 0, res - 1);
            var y = Mathf.Clamp(Mathf.RoundToInt(v * (res - 1)), 0, res - 1);

            // `TerrainData.GetHeight` ALREADY RETURNS METRES. It is the normalized heightmap value multiplied by
            // `size.y`, which is exactly what the world Y needs on top of the terrain's own base position.
            // Multiplying by `size.y` a second time is what made this metric report a 1 551 379 m error for a
            // 1000 m terrain: 969.7369 m of local height became 1 551 379 m once the 1600 m vertical size was
            // applied twice, and the terrain's -200 m base position hid the tell. The comparison value
            // (`expected`, from the overlay resampled over the coarse field) is in metres too, so the two only
            // become comparable once this returns metres.
            return position.y + data.GetHeight(x, y);
        }

        private static void Write(string report)
        {
            var path = ReportPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.WriteAllText(path, report);
            Debug.Log("[RiverWaterLiveProbe] wrote " + path);
        }
    }
}
