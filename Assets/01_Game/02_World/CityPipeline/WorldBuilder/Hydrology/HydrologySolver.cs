using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Builds a <see cref="HydrologyPlan" /> from a ROUTED water course: a whole-course search from an inland
    ///     source to the ocean that respects city pads and mountains as hard exclusions.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THIS REPLACES THE DIAGONAL PLACEHOLDER. The old fallback emitted a straight line between two opposite
    ///     map corners, widened its middle third into a "lake", and then rerouted pad-obstructed spans one at a
    ///     time. It had no destination, so it could not descend to a coast it did not happen to end on, and it
    ///     recorded an ocean mouth on dry ground. The course is now searched for, once, against the landform.
    ///     </para>
    ///     <para>
    ///     NOTHING HERE INVENTS GEOMETRY BEYOND THE ROUTE. Every number that matters - source, mouth, length,
    ///     grade, obstacle clearance, width - is REPORTED rather than configured, and a course that cannot reach
    ///     the sea is omitted with a diagnostic instead of shipped as a river that stops in a field.
    ///     </para>
    /// </remarks>
    public static partial class HydrologySolver
    {
        /// <summary>Ceiling on routed authored courses, so a source object with many splines cannot stall a build.</summary>
        private const int MaxAuthoredCourses = 8;

        /// <summary>Stable id of the invented course, kept from the placeholder so root names survive rebuilds.</summary>
        private const ulong InventedRiverStableId = 0x4155544852454452UL;

        public static HydrologyPlan Solve(
            LandformField field,
            HydrologyProfile profile,
            LandformProfile landformProfile,
            WorldMapSession session,
            IReadOnlyList<CityFlattenPad> cityPads = null,
            IWorldWaterSourceProvider waterSource = null)
        {
            if (field == null || profile == null)
                return new HydrologyPlan();

            var layout = WorldMapBoundaryLayout.Resolve(session, landformProfile);
            var oceanMask = BuildOceanMask(field, profile.SeaLevelWorldY, layout, landformProfile);

            // Pads are authoritative: the core (plateau + prune margin) is a hard wall. A core is reclaimed
            // land, so it is dropped from the ocean mask - a low coastal pad otherwise stays classified as sea
            // and is dug to the sea floor.
            var padCore = HydrologyPadProtection.BuildMask(
                field, cityPads, 0f, HydrologyPadProtection.PadFootprint.Core);
            HydrologyPadProtection.ClearMaskOnCore(oceanMask, padCore);

            var rejectedFeatures = new List<string>();
            var rivers = ResolveRivers(
                field, profile, layout, oceanMask, padCore, cityPads, waterSource, rejectedFeatures);

            var lakes = Array.Empty<LakeRecord>();
            var plan = new HydrologyPlan(
                field.Width,
                field.Height,
                field.CellSize,
                field.OriginXZ,
                rivers,
                lakes);

            RasterizeOcean(field, plan, oceanMask, profile.SeaLevelWorldY);
            RasterizeRivers(field, plan, rivers, profile, padCore);
            plan.SetPadProtectionMask(padCore);
            HydrologyDistanceField.Compute(plan);
            ReportTopologyIssues(rivers, plan.Lakes);
            LogSolveSummary(session, plan, padCore, rejectedFeatures);
            return plan;
        }

        /// <summary>
        ///     The AUTHORED rivers when a source is bound and yields any, otherwise one invented course.
        /// </summary>
        /// <remarks>
        ///     Both paths go through the SAME router. An authored course is not exempt from pad or mountain
        ///     protection: its valid controls are preserved because the search pays no lateral penalty on the
        ///     authored line, and only its obstructed spans move.
        /// </remarks>
        private static RiverPolyline[] ResolveRivers(
            LandformField field,
            HydrologyProfile profile,
            WorldMapBoundaryLayout layout,
            bool[] oceanMask,
            bool[] padCore,
            IReadOnlyList<CityFlattenPad> cityPads,
            IWorldWaterSourceProvider waterSource,
            List<string> rejectedFeatures)
        {
            var apron = HydrologyPadProtection.BuildMask(
                field, cityPads, profile.CityWaterSetbackMeters, HydrologyPadProtection.PadFootprint.Apron);
            var courses = waterSource?.BuildRiverCourses();
            var authored = AuthoredWaterSourceConverter.BuildRivers(courses, field, oceanMask, rejectedFeatures);
            if (authored.Length > 0)
            {
                var routed = RouteAuthored(
                    field, profile, layout, oceanMask, padCore, apron, authored, rejectedFeatures);
                if (routed.Length > 0)
                    return routed;
                rejectedFeatures?.Add("no authored course could be routed to the ocean; inventing one instead");
            }
            else
            {
                rejectedFeatures?.Add(waterSource == null
                    ? "no authored water source is bound; routing an invented course"
                    : "the bound water source authored no rivers; routing an invented course");
            }

            return RouteInvented(field, profile, layout, oceanMask, padCore, apron, rejectedFeatures);
        }

        private static RiverPolyline[] RouteAuthored(
            LandformField field,
            HydrologyProfile profile,
            WorldMapBoundaryLayout layout,
            bool[] oceanMask,
            bool[] padCore,
            bool[] apron,
            RiverPolyline[] authored,
            List<string> rejectedFeatures)
        {
            var rivers = new List<RiverPolyline>(authored.Length);
            var count = Mathf.Min(authored.Length, MaxAuthoredCourses);
            for (var i = 0; i < count; i++)
            {
                var source = authored[i];
                if (source?.PointsXZ == null || source.PointsXZ.Length < 2)
                    continue;
                if (TryRouteOne(
                        field, profile, layout, oceanMask, padCore, apron, source.PointsXZ,
                        source.StableId, source.RiverSystemStableId, source.Kind,
                        "authored source", out var routed, out var error))
                {
                    rivers.Add(routed);
                    continue;
                }

                rejectedFeatures?.Add("authored course " + source.StableId + " omitted (" + error + ")");
            }

            if (authored.Length > count)
            {
                rejectedFeatures?.Add(
                    "only the first " + count + " of " + authored.Length +
                    " authored courses were routed, to bound the solve");
            }

            return rivers.ToArray();
        }

        private static RiverPolyline[] RouteInvented(
            LandformField field,
            HydrologyProfile profile,
            WorldMapBoundaryLayout layout,
            bool[] oceanMask,
            bool[] padCore,
            bool[] apron,
            List<string> rejectedFeatures)
        {
            if (TryRouteOne(
                    field, profile, layout, oceanMask, padCore, apron, null,
                    InventedRiverStableId, InventedRiverStableId, RiverKind.MainStem,
                    "auto-selected high inland cell", out var routed, out var error))
                return new[] { routed };

            // A course that cannot reach the sea is OMITTED, not approximated. Shipping a river that stops in a
            // field is how the diagonal placeholder's dry-land mouth survived as long as it did.
            rejectedFeatures?.Add("no valid ocean route exists; the river was omitted (" + error + ")");
            RiverRouteDiagnosticsCache.Set(new RiverRouteDiagnostics
            {
                routed = false,
                renderedWidthMeters = profile.RiverWidthMeters,
                carveWidthMeters = profile.CarveOpeningWidthMeters,
                omissionReason = error
            });
            return Array.Empty<RiverPolyline>();
        }

        private static bool TryRouteOne(
            LandformField field,
            HydrologyProfile profile,
            WorldMapBoundaryLayout layout,
            bool[] oceanMask,
            bool[] padCore,
            bool[] apron,
            Vector2[] authoredCourse,
            ulong stableId,
            ulong systemStableId,
            RiverKind kind,
            string authoredSourceLabel,
            out RiverPolyline river,
            out string error)
        {
            river = null;
            var request = new RiverRouteRequest(
                field,
                profile,
                oceanMask,
                padCore,
                apron,
                authoredCourse,
                Mathf.Max(0.5f, profile.RiverWidthMeters * 0.5f),
                Mathf.Max(0f, profile.CarveShoulderWidthMeters),
                profile.SeaLevelWorldY,
                profile.SeaLevelWorldY + profile.MaxWaterSurfaceElevationAboveSeaMeters,
                layout);

            if (!HydrologyRiverRouter.TryRoute(request, out var route, out error))
                return false;

            river = BuildPolyline(route, profile, stableId, systemStableId, kind);
            if (river == null)
            {
                error = "the routed course produced no polyline";
                return false;
            }

            PublishDiagnostics(profile, route, river, authoredSourceLabel);
            return true;
        }

        /// <summary>
        ///     Wraps a routed course as a polyline at the profile's ONE authored width, and records the ocean
        ///     overlap controls the carve has to treat as sea.
        /// </summary>
        /// <remarks>
        ///     Width is uniform by construction rather than interpolated from authored data: the rendered ribbon is
        ///     a single radius with a multiplier of one, so a per-point width here could only disagree with it.
        /// </remarks>
        private static RiverPolyline BuildPolyline(
            in RiverRoute route,
            HydrologyProfile profile,
            ulong stableId,
            ulong systemStableId,
            RiverKind kind)
        {
            if (route.Points == null || route.Points.Length < 2)
                return null;

            var widths = new float[route.Points.Length];
            var depths = new float[route.Points.Length];
            for (var i = 0; i < widths.Length; i++)
            {
                widths[i] = profile.RiverWidthMeters;
                depths[i] = profile.MaxRiverDepthMeters;
            }

            return new RiverPolyline
            {
                StableId = stableId,
                RiverSystemStableId = systemStableId,
                Kind = kind,
                PointsXZ = route.Points,
                WidthMeters = widths,
                DepthMeters = depths,
                HasOceanMouth = route.HasOceanMouth,
                OceanMouthXZ = route.MouthXZ,
                InOceanAtPoint = route.InOcean ?? Array.Empty<bool>()
            };
        }

        private static void PublishDiagnostics(
            HydrologyProfile profile, in RiverRoute route, RiverPolyline river, string authoredSourceLabel)
        {
            var source = route.SourceDescription;
            if (!string.IsNullOrEmpty(authoredSourceLabel) && source == "authored source")
                source = authoredSourceLabel;

            RiverRouteDiagnosticsCache.Set(new RiverRouteDiagnostics
            {
                routed = true,
                source = source,
                mouth = route.MouthXZ.x.ToString("F0") + "," + route.MouthXZ.y.ToString("F0"),
                lengthMeters = route.LengthMeters,
                maxGrade = profile.MaxDownstreamGrade,
                minObstacleClearanceMeters = route.MinObstacleClearanceMeters,
                renderedWidthMeters = profile.RiverWidthMeters,
                carveWidthMeters = profile.CarveOpeningWidthMeters,
                controlCount = river.PointsXZ.Length,
                searchStatesExpanded = route.SearchStatesExpanded,
                sourceReliefMeters = route.SourceReliefMeters,
                spansRetainedUnsmoothed = route.SmoothedSpansRetainedUnsmoothed,
                omissionReason = string.Empty
            });
        }

        /// <summary>
        ///     Reports drainage-graph problems: duplicate or zero identities, missing parents and lakes, cycles,
        ///     and stems that reach no destination.
        /// </summary>
        /// <remarks>
        ///     REPORT-ONLY, deliberately. Every routed stem has an ocean mouth by construction, so an issue here
        ///     means the topology validator and the router disagree about what a mouth is, which is worth a warning
        ///     rather than a failed world.
        /// </remarks>
        private static void ReportTopologyIssues(RiverPolyline[] rivers, LakeRecord[] lakes)
        {
            var issues = HydrologyTopologyValidator.CollectIssues(rivers, lakes);
            if (issues.Count == 0)
                return;

            Debug.LogWarning(
                "[HydrologySolver] drainage graph has " + issues.Count + " issue(s): " +
                string.Join(" ", issues));
        }

        /// <summary>
        /// One-line solve summary: the routed water, the pad-protection footprint, and anything rejected.
        /// </summary>
        private static void LogSolveSummary(
            WorldMapSession session,
            HydrologyPlan plan,
            bool[] padCore,
            List<string> rejectedFeatures)
        {
            var rejected = rejectedFeatures != null && rejectedFeatures.Count > 0
                ? " rejected=[" + string.Join("; ", rejectedFeatures) + "]"
                : string.Empty;
            var length = 0f;
            for (var r = 0; r < plan.Rivers.Length; r++)
                length += RiverRoute.MeasureLength(plan.Rivers[r]?.PointsXZ);

            var route = RiverRouteDiagnosticsCache.Last;
            Debug.Log(
                $"[HydrologySolver] routed water: rivers={plan.Rivers.Length} lakes={plan.Lakes.Length} " +
                $"length={length:F0}m padCore={HydrologyPadProtection.CountBlocked(padCore)} " +
                $"source={route.source} mouth={route.mouth} minClearance={route.minObstacleClearanceMeters:F1}m " +
                $"rendered={route.renderedWidthMeters:F1}m carve={route.carveWidthMeters:F1}m" +
                $"{rejected} seed={session.Seed}");

            // A world with no inland water at all is a defect that used to pass as ok=True.
            if (plan.Rivers.Length == 0 && plan.Lakes.Length == 0)
            {
                Debug.LogWarning(
                    "[HydrologySolver] No inland water was produced (rivers=0 lakes=0). " +
                    "If a route was attempted, the omission reason is in the diagnostics above.");
            }
        }
    }
}
