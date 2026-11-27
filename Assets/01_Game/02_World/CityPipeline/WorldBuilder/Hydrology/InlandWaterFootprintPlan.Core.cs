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

            /// <summary>
            ///     Lowest this control's water surface may be pushed, or <c>NegativeInfinity</c> when nothing bounds it.
            ///     Written by <c>ApplyBaseLevels</c> as <c>ground - ditchDepth</c>; read by the downstream clamp.
            /// </summary>
            /// <remarks>
            ///     THE CLAMP NEEDS A FLOOR. <c>ApplyBaseLevels</c> puts the surface a ditch depth beneath the ground the
            ///     channel occupies - the shallow, terrain-following profile this system wants. The downstream pass then
            ///     clamps each control to at most one grade step above the control below it, and on ground that climbs
            ///     faster than the profile's grade that ceiling is far BELOW the local ground: the clamp stops gentling
            ///     the fall and starts dragging the surface down through the hillside, with the carve excavating
            ///     everything between the two. Measured on seed 1, a 0.05 profile grade against ground rising far
            ///     faster cut 45.23 m at the opening edge through a channel the profile describes as 5 m deep. This
            ///     floor bounds the cut to the ditch depth the profile already declares, which is all the water occupies.
            ///     <para>
            ///     <c>NegativeInfinity</c> rather than zero so an unresolvable control (an ocean-overlap mouth, a
            ///     carve-skipped control, or <c>FollowTerrain</c> off) makes the bound a no-op instead of pinning the
            ///     surface to sea level.
            ///     </para>
            ///     <para>
            ///     APPLIED ONLY IN <c>SolveRiverElevations</c>, before the carve. The post-carve regrade pass runs over
            ///     ground that has already been excavated, where raising a surface silently makes the bed shallower than
            ///     its clearance - see the note there.
            ///     </para>
            /// </remarks>
            public float SurfaceFloorWorldY = float.NegativeInfinity;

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

            /// <summary>
            ///     True when this control lies PAST the shoreline, inside the LAKE the river drains: the course is
            ///     extended one ribbon width into the water so the ribbon overlaps the lake instead of stopping on its
            ///     edge.
            /// </summary>
            /// <remarks>
            ///     THE FLAG THAT SPLITS "DO NOT DIG" FROM "DO NOT DRAW", and it exists because those were the same
            ///     test. `InOceanOverlap` is the ocean's version and it has been here all along; the lake had no
            ///     equivalent, so a river's course could only ever STOP on the ring - touching its lake at a single
            ///     point, with no channel and no ribbon inside the water for it to merge with.
            ///     <para>
            ///     These controls are ALSO <see cref="CarveSkipped" />, and that is not a contradiction: the lake owns
            ///     the ground and the carve must leave it alone, while the RIBBON is the river's and must be drawn.
            ///     Before this flag, `IsRibbonSampleSkipped` refused on `CarveSkipped` and on `IsCarveOwned` - two
            ///     separate reasons, both about carving - so extending the course added controls that drew nothing.
            ///     Measured in §7.75: the extension worked geometrically and produced no merge at all.
            ///     </para>
            /// </remarks>
            public bool InLakeOverlap;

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
                SurfaceFloorWorldY = SurfaceFloorWorldY,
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
                InLakeOverlap = InLakeOverlap,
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
            // HALF A PLANNING CELL, AND IT HAS TO BE SET HERE. `RepairInsertMinGapMeters` was declared, documented
            // and READ, but assigned NOWHERE in the repository - so it defaulted to zero, `HasRoomForInsert` returned
            // true unconditionally, and the runaway it exists to prevent happened on every build. Measured on the
            // authored seed-1 river: thirteen controls inside a ~10 m span at (1515, 5811), every one Inserted, which
            // is the same 0.27-4.55 m cluster its own documentation records.
            //
            // Repair needs a floor that the build-time merge cannot supply, because a repair insert deliberately lands
            // INSIDE a gap and `MinPointSpacingMeters` (300 m on the shipped profile) would forbid every one of them.
            // Half a cell is the widest floor that keeps every legitimate insert reachable: two controls 15 m apart
            // still describe two different stations either side of a 15 m raster cell, while an insert 0.3 m from its
            // neighbour changes no excavated cell at all. It also BOUNDS the count - a gap can be split once and then
            // never again - which matters because repair inserts up to 256 controls per pass and re-measures.
            //
            // Set BEFORE AddRivers, because the adaptive and lake passes insert through the same guarded path.
            //
            // THE FLOOR IS THE RIBBON'S OWN RADIUS, NOT HALF A CELL. Half a cell (7.5 m) let repair pack controls 8-15 m
            // apart through a ribbon 19.5 m in radius, and `WaterRibbonSampler.ResolveOverlaps` then did exactly what it
            // is for: it narrowed the ribbon where consecutive stations overlapped. The validator measured the result
            // and reported the ribbon at roughly half its required width - 438 `EdgeMismatch` issues, every one of them
            // in the first few controls at the confluence, which is where repair inserts most densely.
            //
            // Two controls closer together than the ribbon is wide cannot both be honoured: whatever the carve does,
            // the rendered surface overlaps itself there. Spacing the inserts by the drawn radius is the width contract
            // stated as a spacing, and it bounds the count for the same reason the previous floor did.
            if (field != null)
            {
                var halfWidth = profile != null ? Mathf.Max(0.5f, profile.RiverWidthMeters * 0.5f) : field.CellSize;
                result.RepairInsertMinGapMeters = Mathf.Max(field.CellSize, halfWidth);
            }

            AddRivers(result, plan, profile, field);
            AddLakes(result, plan, profile);
            result.ApplyAdaptiveControlPoints(options);
            result.ApplyProfileEdgeDefaults(profile);
            // AFTER the levels are solved and the edge defaults are in: the shoulder is measured from the bank
            // crest the cross-section will actually raise to, so it needs both. Runs against the NATURAL terrain,
            // which is the only moment the ground the river is about to be dug into still exists.
            result.ShoulderFit = result.ApplySlopeAwareBankShoulders(field, profile);
            return result;
        }

        /// <summary>
        ///     What the slope-aware shoulder pass resolved when this footprint was built. Reported by
        ///     <c>CarveWaterFeaturesStage</c> so a cap-limited shoulder is visible rather than silent.
        /// </summary>
        public ShoulderFitReport ShoulderFit { get; private set; } = ShoulderFitReport.Empty;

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
                    AddRiverRuns(result, plan, field, feature);
            }
        }

        /// <summary>R119: a ground step this tall between two controls is a waterfall; no control may span it.</summary>
        private const float WaterfallDropMeters = 8f;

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
            LandformField field,
            Feature source)
        {
            // R141: a drainage river carries its water through a town, so it is not cut into runs at the pad.
            var mask = plan.PreserveRiverCellsOnPadWrites ? null : plan.PadProtectionMask;
            if ((mask == null || mask.Length == 0) && field == null)
            {
                // No protection and no ground to measure a fall on, so the river is a single run - but it is
                // still registered as run 0 of itself, so the source-to-runs index is populated on every path.
                AddRiverRun(result, source, source.Points, 0, 1);
                return;
            }

            // Collect first, then create: RunCount is part of a run's identity and is not known until the split
            // is complete.
            var runs = new List<List<Point>>();
            var run = new List<Point>();
            var previousGround = 0f;
            var hasGround = false;
            void Flush()
            {
                if (run.Count >= 2)
                    runs.Add(new List<Point>(run));
                run.Clear();
                hasGround = false;
            }

            for (var i = 0; i <= source.Points.Count; i++)
            {
                var keep = i < source.Points.Count;
                if (keep && mask != null && mask.Length != 0 && IsProtectedPoint(plan, mask, source.Points[i]))
                    keep = false;
                if (!keep)
                {
                    Flush();
                    continue;
                }

                var point = source.Points[i];
                // Raw ground, not the disc minimum: on a one-cell cliff the disc reaches down to the foot
                // and hides the very step the waterfall rule is about.
                var ground = field != null
                    ? LandformFieldSampling.SampleBilinear(field, point.CenterXZ.x, point.CenterXZ.y)
                    : point.SurfaceWorldY;
                // A waterfall is a break in the run: the upper run ends at the cliff top and the lower one
                // starts at the foot, so no carved segment interpolates a level across the drop.
                if (hasGround && ground < previousGround - WaterfallDropMeters)
                    Flush();
                run.Add(point);
                previousGround = ground;
                hasGround = true;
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
                var pointXZ = river.PointsXZ[i];
                var insideLake = IsInsideAnyLakeOutline(plan, pointXZ);
                var isLakeCell = IsLakeAt(plan, pointXZ);
                var surface = ResolveRiverSurface(plan, pointXZ, fallback);
                if (isLakeCell || insideLake)
                {
                    // A control the carve skips because it lies in a lake takes that lake's level, not a stale
                    // terrain level sampled from a nearby river cell the lake does not actually hold.
                    var lake = FindNearestLake(plan, pointXZ, out var lakeDistance);
                    // An end lake keeps its Lake cells but leaves plan.Lakes, so the nearest listed lake can be far off (s1: 1.5 km, 102 m over 70 m ground).
                    if (lake != null && (insideLake || lakeDistance <= RiverLakeAnchorSearchMeters))
                        surface = lake.SurfaceWorldY;
                }

                feature.Points.Add(new Point
                {
                    CenterXZ = pointXZ,
                    SurfaceWorldY = surface,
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
                    // A CONTROL INSIDE A LAKE IS CARVE-SKIPPED, because the lake owns that ground.
                    //
                    // The river corridor already declines to write any cell inside a lake outline - the lake's bowl, its
                    // inset shoreline and its ring guard have all decided it - so a source control sitting within the
                    // ring is a control nothing carves. Leaving it un-skipped made the validator measure a river ribbon
                    // against a shore the LAKE built, and it reported the ribbon at roughly half width: measured on the
                    // seed-1 inlet after the spine fix, 438 EdgeMismatch issues, all of them in the first few controls
                    // at the confluence. This is the same "the lake wins where they meet" rule stated once more, at the
                    // point the control is built rather than at the point the ground is written.
                    CarveSkipped = IsCarveSkippedAt(plan, pointXZ) || insideLake
                });
            }

            OrderUpstreamToMouth(river, feature.Points);
            // CURVATURE LIMITING IS NOT APPLIED HERE, AND THE REASON IS THE SAME ONE THIS FILE ALREADY RECORDS FOR
            // `AnchorRiversToLakes` TWENTY LINES BELOW. BuildRiverFeature runs INSIDE the repair loop, which rebuilds
            // the footprint up to six times - so a relaxation placed here is applied six times to its own output.
            // Measured: `controls 102 -> 3`, the channel profile flattened to a uniform 5.4 m ditch, `proud` 175 of
            // 400. A Laplacian step shrinks a curve as well as smoothing it, and compounding it collapses the course.
            //
            // A curvature limit still looks like the right fix for the fold at control 29 (§7.73) - the design is in
            // InlandWaterFootprintPlan.Curvature.cs - but it MUST be applied once, from the STAGE, after the repair
            // loop has stopped, exactly as the lake anchor is. Doing it here was the documented mistake repeated.
            MarkRiverRoles(river, feature.Points);
            SolveRiverElevations(field, river, feature, profile);
            // NOT ANCHORED HERE. The anchor is applied by the STAGE, after its repair loop has converged - see
            // AnchorRiversToLakes. Doing it at build time was overwritten every time, because the loop rebuilds the
            // footprint and re-solves and then repairs the levels up to six times.
            RecordExcavatedBedRadii(feature, profile, field);
            feature.SurfaceWorldY = feature.Points[0].SurfaceWorldY;
            return feature;
        }

        /// <summary>
        ///     Applies the lake anchor to every river. Call this AFTER any repair loop has finished with the levels.
        /// </summary>
        /// <remarks>
        ///     THE ORDER IS THE WHOLE POINT. <see cref="AnchorRiverSourceToLake" /> was first called from
        ///     <c>BuildRiverFeature</c>, which is inside the footprint build the repair loop re-runs - so the loop's own
        ///     passes, `RibbonRepair` (a monotonic raise across controls) and `WaterlineFit` (fitted targets), wrote
        ///     over it every iteration. Measured: the anchor moved the junction step from 3.43 m to 5.66 m, i.e. AWAY
        ///     from the target. A boundary condition has to be imposed after the solver that would violate it has
        ///     stopped, not before it starts.
        /// </remarks>
        public int AnchorRiversToLakes()
        {
            var plan = SourcePlan;
            if (plan == null || Features == null)
                return 0;

            var anchored = 0;
            for (var f = 0; f < Features.Count; f++)
            {
                var feature = Features[f];
                if (feature == null || !feature.IsRiver || feature.Points.Count < 2)
                    continue;

                if (AnchorRiverSourceToLake(plan, feature))
                    anchored++;

                // AND THEN THE COURSE IS CARRIED INTO THE LAKE. Order matters: the anchor sets the junction's LEVEL
                // from the authored course, and the extension then copies that level onto the new controls. Reversed,
                // the anchor would measure its 200 m blend from a control 60 m inside the lake and lift the junction
                // above the lake it is supposed to meet.
                LastExtendedControls += ExtendSourceIntoLake(plan, feature);
            }

            return anchored;
        }

        /// <summary>Controls added by the last <see cref="AnchorRiversToLakes" />: the course carried into its lake.</summary>
        public int LastExtendedControls { get; private set; }

        /// <summary>
        ///     How far from a lake a river's source may sit and still be treated as draining it, in metres.
        /// </summary>
        private const float RiverLakeAnchorSearchMeters = 120f;

        /// <summary>
        ///     How far back along the river the lake's level is blended out, in metres.
        /// </summary>
        public const float RiverLakeAnchorBlendMeters = 200f;

        /// <summary>
        ///     Holds a river's SOURCE at the surface of the lake it drains, blending back to the terrain-following
        ///     level over <see cref="RiverLakeAnchorBlendMeters" />.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE JUNCTION STEP, AND WHY IT IS NOT A CARVE PROBLEM. A river's level follows the terrain - the ground it
        ///     occupies, less the ditch depth - and `ElevateToTerrainFloor` only ever RAISES a control. So any ground
        ///     above the lake along the first stretch of the course lifts the source's level with it, and the river
        ///     arrives at the lake ABOVE the lake's own surface: measured on the seed-1 inlet, 115.33 m against the
        ///     lake's 111.90 m, a 3.43 m step at a confluence that is supposed to be one body of water.
        ///     </para>
        ///     <para>
        ///     Re-routing was tried first and only got it from 41.08 m to 6.60 m, then to 3.43 m, because the step is a
        ///     property of the LEVEL SOLVE rather than of the corridor. A confluence is a boundary condition: the lake
        ///     has a level, the river must meet it, and no amount of choosing a cheaper path changes that.
        ///     </para>
        ///     <para>
        ///     LOWERING THE LEVEL IS SAFE HERE because the carve digs the channel to `level - clearance`. Dropping the
        ///     source to the lake's level does not put the water underground - it makes the channel deeper at its
        ///     first stretch, which is what a real river does as it enters a lake. The blend exists so the change is
        ///     distributed rather than a cliff in the water profile.
        ///     </para>
        /// </remarks>
        private static bool AnchorRiverSourceToLake(HydrologyPlan plan, Feature feature)
        {
            var points = feature?.Points;
            if (points == null || points.Count < 2 || plan?.Lakes == null || plan.Lakes.Length == 0)
                return false;

            var source = points[0];
            var lake = FindNearestLake(plan, source.CenterXZ, out var distance);
            if (lake == null || distance > RiverLakeAnchorSearchMeters)
                return false;

            var lakeLevel = lake.SurfaceWorldY;
            var along = 0f;
            for (var i = 0; i < points.Count; i++)
            {
                if (i > 0)
                    along += Vector2.Distance(points[i - 1].CenterXZ, points[i].CenterXZ);

                var t = Mathf.Clamp01(along / RiverLakeAnchorBlendMeters);
                points[i].SurfaceWorldY = Mathf.Lerp(lakeLevel, points[i].SurfaceWorldY, t);
                if (t >= 1f)
                    break;
            }

            // The feature's own surface is the source's, so it has to follow or the ribbon and the carve disagree.
            feature.SurfaceWorldY = points[0].SurfaceWorldY;
            return true;
        }

        /// <summary>Nearest lake whose outline lies within the search radius, or null.</summary>
        /// <summary>True when a point lies inside any lake outline. The same containment the carve and the bowl use.</summary>
        private static bool IsInsideAnyLakeOutline(HydrologyPlan plan, Vector2 point)
        {
            if (plan?.Lakes == null)
                return false;

            for (var i = 0; i < plan.Lakes.Length; i++)
            {
                var ring = plan.Lakes[i]?.OutlineXZ;
                if (ring == null || ring.Length < 3)
                    continue;

                var inside = false;
                for (int k = 0, j = ring.Length - 1; k < ring.Length; j = k++)
                {
                    if ((ring[k].y > point.y) == (ring[j].y > point.y))
                        continue;
                    var x = (ring[j].x - ring[k].x) * (point.y - ring[k].y) / (ring[j].y - ring[k].y) + ring[k].x;
                    if (point.x < x)
                        inside = !inside;
                }

                if (inside)
                    return true;
            }

            return false;
        }

        private static LakeRecord FindNearestLake(HydrologyPlan plan, Vector2 point, out float distance)        {
            LakeRecord best = null;
            distance = float.MaxValue;
            for (var i = 0; i < plan.Lakes.Length; i++)
            {
                var lake = plan.Lakes[i];
                if (lake?.OutlineXZ == null || lake.OutlineXZ.Length < 3)
                    continue;

                var d = DistanceToRing(lake.OutlineXZ, point);
                if (d < distance)
                {
                    distance = d;
                    best = lake;
                }
            }

            return best;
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

            // A TERRAIN-FOLLOWING SURFACE IS NOT GRADED. Each control's level is the ground it occupies, less the
            // ditch depth, and that is the whole rule: the surface climbs and falls with the terrain because the
            // water is a shallow sheet lying in the ground's own hollow rather than a graded plane carried over it.
            //
            // CLAMPING IT ANYWAY IS WHAT EXCAVATED THE CHASMS. The clamp holds every control between the one below
            // it and that level plus the profile grade, and BOTH bounds fight ground that does not obey the grade:
            // where the land climbs faster than the grade the CEILING drags the surface down through the hillside
            // (measured on seed 1: a 45.23 m cut at the opening edge through a channel the profile describes as 5 m
            // deep), and where the land dips the FLOOR hauls the surface up above its own bed (measured: a level
            // standing 55.03 m above ground - ditch, which the raise closure then has to fill). Neither is a tuning
            // problem; a level that must also follow the ground cannot be monotone.
            //
            // The clamp is still the right rule for a GRADED surface, which is what FollowTerrain = false asks for,
            // so it keeps running in that mode.
            if (!profile.FollowTerrain)
                ApplyDownstreamConstraint(river, points, profile);

            ElevateToTerrainFloor(points);
        }

        /// <summary>
        ///     Lifts every control back to its terrain floor, undoing a grade clamp that would otherwise excavate a
        ///     chasm through a hillside the course climbs faster than the profile's grade allows.
        /// </summary>
        /// <remarks>
        ///     Runs AFTER the downstream pass, on purpose: the clamp's ceiling is the bound that can go wrong, and its
        ///     floor (never lower than the control below) raises levels rather than cutting them, so re-imposing the
        ///     terrain floor afterwards can only undo damage. Returns how many controls it moved, so a caller can
        ///     report that the surface is terrain-following rather than grade-following at those stations.
        /// </remarks>
        private static int ElevateToTerrainFloor(List<Point> points)
        {
            var moved = 0;
            for (var i = 0; i < points.Count; i++)
            {
                var point = points[i];
                var floor = point.SurfaceFloorWorldY;
                if (float.IsNegativeInfinity(floor) || point.SurfaceWorldY >= floor)
                    continue;

                point.SurfaceWorldY = floor;
                moved++;
            }

            return moved;
        }

        private static void ApplyBaseLevels(
            LandformField field, List<Point> points, HydrologyProfile profile)
        {
            var depth = Mathf.Max(0f, profile.DitchDepthMeters);
            for (var i = 0; i < points.Count; i++)
            {
                var point = points[i];
                var terrainFollowing = profile.FollowTerrain && field != null && !point.CarveSkipped;

                if (point.InOceanOverlap)
                {
                    // THE OCEAN OVERLAP CONTROL IS SEA - BUT ONLY WHERE THE GROUND IS ACTUALLY SEA.
                    //
                    // The flag comes from the ocean MASK, a 2D classification whose coastal strip reaches a long way
                    // inland, so a control it flags can be standing on a CLIFF. Pinning such a control to sea level
                    // puts the water surface far under the ground it occupies, and the carve then excavates the whole
                    // difference. Measured on seed 1, 16 m from the mouth (xz 9672,4347): surface 10.08 against ground
                    // 138.16 - a level 128.08 m below its own bed - which drove 139.07 m of bed dig, 141.66 m at the
                    // opening edge, and 445 of 1044 stations cut deeper than 15 m. That is the tunnel the terrain
                    // showed, and it sits at the MOUTH, which is why it read as a canyon "heading toward the water".
                    //
                    // The tolerance is the ditch depth: ground within a ditch of sea level is sea for this purpose,
                    // and anything higher follows the terrain like every other control - which is both shallower and
                    // what FollowTerrain means.
                    var overlapGround = terrainFollowing
                        ? SampleCenterlineGround(field, point)
                        : profile.SeaLevelWorldY;
                    if (!terrainFollowing || overlapGround <= profile.SeaLevelWorldY + depth)
                    {
                        point.SurfaceWorldY = profile.SeaLevelWorldY;
                        continue;
                    }

                    point.SurfaceFloorWorldY = overlapGround - depth;
                    point.SurfaceWorldY = overlapGround - depth;
                    continue;
                }

                if (!terrainFollowing)
                    continue;

                var groundY = SampleCenterlineGround(field, point);
                // The ditch depth the profile declares IS the bound on how far the grade clamp may cut below the
                // ground, so the same subtraction serves as both the level and its floor.
                point.SurfaceFloorWorldY = groundY - depth;
                point.SurfaceWorldY = groundY - depth;
            }
        }

        private static void ApplyDownstreamConstraint(
            RiverPolyline river, List<Point> points, HydrologyProfile profile) =>
            ApplyDownstreamConstraint(river, points, profile, Mathf.Max(0f, profile.MaxDownstreamGrade));

        /// <summary>
        ///     Re-fits every river control's level to the terrain it stands on. Call after any pass that inserts controls.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE FIX FOR THE EMBANKMENT, AND IT BELONGS IN THE LEVEL RATHER THAN IN THE CARVE. The carve's whole
        ///     profile is relative to the water surface: the bed is `surface - clearance` and the rim is
        ///     `surface + freeboard`. With `surface = ground - ditch` - which is what a terrain-following surface MEANS -
        ///     that is a trench about 7 m deep and 39 m wide everywhere, which is the "extremely minor touchup" the
        ///     owner asked for. No bound and no new blend rule is needed.
        ///     </para>
        ///     <para>
        ///     What made it a 68 m embankment was that the surface at seven consecutive controls sat at exactly
        ///     100.83 m while the ground beneath them ran 35 -> 67 m. They were repair INSERTS, and `InsertPoint` does
        ///     not carry `SurfaceFloorWorldY` across from its template - so they had no floor, `EnforceTerrainLevel`
        ///     skipped them on its first test, and nothing ever fitted them.
        ///     </para>
        ///     <para>
        ///     SET, NOT RAISE, and that is the whole point. `EnforceTerrainLevel` only lifts a control to its floor,
        ///     which cannot bring down a level that is already too high. This assigns the terrain's own level, so the
        ///     surface follows the ground in BOTH directions - and because every control is fitted, the result is
        ///     continuous. Correcting individual controls against unchanged neighbours is what produced 8 bed-clearance
        ///     failures in the reverted attempt; fitting all of them has no step to create.
        ///     </para>
        ///     <para>
        ///     Ocean controls and carve-skipped controls are left alone: their level is a boundary condition, not a
        ///     terrain fit. This runs BEFORE the lake anchor for the same reason - the anchor is also a boundary.
        ///     </para>
        /// </remarks>
        public int RefitRiverLevelsToTerrain(LandformField field, HydrologyProfile profile)
        {
            if (field == null || profile == null || !profile.FollowTerrain)
                return 0;

            var ditch = Mathf.Max(0f, profile.DitchDepthMeters);
            var refitted = 0;
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature == null || !feature.IsRiver || feature.Points == null)
                    continue;

                var points = feature.Points;
                for (var i = 0; i < points.Count; i++)
                {
                    var point = points[i];
                    if (point.InOceanOverlap || point.CarveSkipped)
                        continue;

                    var ground = SampleCenterlineGround(field, point);
                    if (float.IsNaN(ground))
                        continue;

                    // ONLY LOWER. After the dig the cell under the centre can be the high bank while the
                    // channel's bed lies one cell to the side; re-fitting to that bank is what lifted the
                    // surface back over its own bed. A refit must never stand the free surface up again.
                    var level = Mathf.Min(point.SurfaceWorldY, ground - ditch);
                    Debug.Assert(level <= point.SurfaceWorldY + 0.001f, "A terrain refit must never raise a river surface.");
                    if (Mathf.Abs(point.SurfaceWorldY - level) <= 0.01f)
                        continue;

                    point.SurfaceWorldY = level;
                    point.SurfaceFloorWorldY = level;
                    refitted++;
                }
            }

            return refitted;
        }

        /// <summary>
        ///     Republishes EVERY river-classified cell's level from the control nearest to it, so the per-cell water
        ///     raster and the footprint are one answer again.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE RASTER AND THE FOOTPRINT ARE TWO COPIES OF "WHERE IS THE WATER", AND THIS MAKES THEM EQUAL.
        ///     The carve writes a control's level into the raster as it digs (<c>HydrologyInlandCarver</c> stamps
        ///     <c>SurfaceWorldY[cell] = section.SurfaceWorldY</c>), but <see cref="RefitRiverLevelsToTerrain" /> then
        ///     LOWERS the controls afterwards and nothing wrote the new levels back. The two then disagreed by
        ///     whatever the fit had moved - measured on seed 1, the rendered ribbon sat at 32.7 m where the raster
        ///     still claimed 100.83 m over the same cell.
        ///     </para>
        ///     <para>
        ///     It matters because everything that asks "how deep is the water HERE?" reads the RASTER
        ///     (<c>IWorldHydrologyQuery.SampleWaterDepth</c> / <c>TrySampleWater</c>), while everything that DRAWS
        ///     reads the footprint. A stale raster does not look wrong; it silently invents metres of water on dry
        ///     bank, which is what made every river bridge span measure as sitting under 60 m of water and inflated
        ///     each crossing to twice the river's width.
        ///     </para>
        ///     <para>
        ///     NEAREST CONTROL, NOT A RADIUS. A per-control disc sized to the rendered half-width leaves the older,
        ///     WIDER carve corridor holding its pre-refit value - the defect that made the first attempt at this fix
        ///     score worse than the bug. Every river cell is inside some control's catchment by definition, so
        ///     assigning each cell to its nearest control is both complete and single-valued, and it needs no
        ///     knowledge of how wide the corridor happens to be.
        ///     </para>
        ///     <para>
        ///     ASSIGN, DO NOT MAX. A cell shared by two segments is claimed by whichever control is nearer, so the
        ///     published level always belongs to one real control rather than to the highest bidder - maximising
        ///     would rebuild exactly the stale high levels being removed.
        ///     </para>
        ///     <para>
        ///     Rivers only, and only cells the carve already classified as this river's water: the raster is shared
        ///     with the ocean and the lakes and must not be rewritten on their behalf.
        ///     </para>
        /// </remarks>
        /// <returns>How many cells were republished.</returns>
        public int RepublishRiverRaster(LandformField field)
        {
            var plan = SourcePlan;
            if (plan?.WaterClass == null || plan.SurfaceWorldY == null || field?.WorldHeights == null)
                return 0;

            var cell = plan.CellSizeMeters;
            if (cell <= 0.001f)
                return 0;

            // A late bank or coast pass may have raised a lake cell above its own surface. Such a cell is
            // land; unclaim it after every writer so the classification cannot paint dry ground as water.
            ClearDryLakeClaims(plan, field);

            // Every river control, flattened once, so the per-cell search does not walk feature lists.
            var centers = new List<Vector2>(256);
            var levels = new List<float>(256);
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature?.Points == null || feature.Kind != FeatureKind.River)
                    continue;
                for (var i = 0; i < feature.Points.Count; i++)
                {
                    var point = feature.Points[i];
                    if (float.IsNaN(point.SurfaceWorldY))
                        continue;
                    centers.Add(point.CenterXZ);
                    levels.Add(point.SurfaceWorldY);
                }
            }

            if (centers.Count == 0)
                return 0;

            RecordRiverFalls(field);
            var published = 0;
            var cellCount = plan.WaterClass.Length;
            for (var index = 0; index < cellCount; index++)
            {
                if (plan.WaterClass[index] == WorldWaterClass.None)
                {
                    // The class reconcile makes a carved cell dry but leaves the water depth it used to
                    // have; zeroing it keeps the deepest-bed measure from reading water on dry ground.
                    plan.DepthMeters[index] = 0f;
                    continue;
                }

                if (plan.WaterClass[index] != WorldWaterClass.River)
                    continue;

                var xz = new Vector2(
                    plan.OriginXZ.x + (index % plan.Width + 0.5f) * cell,
                    plan.OriginXZ.y + (index / plan.Width + 0.5f) * cell);

                var bestDistSq = float.MaxValue;
                var bestLevel = 0f;
                var nearSq = cell * cell * 16f;
                var lowestNear = float.PositiveInfinity;
                for (var c = 0; c < centers.Count; c++)
                {
                    var dx = centers[c].x - xz.x;
                    var dz = centers[c].y - xz.y;
                    var distSq = dx * dx + dz * dz;
                    if (distSq < bestDistSq)
                    {
                        bestDistSq = distSq;
                        bestLevel = levels[c];
                    }

                    // A river's surface at a cell is the LOWEST level its own reach carries within four cells:
                    // where an upstream control is nearer than the downstream one at a mouth, a step or a
                    // waterfall, using the nearest alone lifts the water over the lower reach it is falling into.
                    if (distSq <= nearSq && levels[c] < lowestNear)
                        lowestNear = levels[c];
                }

                var publishedLevel = float.IsPositiveInfinity(lowestNear) ? bestLevel : lowestNear;
                Debug.Assert(publishedLevel <= bestLevel + 0.001f, "A reach level must not exceed the nearest control.");
                // ONLY LOWER, like the control refit. Before this pass the raster holds the carver's per-cell
                // section level, so a control that is nearest but further upstream must not raise the cell over
                // the level the water was actually dug to.
                var level = CappedLevel(
                    Mathf.Min(plan.SurfaceWorldY[index], publishedLevel), field.WorldHeights[index]);
                plan.SurfaceWorldY[index] = level;
                // Depth follows the surface the plan now publishes. The carve's own stamp takes the MAX of
                // every repair pass, so a level that came down kept the depth of the pass before it - the
                // 366 m "bed" on seed 2 was one of those stale numbers on a cell whose ground is at 18 m.
                plan.DepthMeters[index] = Mathf.Max(0f, plan.SurfaceWorldY[index] - field.WorldHeights[index]);
                published++;
            }

            return published;
        }

        /// <summary>
        ///     ALSO SAMPLING THE MIDPOINT GROUND WAS TRIED HERE AND REVERTED - it is not what the floating water was.
        /// </summary>
        /// <remarks>
        ///     The reasoning was sound: the surface between two controls is a chord, so a control fitted only to the
        ///     ground beneath it leaves the span to either neighbour unfitted. Measured against the rendered curve,
        ///     though, it moved the floating count 326 -> 313 of 722 samples and the WORST case 10.16 -> 12.66 m, i.e.
        ///     slightly worse. The reason is that lowering a level at every convex spot widens the height difference
        ///     between neighbouring segments, and <c>StampSegments</c> takes the DEEPEST claim where two segments cover
        ///     one cell - so a more corrugated profile digs more, not less.
        ///     <para>
        ///     It was also not the defect. The water in the air was a STALE MESH - see
        ///     <c>WorldWaterSystem.FingerprintInlandRequest</c> - and no amount of re-fitting the levels could have
        ///     fixed a mesh that was never rebuilt from them. Re-fitting harder in the face of a stale consumer is how a
        ///     real bug gets a tuning value instead of a fix.
        ///     </para>
        /// </remarks>

        /// <summary>
        ///     Re-imposes the terrain level on every river control, allowing at most
        ///     <paramref name="maxRepairLoweringMeters" /> of accumulated lowering to survive.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     WHY THIS HAS TO RUN BETWEEN CARVE PASSES. <c>CarveWaterFeaturesStage</c> loops
        ///     carve -> validate -> repair -> regrade, and <c>RepairRenderedRibbon</c> may only LOWER a surface.
        ///     Nothing re-derived the terrain level inside that loop - <c>SolveRiverElevations</c> runs once, when the
        ///     footprint is built, before the stage - so every pass carved to a level the previous pass had pushed
        ///     down, and the lowering COMPOUNDED with nothing to stop it. Measured on seed 1: 456 of 1044 stations
        ///     excavated more than 15 m, the worst 141.57 m at the opening edge and 139.00 m at the bed, which is the
        ///     tunnel that was visible in the terrain. Over a 5.7 km course at 4 passes there is no bound on that
        ///     walk at all.
        ///     </para>
        ///     <para>
        ///     BEFORE THE CARVE, NEVER AFTER. Raising a level over ground that has already been excavated leaves the
        ///     bed shallower than the clearance the carve was told to dig - measured in an earlier round as 22
        ///     BedClearance failures at repair-inserted controls - while raising it BEFORE the carve simply means the
        ///     carve digs to the terrain level, which is the whole point.
        ///     </para>
        ///     <para>
        ///     RIVERS ONLY, because a lake's surface is deliberately level rather than terrain-following, and the
        ///     ocean-overlap and carve-skipped controls are left exactly as they are for the same reason
        ///     <c>ApplyBaseLevels</c> leaves them: their level belongs to the sea or to another body of water.
        ///     </para>
        /// </remarks>
        /// <returns>How many controls it raised.</returns>
        public int EnforceTerrainLevel(
            LandformField field, HydrologyProfile profile, float maxRepairLoweringMeters)
        {
            if (field == null || profile == null || !profile.FollowTerrain)
                return 0;

            var ditch = Mathf.Max(0f, profile.DitchDepthMeters);
            var allowance = Mathf.Max(0f, maxRepairLoweringMeters);
            var raised = 0;
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature == null || !feature.IsRiver || feature.Points == null)
                    continue;

                var points = feature.Points;
                for (var i = 0; i < points.Count; i++)
                {
                    var point = points[i];
                    if (point.InOceanOverlap || point.CarveSkipped)
                        continue;

                    var floor = SampleCenterlineGround(field, point) - ditch - allowance;
                    if (point.SurfaceWorldY >= floor)
                        continue;

                    point.SurfaceWorldY = floor;
                    raised++;
                }

                // THEN THE GROUND BETWEEN THE CONTROLS, which is where the water was going under.
                //
                // A control can clear its own floor and the SEGMENT still be buried, because the level between two
                // controls is an interpolation and the land is not. Measured on the seed-1 inlet: 16 of 200 centreline
                // stations sat below the terrain with the worst at -27.50 m, and every one was BETWEEN controls - the
                // controls themselves all cleared. At ~31 m spacing over a 3 km reach there is a lot of land the
                // controls never sample.
                //
                // Sampling each segment's midpoint and lifting BOTH its controls is the smallest change that closes it:
                // the surface then clears the highest ground the segment crosses, which is what the floor rule means
                // when it is applied to a line rather than to a list of points.
                for (var i = 0; i < points.Count - 1; i++)
                {
                    var a = points[i];
                    var b = points[i + 1];
                    if (a.CarveSkipped || b.CarveSkipped)
                        continue;

                    var midpoint = (a.CenterXZ + b.CenterXZ) * 0.5f;
                    var midFloor = SampleGroundAt(field, midpoint) - ditch - allowance;
                    if (float.IsNaN(midFloor))
                        continue;

                    if (a.SurfaceWorldY < midFloor)
                    {
                        a.SurfaceWorldY = midFloor;
                        raised++;
                    }

                    if (b.SurfaceWorldY < midFloor)
                    {
                        b.SurfaceWorldY = midFloor;
                        raised++;
                    }
                }
            }

            return raised;
        }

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

            // NOTHING TO ENFORCE ON A TERRAIN-FOLLOWING SURFACE, and enforcing it here is worse than useless: this
            // pass runs AFTER the carve, so re-clamping would rewrite the levels the terrain was excavated to and
            // leave the plan reporting a surface the ground beneath it does not match. See SolveRiverElevations for
            // why the clamp cannot hold a level that follows the ground.
            if (profile.FollowTerrain)
                return 0;

            var grade = Mathf.Max(0f, profile.MaxDownstreamGrade);
            var moved = 0;
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature == null || !feature.IsRiver || feature.Points.Count < 2)
                    continue;
                moved += ApplyDownstreamConstraint(null, feature.Points, profile, grade);
                // THE TERRAIN FLOOR IS DELIBERATELY NOT RE-APPLIED HERE, and this is the one place that must not
                // forget it. This pass runs AFTER the carve, so it may only ever LOWER a surface: a lower surface
                // over ground that was already excavated is simply a deeper bed, while a RAISED one leaves the bed
                // shallower than the clearance the carve was told to dig. Measured on seed 1: re-imposing the floor
                // here lifted 22 inserted controls and failed BedClearance on every one of them (1.62 m against a
                // 2.00 m limit). The floor's whole purpose is to bound what the carve is ALLOWED to cut, which is
                // decided in SolveRiverElevations, before any terrain moves.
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
            var center = LandformFieldSampling.SampleBilinear(field, point.CenterXZ.x, point.CenterXZ.y);
            return ApplyDiscMin(field, point.CenterXZ, center);
        }

        /// <summary>The same centreline sample for an arbitrary XZ, used to check ground between controls.</summary>
        private static float SampleGroundAt(LandformField field, Vector2 xz)
        {
            var center = LandformFieldSampling.SampleBilinear(field, xz.x, xz.y);
            return ApplyDiscMin(field, xz, center);
        }

        private static float ApplyDiscMin(LandformField field, Vector2 centerXZ, float center)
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

            if (minY == float.MaxValue)
                return center;

            // NEVER MORE THAN ONE CELL OF DROP BELOW THE CENTRE SAMPLE.
            //
            // The disc-min exists so a single stray HIGH cell cannot make the ditch shallower than its depth. It must
            // NOT be allowed to fall off a cliff that happens to lie INSIDE the disc: the surface is then pinned tens
            // of metres under the ground the water actually occupies, and the carve excavates the whole difference.
            // Measured on the live world with the unbounded min: 131.03 m of bed dig, 140.90 m at the opening edge and
            // 117.71 m at the shoulder edge, with 123 of 512 stations cut deeper than 15 m - a canyon, not a channel,
            // and the reason the terrain showed a tunnel.
            //
            // One cell of drop is about a 100% grade across the raster, which is already steeper than any river bank,
            // so this bound cannot bite on a legitimate channel and does bite on a cliff.
            return Mathf.Max(minY, center - field.CellSize);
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

        private static bool IsLakeAt(HydrologyPlan plan, Vector2 worldXZ)
        {
            if (plan?.WaterClass == null)
                return false;
            var x = Mathf.FloorToInt((worldXZ.x - plan.OriginXZ.x) / plan.CellSizeMeters);
            var z = Mathf.FloorToInt((worldXZ.y - plan.OriginXZ.y) / plan.CellSizeMeters);
            if (x < 0 || z < 0 || x >= plan.Width || z >= plan.Height)
                return false;
            return plan.WaterClass[plan.Index(x, z)] == WorldWaterClass.Lake;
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
