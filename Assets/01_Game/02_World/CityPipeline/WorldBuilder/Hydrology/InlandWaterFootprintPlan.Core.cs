using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Ordered inland water geometry shared by terrain carving, Crest spline generation and road
    /// protection. One instance is built per hydrology plan so the rendered ribbon and the carved
    /// hole can never disagree about a channel's centre, surface or width.
    /// <para>
    /// Width contract: <see cref="Point.TargetWetWidthMeters"/> is the <b>full</b> wet span in
    /// metres. Crest renders <c>Spline.Radius * RadiusMultiplier</c>, therefore
    /// <see cref="ResolveRadiusMultiplier"/> is the only correct conversion.
    /// </para>
    /// </summary>
    public sealed partial class InlandWaterFootprintPlan
    {
        [Serializable]
        public sealed class Point
        {
            public Vector2 CenterXZ;
            public float SurfaceWorldY;

            /// <summary>Half of the desired wet waterline span in metres.</summary>
            public float TargetWetHalfWidthMeters;

            /// <summary>
            ///     The width this control was AUTHORED at, before any repair narrowed it.
            ///     <para>
            ///     The rendered ribbon is authored (one radius per water profile, RadiusMultiplier 1), so the
            ///     carve has to match the AUTHORED width or the water spreads over undug ground. The repair's
            ///     measured-width caps ratchet the target down across the bounded passes - each pass carves the
            ///     narrowed width and measures an even narrower one - measured on seed 1 taking a 20 m half-width
            ///     to 2.39 m, while the ribbon kept rendering 20 m. This is the floor that stops it.
            ///     </para>
            /// </summary>
            public float AuthoredWetHalfWidthMeters;

            /// <summary>
            ///     Half of the width this control asks Crest to RENDER, in metres. Zero on a control built before the
            ///     width contract, in which case the rendered datum falls back to
            ///     <see cref="TargetWetHalfWidthMeters" />.
            /// </summary>
            /// <remarks>
            ///     WRITE-ONCE, unlike <see cref="TargetWetHalfWidthMeters" />. That field is the fit's working datum
            ///     and repair narrows it - correctly, for a plan wider than the ground it was dug into. The RENDERED
            ///     width may not be narrowed that way: a generated river is drawn at one fixed radius with a
            ///     multiplier of one, so a shrunk datum would only make the footprint misreport what is on screen
            ///     and let the carve drift away from the ribbon.
            /// </remarks>
            public float RenderedWetHalfWidthMeters;

            public float BankShoulderMeters;
            public float RequestedBedClearanceMeters;

            /// <summary>
            ///     Half of the TERRAIN OPENING (the waterline) this control is carved to, in metres, or zero when
            ///     the control predates the width contract and the concealed band is resolved from the profile
            ///     instead.
            ///     <para>
            ///     THIS IS THE CARVE WIDTH, and it is deliberately narrower than
            ///     <see cref="TargetWetHalfWidthMeters" />. The two are separate data because they answer separate
            ///     questions - how wide the water is DRAWN, and how wide a hole is DUG - and the difference between
            ///     them is what conceals the ribbon's edge under rising ground. Deriving the opening from a fraction
            ///     of the rendered width instead, which is what this replaced, made it drift with every repair pass
            ///     and every retune.
            ///     </para>
            /// </summary>
            public float CarveOpeningHalfWidthMeters;

            /// <summary>
            /// Concealed edge band at this control point, measured inward from the rendered spline
            /// edge: terrain is raised above the water surface across this band so the Crest ribbon
            /// ends buried in land rather than in open air. Zero means "use the profile default".
            /// </summary>
            public float ConcealedEdgeMeters;

            /// <summary>
            /// Minimum height of raised perimeter terrain above the water surface at this control
            /// point. Zero means "use the profile default".
            /// </summary>
            public float BankFreeboardMeters;

            /// <summary>
            /// Interior bed radius: full clearance is held inside this radius and the underwater rise
            /// occupies the band between it and the shoreline. Resolved once at build time (with the
            /// shore blend capped to half the shoreline) so the carver and the validator cannot
            /// disagree, and so validation does not need the profile. Zero means "not yet resolved".
            /// </summary>
            public float BedHalfWidthMeters;

            /// <summary>
            ///     Radius the carve ACTUALLY excavated at this control, in metres, or zero when it was never
            ///     resolved.
            /// </summary>
            /// <remarks>
            ///     Distinct from <see cref="BedHalfWidthMeters" />, which is the DESIGNED interior radius. On a
            ///     planning grid the designed bed can be narrower than one cell, so the cross-section's own
            ///     rasterisation floor widens what is dug - a 10.7 m designed bed becomes a 15 m excavated one.
            ///     Recording the excavated radius is what lets the clearance gate tell "the carve did not dig" from
            ///     "this raster cannot measure it": a bilinear sample whose kernel reaches past the EXCAVATED radius
            ///     is blending with ground the carve was never asked to dig.
            /// </remarks>
            public float DugBedHalfWidthMeters;

            public bool IsJunction;
            public PointRole Role;

            /// <summary>
            /// Index of this point in the source <see cref="RiverPolyline.PointsXZ"/>. River features
            /// are reordered upstream-to-mouth, so the carver must map back through this instead of
            /// assuming list position matches the river's own arrays.
            /// </summary>
            public int SourceIndex;

            /// <summary>
            /// True when the river carver deliberately declines to dig this point's cell because the
            /// ocean or a lake already owns it (an ocean mouth, or a river reaching a lake). The bed
            /// there is provided by that other feature, so fit/validation must skip it instead of
            /// demanding a river bed that will never be carved.
            /// </summary>
            public bool CarveSkipped;

            /// <summary>
            ///     True when this control lies PAST the shoreline, inside the ocean: the router appends one rendered
            ///     half-width of course into the sea so the ribbon overlaps the ocean instead of stopping at it.
            ///     <para>
            ///     The carve tapers the bed into ocean bathymetry here and suppresses the concealed bank, because a
            ///     bank raised across the genuine meeting of river and sea is a wall standing in the water.
            ///     </para>
            /// </summary>
            public bool InOceanOverlap;

            /// <summary>Measured wet half-spans from the last <see cref="FitToCarvedField"/> pass.</summary>
            public float MeasuredLeftMeters;
            public float MeasuredRightMeters;

            public bool LeftBankMissing;
            public bool RightBankMissing;

            public float TargetWetWidthMeters => Mathf.Max(0f, TargetWetHalfWidthMeters * 2f);

            /// <summary>Half of the width this control asks Crest to RENDER, in metres.</summary>
            /// <remarks>
            ///     The explicit contract value when the control carries one, otherwise the fit's working datum, so a
            ///     control built before the contract still reports something honest.
            /// </remarks>
            public float ResolveRenderedHalfWidth() =>
                RenderedWetHalfWidthMeters > 0f
                    ? RenderedWetHalfWidthMeters
                    : Mathf.Max(0f, TargetWetHalfWidthMeters);

            /// <summary>Full rendered wet width, in metres - what Crest draws edge to edge.</summary>
            public float RenderedWetWidthMeters => ResolveRenderedHalfWidth() * 2f;

            /// <summary>
            ///     Full width of the carved terrain opening (the waterline), in metres. Falls back to the rendered
            ///     width when the control carries no explicit opening, so an un-migrated control still carves.
            /// </summary>
            public float CarveOpeningWidthMeters => CarveOpeningHalfWidthMeters > 0f
                ? CarveOpeningHalfWidthMeters * 2f
                : RenderedWetWidthMeters;

            /// <summary>
            ///     Concealed overlap per bank, in metres: the band of the rendered ribbon that lies over ground the
            ///     carve holds at or above the water. Derived, and zero when the opening is wider than the ribbon.
            /// </summary>
            public float ConcealedEdgeOverlapMeters =>
                Mathf.Max(0f, ResolveRenderedHalfWidth() - CarveOpeningHalfWidthMeters);

            public bool IsPinned => (Role & PinnedRoleMask) != 0;

            public bool HasMissingBank => LeftBankMissing || RightBankMissing;

            public Point Clone() => new()
            {
                CenterXZ = CenterXZ,
                SurfaceWorldY = SurfaceWorldY,
                TargetWetHalfWidthMeters = TargetWetHalfWidthMeters,
                AuthoredWetHalfWidthMeters = AuthoredWetHalfWidthMeters,
                RenderedWetHalfWidthMeters = RenderedWetHalfWidthMeters,
                BankShoulderMeters = BankShoulderMeters,
                RequestedBedClearanceMeters = RequestedBedClearanceMeters,
                CarveOpeningHalfWidthMeters = CarveOpeningHalfWidthMeters,
                ConcealedEdgeMeters = ConcealedEdgeMeters,
                BankFreeboardMeters = BankFreeboardMeters,
                BedHalfWidthMeters = BedHalfWidthMeters,
                DugBedHalfWidthMeters = DugBedHalfWidthMeters,
                IsJunction = IsJunction,
                Role = Role,
                SourceIndex = SourceIndex,
                CarveSkipped = CarveSkipped,
                InOceanOverlap = InOceanOverlap,
                MeasuredLeftMeters = MeasuredLeftMeters,
                MeasuredRightMeters = MeasuredRightMeters,
                LeftBankMissing = LeftBankMissing,
                RightBankMissing = RightBankMissing
            };

            public void ClearMeasurements()
            {
                MeasuredLeftMeters = 0f;
                MeasuredRightMeters = 0f;
                LeftBankMissing = false;
                RightBankMissing = false;
            }
        }

        private readonly List<Feature> _features = new();
        private readonly Dictionary<ulong, Feature> _byId = new();

        /// <summary>
        ///     Logical river id to its runs, in upstream-to-mouth order. A river split by city-pad protection has
        ///     several runs sharing one source id; this is the index the renderer needs, because
        ///     <see cref="_byId"/> can only ever hold one feature per id and therefore exposes a single fragment.
        /// </summary>
        private readonly Dictionary<ulong, List<Feature>> _runsBySourceRiver = new();

        public IReadOnlyList<Feature> Features => _features;

        /// <summary>
        ///     The runs of one logical river, in order. Empty when the id names no river run. Callers that render
        ///     or measure a whole river must use this rather than <see cref="TryGetFeature"/>, which returns one
        ///     arbitrary run.
        /// </summary>
        public bool TryGetRiverRuns(ulong sourceRiverStableId, out List<Feature> runs) =>
            _runsBySourceRiver.TryGetValue(sourceRiverStableId, out runs) && runs.Count > 0;

        /// <summary>Diagnostics from the most recent fit/validation pass.</summary>
        public InlandWaterFootprintReport Report { get; private set; } = new();

        /// <summary>
        /// Above this terrain height the river carver deliberately declines to dig (mountain
        /// runoff protection), so river points there are skipped instead of reported as failures.
        /// </summary>
        public float CarveCeilingWorldY { get; set; } = float.PositiveInfinity;

        /// <summary>
        /// Source hydrology, used to tell river-owned cells from ocean/lake cells. The ocean mask
        /// reaches a wide coastal strip, so a river's last points can overlap the ocean: the bed
        /// there is the ocean's, not the river's, and must not be validated as a river bank.
        /// </summary>
        public HydrologyPlan SourcePlan { get; private set; }

        /// <summary>
        /// True when the river carve owns this cell, i.e. it is neither ocean nor lake. Out-of-range
        /// points count as owned so map-edge and tile-seam cases are still validated.
        /// </summary>
        public bool IsCarveOwned(Vector2 worldXZ)
        {
            if (SourcePlan?.WaterClass == null)
                return true;
            var x = Mathf.FloorToInt((worldXZ.x - SourcePlan.OriginXZ.x) / SourcePlan.CellSizeMeters);
            var z = Mathf.FloorToInt((worldXZ.y - SourcePlan.OriginXZ.y) / SourcePlan.CellSizeMeters);
            if (x < 0 || z < 0 || x >= SourcePlan.Width || z >= SourcePlan.Height)
                return true;
            var waterClass = SourcePlan.WaterClass[SourcePlan.Index(x, z)];
            return waterClass != WorldWaterClass.Ocean && waterClass != WorldWaterClass.Lake;
        }

        /// <summary>
        /// True when this cell really is part of the lake basin. A lake's medial spine reaches the
        /// traced outline while the stamped basin is rasterised about a cell smaller, so clearance
        /// must only be judged on cells the lake flood actually owns.
        /// </summary>
        public bool IsLakeBedOwned(Vector2 worldXZ)
        {
            if (SourcePlan?.WaterClass == null)
                return true;
            var x = Mathf.FloorToInt((worldXZ.x - SourcePlan.OriginXZ.x) / SourcePlan.CellSizeMeters);
            var z = Mathf.FloorToInt((worldXZ.y - SourcePlan.OriginXZ.y) / SourcePlan.CellSizeMeters);
            if (x < 0 || z < 0 || x >= SourcePlan.Width || z >= SourcePlan.Height)
                return false;
            return SourcePlan.WaterClass[SourcePlan.Index(x, z)] == WorldWaterClass.Lake;
        }

        /// <summary>Feature lookup by stable id, for the Crest generators.</summary>
        public bool TryGetFeature(ulong stableId, out Feature feature) => _byId.TryGetValue(stableId, out feature);

        public static InlandWaterFootprintPlan Build(HydrologyPlan plan, HydrologyProfile profile) =>
            Build(plan, profile, InlandWaterFootprintOptions.Default);

        public static InlandWaterFootprintPlan Build(
            HydrologyPlan plan,
            HydrologyProfile profile,
            InlandWaterFootprintOptions options,
            LandformField field = null)
        {
            var result = new InlandWaterFootprintPlan();
            if (plan == null || profile == null)
                return result;

            result.SourcePlan = plan;
            AddRivers(result, plan, profile, field);
            AddLakes(result, plan, profile);
            result.ApplyAdaptiveControlPoints(options);
            result.ApplyProfileEdgeDefaults(profile);
            return result;
        }

        public bool TryGet(ulong stableId, out Feature feature) => _byId.TryGetValue(stableId, out feature);

        public bool TryGetRiverPointWidth(ulong riverId, int pointIndex, out float widthMeters)
        {
            widthMeters = 0f;
            if (!_byId.TryGetValue(riverId, out var feature) || feature.Kind != FeatureKind.River)
                return false;
            if (!feature.TryGetPointBySourceIndex(pointIndex, out var point))
                return false;
            widthMeters = point.TargetWetWidthMeters;
            return widthMeters > 0f;
        }

        /// <summary>Per-point bed clearance for a source river index, so the carve honours the plan.</summary>
        public bool TryGetRiverPointClearance(ulong riverId, int pointIndex, out float clearanceMeters)
        {
            clearanceMeters = 0f;
            if (!_byId.TryGetValue(riverId, out var feature) || feature.Kind != FeatureKind.River)
                return false;
            if (!feature.TryGetPointBySourceIndex(pointIndex, out var point))
                return false;
            clearanceMeters = Mathf.Max(0.25f, point.RequestedBedClearanceMeters);
            return true;
        }

        /// <summary>Converts a measured full wet span to Crest's authored multiplier.</summary>
        public static float ResolveRadiusMultiplier(float targetWetWidthMeters, float splineRadius)
        {
            return Mathf.Max(0.01f, targetWetWidthMeters / Mathf.Max(0.01f, splineRadius));
        }

        private static void AddRivers(
            InlandWaterFootprintPlan result,
            HydrologyPlan plan,
            HydrologyProfile profile,
            LandformField field)
        {
            if (plan.Rivers == null)
                return;
            for (var r = 0; r < plan.Rivers.Length; r++)
            {
                var river = plan.Rivers[r];
                if (river?.PointsXZ == null || river.PointsXZ.Length == 0)
                    continue;
                var feature = BuildRiverFeature(plan, river, profile, field);
                if (feature != null)
                    AddRiverRuns(result, plan, feature);
            }
        }

        /// <summary>
        /// Adds a river feature, split wherever its course enters city-pad protection.
        /// <para>
        /// Pad cores are carve-excluded, so no water is dug there - yet the ribbon was built straight
        /// across them, which drew a Crest spline over a town with no water beneath it. That is the
        /// "spline exists but there is no lake or river" artifact. Splitting the control polyline at the
        /// protected runs makes the rendered river stop exactly where the water stops: it ends at the city
        /// and resumes downstream, instead of crossing the town as a line over dry ground.
        /// </para>
        /// <para>
        /// This terminates runs deliberately in the feature's own geometry rather than masking cells during
        /// rasterisation, so the plan and the ribbon still agree on what exists. A run of fewer than two
        /// controls cannot build a ribbon, so it is dropped; the omission diagnostic path covers that.
        /// </para>
        /// </summary>
        private static void AddRiverRuns(
            InlandWaterFootprintPlan result,
            HydrologyPlan plan,
            Feature source)
        {
            var mask = plan.PadProtectionMask;
            if (mask == null || mask.Length == 0)
            {
                // No protection in play, so the river is a single run - but it is still registered as run 0 of
                // itself, so the source-to-runs index is populated on every path.
                AddRiverRun(result, source, source.Points, 0, 1);
                return;
            }

            // Collect first, then create: RunCount is part of a run's identity and is not known until the split
            // is complete.
            var runs = new List<List<Point>>();
            var run = new List<Point>();
            for (var i = 0; i <= source.Points.Count; i++)
            {
                var keep = i < source.Points.Count && !IsProtectedPoint(plan, mask, source.Points[i]);
                if (keep)
                {
                    run.Add(source.Points[i]);
                    continue;
                }

                if (run.Count >= 2)
                    runs.Add(new List<Point>(run));
                run.Clear();
            }

            for (var r = 0; r < runs.Count; r++)
                AddRiverRun(result, source, runs[r], r, runs.Count);
        }

        /// <summary>
        ///     Deterministic identity for one run of a logical river.
        ///     <para>
        ///     Run 0 deliberately KEEPS the source river's own id, so every existing lookup that addresses a river
        ///     by <c>RiverPolyline.StableId</c> keeps resolving to a real run. Later runs get a value derived only
        ///     from the source id and the run index - never from list position, which is what the old
        ///     <c>StableId ^= _features.Count + 1</c> collision fallback did, making a run's identity depend on how
        ///     many unrelated features happened to be built before it.
        ///     </para>
        /// </summary>
        internal static ulong DeriveRunStableId(ulong sourceStableId, int runIndex)
        {
            if (runIndex <= 0)
                return sourceStableId;

            var h = sourceStableId ^ (0x9E3779B97F4A7C15UL * (ulong)(runIndex + 1));
            h ^= h >> 33;
            h *= 0xFF51AFD7ED558CCDUL;
            h ^= h >> 33;
            h *= 0xC4CEB9FE1A85EC53UL;
            h ^= h >> 33;
            // The source id must stay unique to run 0.
            if (h == sourceStableId)
                h ^= 0x1UL;
            return h;
        }

        private static void AddRiverRun(
            InlandWaterFootprintPlan result,
            Feature source,
            List<Point> run,
            int runIndex,
            int runCount)
        {
            if (run.Count < 2)
                return;

            var feature = new Feature
            {
                StableId = DeriveRunStableId(source.StableId, runIndex),
                SourceRiverStableId = source.StableId,
                RunIndex = runIndex,
                RunCount = runCount,
                Kind = source.Kind,
                Closed = false,
                SurfaceWorldY = source.SurfaceWorldY
            };
            for (var i = 0; i < run.Count; i++)
                feature.Points.Add(run[i]);
            AddFeature(result, feature);
        }

        /// <summary>
        ///     Whether this control sits inside pad protection, and therefore whether the run it belongs to must
        ///     be cut here. Delegates to the shared definition so this split and the solver's obstruction filter
        ///     cannot disagree - they DID: the filter tested a 1 m disc that no cell on a 15 m grid can satisfy,
        ///     so it counted every river as unobstructed while this method went on cutting them into runs.
        /// </summary>
        private static bool IsProtectedPoint(HydrologyPlan plan, bool[] mask, Point point) =>
            HydrologyPadProtection.PositionBlocked(
                plan.OriginXZ, plan.CellSizeMeters, plan.Width, plan.Height, mask, point.CenterXZ);

        private static Feature BuildRiverFeature(
            HydrologyPlan plan,
            RiverPolyline river,
            HydrologyProfile profile,
            LandformField field)
        {
            var feature = new Feature
            {
                StableId = river.StableId,
                Kind = FeatureKind.River,
                Closed = false
            };

            var count = river.PointsXZ.Length;
            var fallback = ResolveInitialSurface(plan, river, profile.SeaLevelWorldY);
            var carveOpeningHalfWidth = Mathf.Max(0.5f, profile.CarveOpeningHalfWidthMeters);
            for (var i = 0; i < count; i++)
            {
                var width = HydrologyPolylineSampler.ResolveWidthMeters(river.WidthMeters, i);
                var depth = HydrologyPolylineSampler.ResolveWidthMeters(river.DepthMeters, i);
                feature.Points.Add(new Point
                {
                    CenterXZ = river.PointsXZ[i],
                    SurfaceWorldY = ResolveRiverSurface(plan, river.PointsXZ[i], fallback),
                    TargetWetHalfWidthMeters = Mathf.Max(0.5f, width * 0.5f),
                    AuthoredWetHalfWidthMeters = Mathf.Max(0.5f, width * 0.5f),
                    // The rendered width, recorded once and never narrowed by the fit.
                    RenderedWetHalfWidthMeters = Mathf.Max(0.5f, width * 0.5f),
                    // THE WIDTH CONTRACT. The opening is the profile's own carve width, not a fraction of the
                    // rendered one, so the concealed overlap is exactly (rendered - opening) / 2 a side.
                    CarveOpeningHalfWidthMeters = carveOpeningHalfWidth,
                    BankShoulderMeters = Mathf.Max(0f, profile.CarveShoulderWidthMeters),
                    RequestedBedClearanceMeters = profile.RiverCarveTuning != null
                        ? Mathf.Max(0.25f, profile.RiverCarveTuning.BedClearanceMeters)
                        : Mathf.Max(profile.MinRiverBedDepthBelowSea, depth * 0.1f),
                    SourceIndex = i,
                    InOceanOverlap = IsInOceanAt(river, i),
                    CarveSkipped = IsCarveSkippedAt(plan, river.PointsXZ[i])
                });
            }

            OrderUpstreamToMouth(river, feature.Points);
            MarkRiverRoles(river, feature.Points);
            SolveRiverElevations(field, river, feature, profile);
            RecordExcavatedBedRadii(feature, profile, field);
            feature.SurfaceWorldY = feature.Points[0].SurfaceWorldY;
            return feature;
        }

        /// <summary>
        ///     Records the radius the carve will actually excavate at every control, from the SAME cross-section the
        ///     carver evaluates.
        /// </summary>
        /// <remarks>
        ///     Done here, at build time, because the clearance gate runs on a footprint and has no profile to
        ///     evaluate a cross-section with. Without it the gate compares a bilinear sample against the DESIGNED
        ///     bed radius and reports a shortfall that is purely the kernel reaching past the excavated trench.
        /// </remarks>
        private static void RecordExcavatedBedRadii(Feature feature, HydrologyProfile profile, LandformField field)
        {
            if (feature?.Points == null || profile == null)
                return;

            var cellSize = field != null ? field.CellSize : 0f;
            for (var i = 0; i < feature.Points.Count; i++)
            {
                var point = feature.Points[i];
                point.DugBedHalfWidthMeters = RiverCrossSection
                    .At(point, profile, cellSize, feature.IsRiver)
                    .BedRadius;
            }
        }

        /// <summary>True when the source polyline marks this control as past the shoreline, inside the ocean.</summary>
        private static bool IsInOceanAt(RiverPolyline river, int index) =>
            river.InOceanAtPoint != null &&
            index >= 0 &&
            index < river.InOceanAtPoint.Length &&
            river.InOceanAtPoint[index];

        /// <summary>
        ///     Solves every control's water surface: a level from a NARROW centreline neighbourhood, then the
        ///     downstream constraint, so the reach never rises and never falls faster than the authored grade.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     NARROW, NOT BROAD. The level used to be the LOW point of a disc as wide as the bank shoulder -
        ///     101 m on the shipped tuning - so one distant hollow dragged the whole surface down and the channel
        ///     came out deeply sunken, with a canyon's worth of ground to blend back. The neighbourhood is now the
        ///     width of the opening, capped at two cells: the ground the water will actually occupy.
        ///     </para>
        ///     <para>
        ///     THE DOWNSTREAM PASS IS A CLAMP, NOT A WALK. Each control is held between the level of the control
        ///     below it (never lower, so the water never flows uphill) and that level plus the maximum grade over
        ///     the distance between them (never a steeper fall than the profile allows). Bounding one control by
        ///     the next, from the mouth backwards, makes the whole reach monotone by induction and pins the mouth
        ///     as the lowest point by construction.
        ///     </para>
        /// </remarks>
        private static void SolveRiverElevations(
            LandformField field, RiverPolyline river, Feature feature, HydrologyProfile profile)
        {
            var points = feature?.Points;
            if (points == null || points.Count == 0 || profile == null)
                return;

            ApplyBaseLevels(field, points, profile);
            ApplyDownstreamConstraint(river, points, profile);
        }

        private static void ApplyBaseLevels(
            LandformField field, List<Point> points, HydrologyProfile profile)
        {
            var depth = Mathf.Max(0f, profile.DitchDepthMeters);
            for (var i = 0; i < points.Count; i++)
            {
                var point = points[i];

                // The ocean overlap control IS sea: no ditch, no clearance, exactly the sea level.
                if (point.InOceanOverlap)
                {
                    point.SurfaceWorldY = profile.SeaLevelWorldY;
                    continue;
                }

                if (!profile.FollowTerrain || field == null || point.CarveSkipped)
                    continue;

                var groundY = SampleCenterlineGround(field, point);
                point.SurfaceWorldY = groundY - depth;
            }
        }

        private static void ApplyDownstreamConstraint(
            RiverPolyline river, List<Point> points, HydrologyProfile profile) =>
            ApplyDownstreamConstraint(river, points, profile, Mathf.Max(0f, profile.MaxDownstreamGrade));

        /// <summary>
        ///     Clamps every control between the level below it and that level plus the maximum grade, returning how
        ///     many controls it moved.
        /// </summary>
        private static int ApplyDownstreamConstraint(
            RiverPolyline river, List<Point> points, HydrologyProfile profile, float grade)
        {
            var moved = 0;
            for (var i = points.Count - 2; i >= 0; i--)
            {
                var downstream = points[i + 1].SurfaceWorldY;
                var step = Vector2.Distance(points[i].CenterXZ, points[i + 1].CenterXZ);
                var allowedDrop = river != null && IsWaterfallAt(river, points[i])
                    ? float.PositiveInfinity
                    : grade * step;
                var ceiling = float.IsPositiveInfinity(allowedDrop)
                    ? float.PositiveInfinity
                    : downstream + allowedDrop;
                var clamped = Mathf.Clamp(points[i].SurfaceWorldY, downstream, ceiling);
                if (Mathf.Abs(clamped - points[i].SurfaceWorldY) <= 0.0001f)
                    continue;
                points[i].SurfaceWorldY = clamped;
                moved++;
            }

            return moved;
        }

        /// <summary>
        ///     Re-applies the downstream grade constraint to every river run, and reports how many controls it moved.
        /// </summary>
        /// <remarks>
        ///     CALLED AFTER RIBBON REPAIR, not only at build time. Repair inserts controls and lowers surfaces, so an
        ///     invariant established once when the footprint was built does not survive it - and the failure is
        ///     invisible to every other gate. Measured on seed 1: a course that respected the 0.05 limit when it was
        ///     built reached a 0.239 fall per metre after repair, because a drop that had been spread across one
        ///     long control span ended up between two controls a few metres apart, and the reported grade is a
        ///     ratio of exactly that span.
        /// </remarks>
        public int EnforceDownstreamGrade(HydrologyProfile profile)
        {
            if (profile == null)
                return 0;

            var grade = Mathf.Max(0f, profile.MaxDownstreamGrade);
            var moved = 0;
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature == null || !feature.IsRiver || feature.Points.Count < 2)
                    continue;
                moved += ApplyDownstreamConstraint(null, feature.Points, profile, grade);
            }

            return moved;
        }

        /// <summary>True when the source declared a deliberate waterfall at this control, which may exceed the grade.</summary>
        private static bool IsWaterfallAt(RiverPolyline river, Point point)
        {
            var flags = river.WaterfallAtPoint;
            var index = point.SourceIndex;
            return flags != null && index >= 0 && index < flags.Length && flags[index];
        }

        /// <summary>
        ///     Lowest ground in the channel's OWN footprint around a control: a sub-cell neighbourhood, so the ditch
        ///     follows the ground the water occupies and nothing else.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     SUB-CELL, NOT THE OPENING. Sampling the min over the waterline opening seemed reasonable - "the ground
        ///     the water will occupy" - and is still far too wide. On a plateau edge or any cliff, a disc that
        ///     reaches even ten metres sideways falls off the edge and returns ground HUNDREDS of metres below the
        ///     channel, so the solved surface is pinned to the valley floor and the carve excavates a chasm through
        ///     the plateau to reach it.
        ///     </para>
        ///     <para>
        ///     Measured on seed 1: a source control on smooth ground (49 m of local relief) sampled 95 m of ground
        ///     through a 19.5 m disc while standing at 800 m, which put its water at 90 m and drove the carve 712 m
        ///     down. After the carve the same control read 867 m of relief, and the river's waterline was no longer
        ///     measurable. Half a cell keeps the original anti-fragility property - a single stray high cell cannot
        ///     make the ditch shallower than its depth - without ever reaching past the channel.
        ///     </para>
        /// </remarks>
        private static float SampleCenterlineGround(LandformField field, Point point)
        {
            var radius = field.CellSize * 0.5f;
            var minY = float.MaxValue;
            var minX = Mathf.FloorToInt((point.CenterXZ.x - radius - field.OriginXZ.x) / field.CellSize);
            var maxX = Mathf.CeilToInt((point.CenterXZ.x + radius - field.OriginXZ.x) / field.CellSize);
            var minZ = Mathf.FloorToInt((point.CenterXZ.y - radius - field.OriginXZ.y) / field.CellSize);
            var maxZ = Mathf.CeilToInt((point.CenterXZ.y + radius - field.OriginXZ.y) / field.CellSize);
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
                    if ((cell - point.CenterXZ).sqrMagnitude > radiusSq)
                        continue;
                    var y = field.WorldHeights[z * field.Width + x];
                    if (y < minY)
                        minY = y;
                }
            }

            return minY == float.MaxValue
                ? LandformFieldSampling.SampleBilinear(field, point.CenterXZ.x, point.CenterXZ.y)
                : minY;
        }

        /// <summary>
        /// Orders river controls upstream-to-mouth so a positive flow velocity always pushes
        /// water downstream, matching the authored Crest reference.
        /// </summary>
        private static void OrderUpstreamToMouth(RiverPolyline river, List<Point> points)
        {
            if (points.Count < 2)
                return;

            bool reverse;
            if (river.HasOceanMouth)
            {
                var first = (points[0].CenterXZ - river.OceanMouthXZ).sqrMagnitude;
                var last = (points[points.Count - 1].CenterXZ - river.OceanMouthXZ).sqrMagnitude;
                reverse = first < last;
            }
            else
            {
                reverse = points[0].SurfaceWorldY < points[points.Count - 1].SurfaceWorldY;
            }

            if (!reverse)
                return;

            points.Reverse();
        }

        private static void MarkRiverRoles(RiverPolyline river, List<Point> points)
        {
            var mouthIndex = ResolveMouthControlIndex(points);
            points[0].Role |= PointRole.Source;
            points[mouthIndex].Role |= PointRole.Mouth;

            if (river.SourceLakeStableId != 0)
                points[0].Role |= PointRole.LakeConnection;
            if (river.JoinLakeStableId != 0)
                points[mouthIndex].Role |= PointRole.LakeConnection;

            MarkConfluence(river, points);
            MarkBends(points);
            MarkWidthExtrema(points);
            MarkElevationTransitions(points);
        }

        /// <summary>
        ///     The control that carries the Mouth role: the last one still on LAND.
        /// </summary>
        /// <remarks>
        ///     The router appends an ocean overlap control past the shoreline. Marking THAT as the mouth would put
        ///     the pinned, sea-level terminal control out in open sea, where the carve yields to ocean ownership and
        ///     the ribbon has nothing to join to.
        /// </remarks>
        private static int ResolveMouthControlIndex(List<Point> points)
        {
            for (var i = points.Count - 1; i >= 0; i--)
            {
                if (!points[i].InOceanOverlap)
                    return i;
            }

            return points.Count - 1;
        }

        private static void MarkConfluence(RiverPolyline river, List<Point> points)
        {
            if (!river.HasConfluence)
                return;

            var bestIndex = -1;
            var bestDistance = float.PositiveInfinity;
            for (var i = 0; i < points.Count; i++)
            {
                var distance = (points[i].CenterXZ - river.ConfluenceXZ).sqrMagnitude;
                if (distance >= bestDistance)
                    continue;
                bestDistance = distance;
                bestIndex = i;
            }

            if (bestIndex < 0)
                return;
            points[bestIndex].Role |= PointRole.Junction;
            points[bestIndex].IsJunction = true;
        }

        private static void MarkBends(List<Point> points)
        {
            for (var i = 1; i < points.Count - 1; i++)
            {
                var turn = TurnDegrees(points, i);
                if (turn < MajorBendDegrees)
                    continue;
                if (turn < TurnDegrees(points, i - 1) || turn < TurnDegrees(points, i + 1))
                    continue;
                points[i].Role |= PointRole.MajorBend;
            }
        }

        private static float TurnDegrees(List<Point> points, int index)
        {
            if (index <= 0 || index >= points.Count - 1)
                return 0f;
            var incoming = points[index].CenterXZ - points[index - 1].CenterXZ;
            var outgoing = points[index + 1].CenterXZ - points[index].CenterXZ;
            return incoming.sqrMagnitude < 0.01f || outgoing.sqrMagnitude < 0.01f
                ? 0f
                : Vector2.Angle(incoming, outgoing);
        }

        private static void MarkWidthExtrema(List<Point> points)
        {
            for (var i = 1; i < points.Count - 1; i++)
            {
                var width = points[i].TargetWetHalfWidthMeters;
                var before = points[i - 1].TargetWetHalfWidthMeters;
                var after = points[i + 1].TargetWetHalfWidthMeters;
                var isMin = width <= before && width <= after && (width < before || width < after);
                var isMax = width >= before && width >= after && (width > before || width > after);
                if (isMin || isMax)
                    points[i].Role |= PointRole.WidthExtremum;
            }
        }

        private static void MarkElevationTransitions(List<Point> points)
        {
            for (var i = 1; i < points.Count; i++)
            {
                var drop = Mathf.Abs(points[i].SurfaceWorldY - points[i - 1].SurfaceWorldY);
                if (drop < ElevationTransitionMeters)
                    continue;
                points[i].Role |= PointRole.ElevationTransition;
                points[i - 1].Role |= PointRole.ElevationTransition;
            }
        }

        /// <summary>
        /// True when a river disc would skip this cell because the ocean or a lake already owns it.
        /// </summary>
        private static bool IsCarveSkippedAt(HydrologyPlan plan, Vector2 worldXZ)
        {
            if (plan?.WaterClass == null)
                return false;
            var x = Mathf.FloorToInt((worldXZ.x - plan.OriginXZ.x) / plan.CellSizeMeters);
            var z = Mathf.FloorToInt((worldXZ.y - plan.OriginXZ.y) / plan.CellSizeMeters);
            if (x < 0 || z < 0 || x >= plan.Width || z >= plan.Height)
                return false;
            var waterClass = plan.WaterClass[plan.Index(x, z)];
            return waterClass == WorldWaterClass.Ocean || waterClass == WorldWaterClass.Lake;
        }

        private static float ResolveInitialSurface(
            HydrologyPlan plan,
            RiverPolyline river,
            float seaLevelWorldY)
        {
            if (HydrologyPolylineSampler.TrySampleSurfaceY(plan, river.PointsXZ[0], out var sampled))
                return sampled;
            return seaLevelWorldY;
        }

        /// <summary>
        /// Preserved free surface at a river control. Never returns a literal zero: a point with
        /// no wet cell falls back to the nearest wet cell, then to the feature/sea level surface.
        /// </summary>
        private static float ResolveRiverSurface(HydrologyPlan plan, Vector2 point, float fallback)
        {
            if (HydrologyPolylineSampler.TrySampleSurfaceY(plan, point, out var sampled))
                return sampled;
            return fallback;
        }

        private static void AddFeature(InlandWaterFootprintPlan result, Feature feature)
        {
            if (feature == null || feature.Points.Count == 0)
                return;

            // Duplicate ids are now an INVARIANT VIOLATION, not something to paper over. This used to resolve a
            // collision with `feature.StableId ^= _features.Count + 1`, which re-identified a feature using its
            // position in the list - so a river run's id changed whenever an unrelated lake or river happened to
            // be built before it. That is non-deterministic identity, and worse, it hid the fact that several
            // runs of one river existed: the renderer addresses a river by its source id, and could only ever
            // find one of them. Measured cost of the silent fallback: 9.7% of the river network drawn.
            if (result._byId.ContainsKey(feature.StableId))
            {
                throw new System.InvalidOperationException(
                    "InlandWaterFootprintPlan: duplicate feature id " + feature.StableId + " (kind " +
                    feature.Kind + ", source river " + feature.SourceRiverStableId + ", run " +
                    feature.RunIndex + "). Run ids must be deterministic and unique.");
            }

            result._features.Add(feature);
            result._byId[feature.StableId] = feature;

            if (!feature.IsRiverRun)
                return;

            if (!result._runsBySourceRiver.TryGetValue(feature.SourceRiverStableId, out var list))
            {
                list = new List<Feature>(feature.RunCount > 0 ? feature.RunCount : 4);
                result._runsBySourceRiver[feature.SourceRiverStableId] = list;
            }

            list.Add(feature);
        }
    }
}
