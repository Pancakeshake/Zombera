using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Matched inland-water carver. Rasterises terrain from the <b>same medial spline and widths the
    /// Crest ribbon renders</b> (<see cref="InlandWaterFootprintPlan"/>), so the carved hole and the
    /// rendered water can never disagree.
    /// <para>
    /// Per cross-section, measured outward from the spine:
    /// <list type="number">
    /// <item>interior bed, held <c>RequestedBedClearanceMeters</c> below the water surface;</item>
    /// <item>a smooth underwater rise across <c>ShoreBlendWidthMeters</c> up to the surface;</item>
    /// <item>the true shoreline, one concealed band inside the rendered edge;</item>
    /// <item>a concealed edge band where terrain is raised above the surface, so the ribbon ends
    /// buried in land;</item>
    /// <item>an outer blend relaxing back to the original terrain across the shoulder.</item>
    /// </list>
    /// Digging and raising are separate: the bed only ever digs, the bank only ever raises, and both
    /// taper to zero at their outer radius, so nothing beyond the shoulder moves.
    /// </para>
    /// </summary>
    public static class HydrologyInlandCarver
    {
        /// <summary>
        /// How far the raise phase reaches to close ground that sits below the water surface outside the
        /// rendered ribbon. Bounded so a deep basin cannot flatten an unbounded area, and generous enough to
        /// cover the measured worst case (a sample 61.6 m below the surface just outside the waterline).
        /// </summary>
        /// <summary>
        /// How far beyond the bank the raise closure reaches to seal the ground around a ribbon. The water only
        /// exists inside the ribbon, so this only has to cover the ring immediately around it - including past
        /// the end caps, where the lateral concealed band does not reach. It used to be 512 m, which moved
        /// terrain half a kilometre out and was disabled for it.
        /// </summary>
        private const float RaiseClosureReachMeters = 64f;

        /// <summary>Rasterises every feature at full strength.</summary>
        public static void Apply(
            LandformField field,
            HydrologyPlan plan,
            HydrologyProfile profile,
            InlandWaterFootprintPlan footprint,
            bool[] exclusionMask,
            bool markWater,
            bool[] stampedMask = null,
            bool[] interiorBedMask = null) =>
            Apply(field, plan, profile, footprint, exclusionMask, 1f, markWater, stampedMask, interiorBedMask);

        /// <summary>
        /// Rasterises every feature in <paramref name="footprint"/> into the field.
        /// <paramref name="carveStrength"/> scales how far each cell moves toward its target, which
        /// preserves the existing <c>RiverCarveStrength</c> tuning knob; bed clearance is still
        /// guaranteed afterwards by <see cref="HydrologyCarver"/>'s bathymetry pass.
        /// <para>
        /// <paramref name="stampedMask"/>, when supplied, receives every cell this carve claims as
        /// water. <see cref="HydrologyCarver"/> uses it to drop inland classes no feature claimed: the
        /// solver rasterises whole basins and full river courses while this carve only floods the
        /// rendered ribbon minus carve-excluded ground, and the difference stayed classified as water
        /// sitting on terrain nothing had dug - a flat water plane rendered across dry ground.
        /// </para>
        /// </summary>
        public static void Apply(
            LandformField field,
            HydrologyPlan plan,
            HydrologyProfile profile,
            InlandWaterFootprintPlan footprint,
            bool[] exclusionMask,
            float carveStrength,
            bool markWater,
            bool[] stampedMask = null,
            bool[] interiorBedMask = null)
        {
            if (field == null || plan == null || profile == null || footprint == null)
                return;

            var features = footprint.Features;
            if (features == null)
                return;

            var context = new CarveContext(
                field, plan, profile, footprint, exclusionMask,
                Mathf.Clamp01(carveStrength), markWater, stampedMask, null,
                CarvePhase.Dig, null, interiorBedMask);
            context = context.WithConnectionMask(BuildConnectionMask(in context));

            // One pass-wide record of every cell a dig took below the water surface, shared by every feature
            // in this pass (see ApplyFeature). Allocated once per carve, not per feature.
            var globalBedMask = new bool[plan.WaterClass.Length];
            for (var f = 0; f < features.Count; f++)
                ApplyFeature(in context, features[f], globalBedMask);
        }

        /// <summary>
        /// Carves one feature: every dig in the pass, then every raise.
        /// <para>
        /// The two halves are deliberately SEPARATE SWEEPS over the feature instead of a dig-then-raise pair
        /// per feature. A feature's raise must not be able to fill in bed that another feature dug, and with
        /// per-feature pairing an EARLIER feature's raise runs before a LATER feature's dig, so it lifts
        /// ground the later dig then has to cut through. Measured on seed 1 (lake 11237859066800968921 p0,
        /// river 12477357174641768620): the river's bank raise lifted the shared cell to 41.82, the lake dug
        /// its own bed to 36.82 on the same pass, and a neighbouring cell the lake also needed came out at
        /// 41.82 - a metre PROUD of the 40.82 lake surface - which failed the bed-clearance gate on every
        /// repair pass. Deferring the raises makes the result order-independent: every dig lands on natural or
        /// already-dug ground, and every raise then sees the whole pass's bed.
        /// </para>
        /// <para>
        /// <paramref name="globalBedMask"/> records, across the whole pass and every feature, the cells a
        /// dig took below the water surface. It is the cross-feature authority the raise consults (see the
        /// wet-bed vetoes in <see cref="ApplyCell"/>) where the per-feature <c>BedMask</c> cannot help.
        /// </para>
        /// </summary>
        private static void ApplyFeature(
            in CarveContext context,
            InlandWaterFootprintPlan.Feature feature,
            bool[] globalBedMask)
        {
            var points = feature?.Points;
            if (points == null || points.Count == 0)
                return;

            var dig = context.WithPhase(CarvePhase.Dig, globalBedMask);
            ApplyFeatureGeometry(in dig, feature, points);

            // Raises see EVERY feature's bed, so a bank can never fill in water another feature dug. The
            // per-feature BedMask is not used: this is the same test widened from one feature to the pass.
            var raise = context.WithPhase(CarvePhase.Raise, globalBedMask);
            ApplyFeatureGeometry(in raise, feature, points);
        }

        /// <summary>
        /// Re-runs every feature's geometry in RECORD-ONLY mode against an <see cref="InlandWaterCarveProbe"/>,
        /// so a cell the user of this reports as undug names the primitive, feature and phase responsible.
        /// <para>
        /// Writes nothing: no field heights, no plan classes, no masks. The probe decides which cells are
        /// recorded and nothing is walked for any other cell. Pairs with
        /// <c>InlandWaterFootprintPlan.DescribeKernelDigDecisions</c>, which says what the gate EXPECTED; this
        /// says what the carver actually did.
        /// </para>
        /// </summary>
        public static void ApplyWithProbe(
            LandformField field,
            HydrologyPlan plan,
            HydrologyProfile profile,
            InlandWaterFootprintPlan footprint,
            bool[] exclusionMask,
            InlandWaterCarveProbe probe)
        {
            if (field == null || plan == null || profile == null || footprint == null || probe == null)
                return;

            var features = footprint.Features;
            if (features == null)
                return;

            // Allocated so the probe reproduces the production context: the interior-bed record is what the
            // raise consults to avoid filling another feature's bed back in, and a null one would show the
            // veto as unfired when the real run fires it.
            var interiorBed = new bool[plan.WaterClass.Length];
            var context = new CarveContext(
                field, plan, profile, footprint, exclusionMask,
                1f, true, null, null, CarvePhase.Dig, null, interiorBed);
            context = context.WithConnectionMask(BuildConnectionMask(in context)).WithProbe(probe);

            var globalBedMask = new bool[plan.WaterClass.Length];
            for (var f = 0; f < features.Count; f++)
                ApplyFeature(in context, features[f], globalBedMask);
        }

        /// <summary>
        /// Cells where the concealed bank must NOT rise: river mouths, lake inlets/outlets and
        /// confluences. Connected water footprints are treated as one union, so a raised bank can
        /// never dam an inlet or outlet or break height continuity across the join.
        /// </summary>
        private static bool[] BuildConnectionMask(in CarveContext context)
        {
            var features = context.Footprint.Features;
            var field = context.Field;
            var mask = new bool[field.Width * field.Height];
            if (features == null)
                return mask;

            for (var f = 0; f < features.Count; f++)
            {
                var feature = features[f];
                if (feature == null || !feature.IsRiver)
                    continue;

                var points = feature.Points;
                for (var p = 0; p < points.Count; p++)
                {
                    var point = points[p];
                    if (!IsConnection(point))
                        continue;
                    // Suppress the raised bank only where two water bodies ACTUALLY meet. The roles are
                    // authored on the control regardless of geography - a river's last control is tagged
                    // Mouth whenever HasOceanMouth is set, and lake ends are always tagged LakeConnection -
                    // so suppressing on the role alone stripped the bank from stretches that join nothing.
                    // That left the water plane standing proud of the terrain with a vertical wall where a
                    // shoreline belongs, because the raise that lifts terrain to the water surface was
                    // skipped there. A confluence stays unconditional: it is a real topological event
                    // inside the network.
                    if (!IsRealJunction(in context, feature, point))
                        continue;
                    StampDisc(mask, field, point.CenterXZ, ResolveBankRadius(point, context.Profile));
                }
            }

            return mask;
        }

        /// <summary>
        /// True when a connection-flagged control genuinely meets other water: a confluence, ocean within
        /// the bank radius, or another feature's control within the bank radius.
        /// </summary>
        private static bool IsRealJunction(
            in CarveContext context,
            InlandWaterFootprintPlan.Feature feature,
            InlandWaterFootprintPlan.Point point)
        {
            if (point.IsJunction)
                return true;

            var reach = ResolveBankRadius(point, context.Profile);
            if (OceanWithin(context.Plan, context.Field, point.CenterXZ, reach))
                return true;

            var features = context.Footprint.Features;
            if (features == null)
                return false;

            var reachSq = reach * reach;
            for (var f = 0; f < features.Count; f++)
            {
                var other = features[f];
                if (other == null || ReferenceEquals(other, feature))
                    continue;

                var points = other.Points;
                for (var i = 0; i < points.Count; i++)
                {
                    if ((points[i].CenterXZ - point.CenterXZ).sqrMagnitude <= reachSq)
                        return true;
                }
            }

            return false;
        }

        private static bool OceanWithin(
            HydrologyPlan plan,
            LandformField field,
            Vector2 centerXZ,
            float radius)
        {
            if (plan?.WaterClass == null)
                return false;

            var minX = Mathf.FloorToInt((centerXZ.x - radius - field.OriginXZ.x) / field.CellSize);
            var maxX = Mathf.CeilToInt((centerXZ.x + radius - field.OriginXZ.x) / field.CellSize);
            var minZ = Mathf.FloorToInt((centerXZ.y - radius - field.OriginXZ.y) / field.CellSize);
            var maxZ = Mathf.CeilToInt((centerXZ.y + radius - field.OriginXZ.y) / field.CellSize);
            for (var z = minZ; z <= maxZ; z++)
            {
                for (var x = minX; x <= maxX; x++)
                {
                    if (x < 0 || z < 0 || x >= plan.Width || z >= plan.Height)
                        continue;
                    if (plan.WaterClass[plan.Index(x, z)] == WorldWaterClass.Ocean)
                        return true;
                }
            }

            return false;
        }

        private static bool IsConnection(InlandWaterFootprintPlan.Point point) =>
            point.IsJunction ||
            (point.Role & (InlandWaterFootprintPlan.PointRole.Mouth |
                           InlandWaterFootprintPlan.PointRole.LakeConnection |
                           InlandWaterFootprintPlan.PointRole.Junction)) != 0;

        private static void StampDisc(
            bool[] mask,
            LandformField field,
            Vector2 centerXZ,
            float radiusMeters)
        {
            var radius = Mathf.Max(0f, radiusMeters);
            var minX = Mathf.FloorToInt((centerXZ.x - radius - field.OriginXZ.x) / field.CellSize);
            var maxX = Mathf.CeilToInt((centerXZ.x + radius - field.OriginXZ.x) / field.CellSize);
            var minZ = Mathf.FloorToInt((centerXZ.y - radius - field.OriginXZ.y) / field.CellSize);
            var maxZ = Mathf.CeilToInt((centerXZ.y + radius - field.OriginXZ.y) / field.CellSize);
            var radiusSq = radius * radius;

            for (var z = minZ; z <= maxZ; z++)
            {
                for (var x = minX; x <= maxX; x++)
                {
                    if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                        continue;
                    if ((field.CellCenterXZ(x, z) - centerXZ).sqrMagnitude > radiusSq)
                        continue;
                    mask[field.Index(x, z)] = true;
                }
            }
        }

        /// <summary>Immutable per-run state, so the segment/cell helpers stay parameter-light.</summary>
        /// <summary>Which half of a feature's carve is running.</summary>
        private enum CarvePhase
        {
            /// <summary>Dig the bed, classify water, and record the wet bed.</summary>
            Dig = 0,

            /// <summary>Raise the bank everywhere that is not recorded wet bed.</summary>
            Raise = 1
        }

        private readonly struct CarveContext
        {
            public readonly LandformField Field;
            public readonly HydrologyPlan Plan;
            public readonly HydrologyProfile Profile;
            public readonly InlandWaterFootprintPlan Footprint;
            public readonly bool[] ExclusionMask;
            public readonly float Strength;
            public readonly bool MarkWater;
            public readonly bool[] ConnectionMask;

            /// <summary>Receives every cell this carve claims as water (nullable).</summary>
            public readonly bool[] StampedMask;

            /// <summary>Which half of a feature's carve is running. See <see cref="ApplyFeature"/>.</summary>
            public readonly CarvePhase Phase;

            /// <summary>Cells this feature dug below the water surface, i.e. its actual wet bed.</summary>
            public readonly bool[] BedMask;

            /// <summary>Cells dug as the interior bed, where clearance is required (nullable).</summary>
            public readonly bool[] InteriorBedMask;

            /// <summary>Optional record-only listener; null in every normal run (see ApplyWithProbe).</summary>
            public readonly InlandWaterCarveProbe Probe;

            public CarveContext(
                LandformField field,
                HydrologyPlan plan,
                HydrologyProfile profile,
                InlandWaterFootprintPlan footprint,
                bool[] exclusionMask,
                float strength,
                bool markWater,
                bool[] stampedMask,
                bool[] connectionMask,
                CarvePhase phase,
                bool[] bedMask,
                bool[] interiorBedMask,
                InlandWaterCarveProbe probe = null)
            {
                Field = field;
                Plan = plan;
                Profile = profile;
                Footprint = footprint;
                ExclusionMask = exclusionMask;
                Strength = strength;
                MarkWater = markWater;
                ConnectionMask = connectionMask;
                StampedMask = stampedMask;
                Phase = phase;
                BedMask = bedMask;
                InteriorBedMask = interiorBedMask;
                Probe = probe;
            }

            /// <summary>Same context plus the resolved connection mask.</summary>
            public CarveContext WithConnectionMask(bool[] connectionMask) =>
                new(Field, Plan, Profile, Footprint, ExclusionMask, Strength, MarkWater, StampedMask,
                    connectionMask, Phase, BedMask, InteriorBedMask, Probe);

            /// <summary>Same context in another carve phase, sharing the feature's bed mask.</summary>
            public CarveContext WithPhase(CarvePhase phase, bool[] bedMask) =>
                new(Field, Plan, Profile, Footprint, ExclusionMask, Strength, MarkWater, StampedMask,
                    ConnectionMask, phase, bedMask, InteriorBedMask, Probe);

            /// <summary>Same context with a record-only probe attached.</summary>
            public CarveContext WithProbe(InlandWaterCarveProbe probe) =>
                new(Field, Plan, Profile, Footprint, ExclusionMask, Strength, MarkWater, StampedMask,
                    ConnectionMask, Phase, BedMask, InteriorBedMask, probe);
        }

        /// <summary>Runs every segment and control disc of a feature in the context's current phase.</summary>
        private static void ApplyFeatureGeometry(
            in CarveContext context,
            InlandWaterFootprintPlan.Feature feature,
            System.Collections.Generic.List<InlandWaterFootprintPlan.Point> points)
        {
            if (points.Count == 1)
            {
                ApplySegment(in context, feature, points[0], points[0]);
                return;
            }

            var segmentCount = feature.Closed ? points.Count : points.Count - 1;
            for (var i = 0; i < segmentCount; i++)
            {
                ApplySegment(
                    in context, feature, points[i], points[(i + 1) % points.Count],
                    primitiveIndex: i);
            }

            // Also stamp a disc at every control. The ribbon is otherwise a union of capsules along the
            // spine, and a capsule union does not cover the OUTSIDE of a sharp bend: with controls 26-61 m
            // apart and a 17 m interior bed radius, cells beside a control can sit further than the bed
            // radius from both adjacent segments, so nothing ever digs them - while validation, which
            // probes around the control itself, correctly expects a bed there. Digging and raising are both
            // monotone, so the overlap is harmless.
            // The spine chord comes from the plan, which is also what the end-cap cut and the gate's diagnostics
            // measure against. Deriving it here as well let the three drift.
            InlandWaterFootprintPlan.ResolveSpine(
                points, out var spineOrigin, out var spineAxis, out var spineLength);
            for (var i = 0; i < points.Count; i++)
            {
                ApplySegment(
                    in context, feature, points[i], points[i],
                    spineOrigin, spineAxis, spineLength,
                    clipStart: !feature.Closed && i == 0,
                    clipEnd: !feature.Closed && i == points.Count - 1,
                    primitiveIndex: i,
                    controlDisc: true);
            }
        }

        private static void ApplySegment(
            in CarveContext context,
            InlandWaterFootprintPlan.Feature feature,
            InlandWaterFootprintPlan.Point a,
            InlandWaterFootprintPlan.Point b,
            Vector2 spineOriginXZ = default,
            Vector2 spineAxisXZ = default,
            float spineLengthMeters = 0f,
            bool clipStart = false,
            bool clipEnd = false,
            int primitiveIndex = -1,
            bool controlDisc = false)
        {
            var field = context.Field;
            var profile = context.Profile;
            var probe = context.Probe;
            var primitive = probe != null
                ? controlDisc ? "disc" + primitiveIndex : "seg" + primitiveIndex
                : null;
            var outerRadius = Mathf.Max(ResolveBankRadius(a, profile), ResolveBankRadius(b, profile));
            if (outerRadius <= 0f)
                return;

            // The raise phase reaches much further than the dig. Its job is to close the ring of basin floor
            // that sits below the water surface outside the rendered ribbon, so the water's edge lands on
            // ground at the water's own level rather than on a step. The dig must NOT be widened with it:
            // that would excavate beyond the wet footprint. Bounded, because a deep basin could otherwise
            // flatten an unbounded area.
            if (context.Phase == CarvePhase.Raise)
                outerRadius = Mathf.Max(outerRadius, RaiseClosureReachMeters);

            var segment = b.CenterXZ - a.CenterXZ;
            var lengthSq = segment.sqrMagnitude;
            var isRiver = feature.Kind == InlandWaterFootprintPlan.FeatureKind.River;
            // Both kinds share the land-elevation ceiling. Bathymetry already refuses to maintain a bed
            // above it, so exempting lakes here only produced high-altitude "lakes" that were classified
            // as water, never dug, and therefore rendered a flat plane across uncarved mountains.
            var ceiling = context.Footprint.CarveCeilingWorldY;

            // Segment-local bounds only: never a full-map pass.
            var minX = Mathf.FloorToInt((Mathf.Min(a.CenterXZ.x, b.CenterXZ.x) - outerRadius - field.OriginXZ.x) / field.CellSize);
            var maxX = Mathf.CeilToInt((Mathf.Max(a.CenterXZ.x, b.CenterXZ.x) + outerRadius - field.OriginXZ.x) / field.CellSize);
            var minZ = Mathf.FloorToInt((Mathf.Min(a.CenterXZ.y, b.CenterXZ.y) - outerRadius - field.OriginXZ.y) / field.CellSize);
            var maxZ = Mathf.CeilToInt((Mathf.Max(a.CenterXZ.y, b.CenterXZ.y) + outerRadius - field.OriginXZ.y) / field.CellSize);

            for (var z = minZ; z <= maxZ; z++)
            {
                for (var x = minX; x <= maxX; x++)
                {
                    if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                        continue;
                    if (x >= context.Plan.Width || z >= context.Plan.Height)
                        continue;

                    var cellIndex = field.Index(x, z);
                    if (context.ExclusionMask != null &&
                        cellIndex < context.ExclusionMask.Length &&
                        context.ExclusionMask[cellIndex])
                        continue;

                    // Ownership: a feature never RECLASSIFIES another's water, but it must still be able
                    // to DIG it. A lake and a river share their junction cells, and skipping them outright
                    // let the river's shallower clearance stand where the lake requires a deeper one - the
                    // lake's bed-clearance gate then failed on cells the river had already dug (measured:
                    // 0.59 m short at a seed-1 lake Source/LakeConnection control). Digging is monotone
                    // (it only lowers), so allowing both to dig simply means the DEEPER requirement wins,
                    // which is correct for one connected body of water.
                    var planIndex = context.Plan.Index(x, z);
                    var owned = context.Plan.WaterClass[planIndex];
                    if (owned == WorldWaterClass.Ocean)
                        continue;
                    var ownedByOtherKind =
                        isRiver ? owned == WorldWaterClass.Lake : owned == WorldWaterClass.River;

                    var before = field.WorldHeights[cellIndex];
                    if (before > ceiling)
                        continue;

                    var center = field.CellCenterXZ(x, z);
                    var spanLength = Mathf.Sqrt(lengthSq);
                    var along = spanLength <= 0.0001f
                        ? 0f
                        : Vector2.Dot(center - a.CenterXZ, segment / spanLength);
                    var t = spanLength <= 0.0001f ? 0f : Mathf.Clamp01(along / spanLength);
                    var distance = (center - (a.CenterXZ + segment * t)).magnitude;

                    // LAKES ONLY. `distance` is measured to the CLAMPED segment, so applying a lake's
                    // cross-section beyond an endpoint excavates a DISC of the bed radius out past the end cap -
                    // measured on seed 1, 246 m of bed dug 4 m under the water beyond each end, which the raise
                    // closure then refuses to fill because it is the feature's own wet bed. The water only exists
                    // along the ribbon, so the bed only has to exist there. Rivers keep the old behaviour: their
                    // corridor is expected to reach past a segment end (a mouth, a confluence).
                    if (!isRiver && context.Phase != CarvePhase.Raise && spanLength > 0.0001f)
                    {
                        var endBand = field.CellSize;
                        if (along < -endBand || along > spanLength + endBand)
                            continue;
                    }

                    // END CONTROL DISCS (lakes): a degenerate disc has no axis of its own, so this pass used to
                    // excavate a FULL disc around every control - including the two END controls, where the
                    // outward half lies outside the rendered ribbon entirely. Measured on seed 1: a flat shelf
                    // exactly `surface - MinLakeBedDepthBelowSea` (4 m under the water) running the whole bed
                    // radius past every lake end, recorded as the feature's own wet bed, so the raise closure
                    // refused to fill it back and the level water plane stood proud of the ground at the ends -
                    // "the water is higher than terrain".
                    //
                    // The DISC keeps one cell of margin past the cut: the end control's bed-clearance gate samples
                    // a bilinear kernel, so dropping the cells just outside the cut pulls natural ground into the
                    // sample and fails the gate (measured: lake 16866478259999836511 point 0 read 1.51 m against a
                    // 4.00 m limit). The CLAIM, however, stops exactly at the cut - a claimed cell beyond it is
                    // interior-bed flagged and ApplyInlandBathymetry re-digs it to the lake clearance after the
                    // closure raise, which is what left a 4 m pit strip in front of every lake end.
                    var pastCut = false;
                    var section = ResolveCrossSection(a, b, t, profile, field.CellSize, isRiver);
                    if (!isRiver && spineLengthMeters > 0.0001f && (clipStart || clipEnd))
                    {
                        // The cut itself lives on the plan, so the clearance gate can apply the same rule when
                        // deciding whether a cell it judged was one the carve was ever allowed to dig.
                        var clipped = InlandWaterFootprintPlan.IsPastLakeEndCut(
                            clipStart, clipEnd, center, spineOriginXZ, spineAxisXZ, spineLengthMeters,
                            field.CellSize);
                        if (probe != null)
                        {
                            // Record BEFORE the clip can skip the cell. This is the one judgment a reconstructed
                            // diagnostic cannot recover: a cell inside the cross-section but outside the
                            // primitive's own span is skipped with no trace anywhere else in the process.
                            RecordProbeVerdict(
                                in context, probe, cellIndex, feature.StableId, primitive,
                                distance, along, clipped, false, false, false,
                                in section, false, false, false, false);
                        }

                        if (clipped)
                            continue;

                        var spineAlong = Vector2.Dot(center - spineOriginXZ, spineAxisXZ);
                        pastCut = (clipStart && spineAlong < 0f) || (clipEnd && spineAlong > spineLengthMeters);
                    }

                    var outside = ResolveOutsideWaterMeters(along, spanLength, distance, in section);
                    // The ribbon only exists between its two end caps, so that is the only place a lake may be
                    // claimed as water (see the claim guard in ApplyCell). Rivers span past their segment ends.
                    // NO end band here: the dig reaches one cell past the cut so the rasterised bed stays whole,
                    // but a cell beyond the cut that is CLAIMED is then interior-bed flagged and
                    // ApplyInlandBathymetry re-digs it to `surface - MinLakeBedDepthBelowSea` AFTER the closure
                    // raise - which is exactly the 16 m pit strip left in front of every lake end. Claimed water
                    // stops at the cut; the ground beyond it belongs to the raise.
                    var insideSpan = isRiver || (along >= 0f && along <= spanLength);
                    // Cells the end disc dug only to keep the bed-clearance kernel whole are still claimed (so a
                    // neighbouring segment's raise keeps treating them as this feature's bed), but they are kept
                    // OUT of the interior-bed mask: that mask is what lets ApplyInlandBathymetry re-dig a cell to
                    // `surface - MinLakeBedDepthBelowSea`, and re-digging these after the closure raised them is
                    // exactly the 4 m pit strip that left the water standing proud of the ground at the ends.
                    var claimInside = insideSpan;
                    if (distance > section.BankRadius)
                    {
                        // The raise phase must reach past the shoulder to close ground sitting below the
                        // water surface outside the ribbon - that ring is the vertical face at the lake's
                        // edge. The dig phase keeps the shoulder limit, since widening it would excavate
                        // beyond the wet footprint. Without this the closure code in ApplyCell is
                        // unreachable: this guard discards the cell first.
                        if (context.Phase != CarvePhase.Raise || outside > RaiseClosureReachMeters)
                            continue;
                    }

                    ApplyCell(
                        in context, cellIndex, planIndex, before, distance, outside, claimInside, pastCut,
                        in section, isRiver, ownedByOtherKind, feature.StableId, probe, primitive, along);
                }
            }
        }

        /// <summary>
        /// Distance in metres from this cell to the EDGE of the rendered wet footprint, zero inside it.
        /// <para>
        /// The raise closure has to seal the ground around the whole water boundary, and the boundary is not a
        /// line: it is the ribbon's two sides PLUS the flat cut across the full width at each end cap. Measuring
        /// from the clamped centreline (plain <paramref name="distance"/>) collapses to the end POINT beyond a
        /// cap, so the closure covered only a 64 m disc around the tip and refused the rest of the cut face -
        /// measured on seed 1, a level lake whose water stood proud of a shelf 4 m below it for 200 m past each
        /// end while the sides were sealed. Here the forward offset past the cap and the lateral offset past the
        /// side are combined, so a cell just in front of the cut is 1-64 m from the edge at every width.
        /// </para>
        /// </summary>
        private static float ResolveOutsideWaterMeters(
            float along,
            float spanLength,
            float distanceToSegment,
            in CrossSection section)
        {
            var beyond = along < 0f ? -along : along > spanLength ? along - spanLength : 0f;
            var lateral = Mathf.Sqrt(Mathf.Max(0f, distanceToSegment * distanceToSegment - beyond * beyond));
            var edge = Mathf.Max(section.ConcealedRadius, section.ShorelineRadius);
            if (lateral <= edge)
                return beyond;

            var overshoot = lateral - edge;
            return Mathf.Sqrt(beyond * beyond + overshoot * overshoot);
        }

        /// <summary>
        /// Applies the dig and the bank raise for one cell. They are deliberately independent: a dig
        /// only lowers, a raise only lifts, so overlapping segments cannot fight each other.
        /// <paramref name="outsideWaterMeters"/> is the distance to the water's edge (zero inside it) and is
        /// what the closure reach is measured against, so the ring is sealed around the end faces too.
        /// <paramref name="insideSpan"/> is false past a segment end, where the ribbon renders no water.
        /// <paramref name="endKernelOnly"/> marks a cell an end control's disc dug past the cut purely to keep the
        /// bed-clearance kernel whole - it must not be published as interior bed.
        /// <paramref name="ownedByOtherKind"/> means another inland feature already classifies this cell
        /// as its water; the dig still applies (the deeper requirement must win) but the classification,
        /// surface and depth stay with the owner.
        /// </summary>
        private static void ApplyCell(
            in CarveContext context,
            int cellIndex,
            int planIndex,
            float before,
            float distance,
            float outsideWaterMeters,
            bool insideSpan,
            bool endKernelOnly,
            in CrossSection section,
            bool isRiver,
            bool ownedByOtherKind,
            ulong featureId,
            InlandWaterCarveProbe probe,
            string primitive,
            float along)
        {
            var field = context.Field;
            var probeDigs = false;
            var probeHardFloor = false;
            var probeRaises = false;
            if (context.Phase == CarvePhase.Raise)
            {
                // Raise only. Bank raising deliberately ignores carveStrength: RiverCarveStrength tunes how
                // hard the bed is dug, but the freeboard guarantee is a correctness requirement, not a look
                // - scaling it would leave low perimeter terrain short of the surface and fail the
                // perimeter gate.
                var raiseTo = ResolveRaiseTarget(distance, in section, out var raisesOnly);
                probeRaises = raisesOnly;
                if (!raisesOnly)
                {
                    // RAISE CLOSURE, beyond the bank. The cross-section has no raise of its own out here, so
                    // ground sitting below the water surface just outside the ribbon is what lets a level water
                    // plane stand proud of the terrain as a wall - including past the end caps, where there is no
                    // lateral concealed band at all, and over a plateau that happens to sit flush with the lake's
                    // level. Lift it to the water plus freeboard so the shore contains the water.
                    //
                    // This was disabled because it introduced a fresh 0.27 m uphill overshoot that ribbon repair
                    // could not flatten. That reason is gone: lakes are now exempt from the ribbon uphill gate and
                    // its fixpoint (their surface is deliberately level and their samples are skipped anyway), so
                    // nothing consumes the runs this creates.
                    //
                    // Bounded well short of the old 512 m: the water only exists inside the ribbon, so the ring
                    // that has to be sealed is the one immediately around it, not half a kilometre of terrain.
                    // Measured from the water's EDGE, so the ring closes across the full width in front of each
                    // end cap as well as along the sides.
                    //
                    // LAKES ONLY. The closure exists to contain a LEVEL water plane over a wide ribbon; a river's
                    // corridor is expected to leave its shoulder untouched (Carve_RiverCorridor_KeepsWetFootprint-
                    // ClearAndShoulderUntouched asserts exactly that), and lifting a river's shoulder changes its
                    // graded banks.
                    //
                    // MEASURED, so do not "fix" this by deleting the isRiver check: enabling it for rivers lifts
                    // ground out to RaiseClosureReachMeters (64 m) and does NOT reduce the perimeter freeboard
                    // shortfall at all (23.66 -> 27.39 m across a 7-river map). The river bank is already raised to
                    // Surface + Freeboard AT the rendered edge by ResolveRaiseTarget, which ramps to its peak at
                    // CrossSection.ConcealedRadius - i.e. at TargetWetHalfWidth. Adding an apron on top of a ramp
                    // that already peaks in the right place is not the missing piece.
                    if (isRiver || section.Freeboard <= 0f || outsideWaterMeters > RaiseClosureReachMeters)
                    {
                        if (probe != null)
                            RecordProbeVerdict(
                                in context, probe, cellIndex, featureId, primitive,
                                distance, along, false, false, false, false,
                                in section, false, false, raisesOnly, false,
                                outsideWaterMeters,
                                isRiver ? "riverNoClosure"
                                : section.Freeboard <= 0f ? "noFreeboard" : "beyondClosureReach");
                        return;
                    }

                    raiseTo = section.SurfaceWorldY + section.Freeboard;
                    probeRaises = true;
                }

                if (IsConnectionCell(in context, cellIndex))
                {
                    if (probe != null)
                        RecordProbeVerdict(
                            in context, probe, cellIndex, featureId, primitive,
                            distance, along, false, false, false, false,
                            in section, false, false, probeRaises, false,
                            outsideWaterMeters, "connectionCell");
                    return;
                }

                // The feature's own wet bed, recorded across ALL of its segments in phase 1. Raising it
                // would lift the channel back above the water.
                //
                // Scoped to the water's OWN footprint: the dig reaches one cell past the end cut to keep the
                // rasterised bed whole there, and those cells - outside the footprint, so not wet at all - were
                // recorded as bed and then refused a raise. Measured on seed 1 that left a 4 m pit strip right in
                // front of a lake's end cut, i.e. the water's edge standing proud of it. Outside the footprint the
                // veto has nothing to protect, so the closure is allowed to seal it.
                if (context.BedMask != null && cellIndex < context.BedMask.Length &&
                    context.BedMask[cellIndex] && outsideWaterMeters <= 0f)
                {
                    if (probe != null)
                        RecordProbeVerdict(
                            in context, probe, cellIndex, featureId, primitive,
                            distance, along, false, false, false, false,
                            in section, false, false, probeRaises, false,
                            outsideWaterMeters, "ownWetBedVeto");
                    return;
                }

                // ANY FEATURE'S wet bed. `BedMask` above is this feature's own record, and it is only consulted
                // INSIDE the water's edge - so a bank raise was free to fill in a bed the dig had already put
                // below the surface, and because the raise is applied with Mathf.Max it wins outright over the
                // dig. Measured on seed 1 (lake 11237859066800968921 p0): the lake dug its bed to 36.82, then
                // a raise on the same cell lifted it to 41.82 - a metre PROUD of the 40.82 lake surface -
                // which is the floating-plane class this file exists to prevent, and it failed the
                // bed-clearance gate on every repair pass.
                //
                // `InteriorBedMask` is the pass-wide record of that bed (the same one
                // ApplyInlandBathymetry tops up), so it is the right authority: a cell it names is bed,
                // whoever dug it. Deliberately NOT scoped to `outsideWaterMeters <= 0`: that scope is what let
                // the fill-in happen. Terrain below the water surface is water, so nothing may raise it back
                // above the surface, inside the ribbon or out. The end-disc cells that must stay raisable are
                // already excluded from this mask by the dig (see endKernelOnly in ApplyCell), so the end seal
                // is unaffected.
                if (context.InteriorBedMask != null &&
                    cellIndex < context.InteriorBedMask.Length && context.InteriorBedMask[cellIndex])
                {
                    if (probe != null)
                        RecordProbeVerdict(
                            in context, probe, cellIndex, featureId, primitive,
                            distance, along, false, false, false, false,
                            in section, false, false, probeRaises, false,
                            outsideWaterMeters, "dugWetBedVeto");
                    return;
                }

                field.WorldHeights[cellIndex] = Mathf.Max(field.WorldHeights[cellIndex], raiseTo);
                if (probe != null)
                    RecordProbeVerdict(
                        in context, probe, cellIndex, featureId, primitive,
                        distance, along, false, false, false, false,
                        in section, false, false, probeRaises, false,
                        outsideWaterMeters, null, true);
                return;
            }

            var target = ResolveDigTarget(distance, in section, out var digs, out var hardFloor);
            probeDigs = digs;
            probeHardFloor = hardFloor;
            if (digs)
            {
                // The interior bed is a hard floor. RiverCarveStrength grades the bank, but it must not
                // leave the bed shallower than its configured clearance: the previous carver clamped to
                // surface - clearance unconditionally, and bed-clearance validation depends on it.
                var dug = hardFloor ? target : Mathf.Lerp(before, target, context.Strength);
                field.WorldHeights[cellIndex] = Mathf.Min(field.WorldHeights[cellIndex], dug);

                // Publish the interior bed - cells dug to the hard floor, i.e. where clearance is genuinely
                // required - so bathymetry can scope its top-up there instead of re-digging the whole wet
                // footprint and flattening the shore blend that rises back to the water surface. Cells the end
                // disc dug ONLY to keep the end control's bed-clearance kernel whole are excluded: they lie
                // beyond the ribbon's cut, the closure raises them above the water, and re-digging them to the
                // lake clearance is what put a 4 m pit strip in front of every lake end.
                if (hardFloor && !endKernelOnly && context.InteriorBedMask != null &&
                    planIndex < context.InteriorBedMask.Length)
                    context.InteriorBedMask[planIndex] = true;

                // Record the feature's actual wet bed for the raise phase. Measured after digging, so a
                // graded shore cell that RiverCarveStrength left above the surface does not count.
                if (context.BedMask != null && cellIndex < context.BedMask.Length &&
                    field.WorldHeights[cellIndex] < section.SurfaceWorldY)
                    context.BedMask[cellIndex] = true;
            }

            // LAKES ONLY: never claim a cell beyond the segment's own span. `distance` is measured to the
            // CLAMPED segment, so a cell sitting out past an end cap is within the shoreline radius and used to be
            // claimed as this lake's water - the plan then believed water existed where the ribbon renders none,
            // ApplyInlandBathymetry dug it to exactly `surface - MinLakeBedDepthBelowSea` (measured on seed 1: a flat
            // 4 m shelf running 200 m past every lake end), and the raise closure refused to fill it back because
            // the cell was the feature's OWN wet bed. That shelf is the ground the water plane stood proud of.
            // Rivers keep the old behaviour: their corridor is expected to reach past a segment end.
            if (ownedByOtherKind || !context.MarkWater || distance > section.ShorelineRadius || !insideSpan)
            {
                if (probe != null)
                    RecordProbeVerdict(
                        in context, probe, cellIndex, featureId, primitive,
                        distance, along, false, false, false, ownedByOtherKind,
                        in section, probeDigs, probeHardFloor, false, false,
                        outsideWaterMeters,
                        ownedByOtherKind ? "ownedByOtherKind"
                        : !context.MarkWater ? "noMarkWater"
                        : distance > section.ShorelineRadius ? "beyondShoreline" : "outsideSpan",
                        probeDigs);
                return;
            }

            // Claim the cell for this feature's ribbon. Reaching here means the carve was allowed to
            // touch it and the cell is inside the rendered wet footprint, so
            // HydrologyCarver.ApplyInlandBathymetry will hold its bed clearance afterwards. Claiming is
            // deliberately NOT conditioned on the depth this pass reached: RiverCarveStrength grades the
            // shore band, and refusing a weakly-dug cell would deny it the bathymetry top-up that builds
            // the channel.
            if (context.StampedMask != null && planIndex < context.StampedMask.Length)
                context.StampedMask[planIndex] = true;

            var plan = context.Plan;
            plan.WaterClass[planIndex] = isRiver ? WorldWaterClass.River : WorldWaterClass.Lake;
            plan.SurfaceWorldY[planIndex] = section.SurfaceWorldY;
            plan.DepthMeters[planIndex] = Mathf.Max(
                plan.DepthMeters[planIndex],
                section.SurfaceWorldY - field.WorldHeights[cellIndex]);
            if (probe != null)
                RecordProbeVerdict(
                    in context, probe, cellIndex, featureId, primitive,
                    distance, along, false, false, false, false,
                    in section, probeDigs, probeHardFloor, false, true,
                    outsideWaterMeters, null, true);
        }

        /// <summary>
        /// True when the plan already classifies this cell as THIS feature kind's water, i.e. a segment of
        /// this same feature has already made it wet bed.
        /// <para>
        /// The bank raise exists to bury the ribbon EDGE in land, so it must never lift wet bed back above
        /// the water. Digging and raising are applied per segment and the interpolated sections differ, so
        /// a cell inside a WIDE segment's bed can sit beyond a NARROWER neighbouring segment's
        /// <c>raiseStart</c> and be lifted - leaving land inside the water. Measured on seed 1: river
        /// 9624064397226516888 control 28, 2.35 m short, its cell 0.35 m above its own surface and above
        /// the 120 m land-elevation ceiling so the bathymetry pass would not re-dig it. That was the last
        /// thing blocking the classification reconcile.
        /// </para>
        /// </summary>
        private static bool IsWetBedForOwner(in CarveContext context, int planIndex, bool isRiver)
        {
            if (!context.MarkWater || context.Plan?.WaterClass == null)
                return false;
            if (planIndex < 0 || planIndex >= context.Plan.WaterClass.Length)
                return false;

            var waterClass = context.Plan.WaterClass[planIndex];
            return isRiver ? waterClass == WorldWaterClass.River : waterClass == WorldWaterClass.Lake;
        }

        /// <summary>True inside a river mouth / lake connection / confluence, where banks stay open.</summary>
        private static bool IsConnectionCell(in CarveContext context, int cellIndex) =>
            context.ConnectionMask != null &&
            cellIndex >= 0 &&
            cellIndex < context.ConnectionMask.Length &&
            context.ConnectionMask[cellIndex];

        /// <summary>
        /// Terrain the bed pulls down to. The bed radius holds the configured clearance; the shore
        /// band rises smoothly to the surface, which places the true waterline at
        /// <see cref="CrossSection.ShorelineRadius"/>.
        /// </summary>
        private static float ResolveDigTarget(
            float distance,
            in CrossSection section,
            out bool digs,
            out bool hardFloor)
        {
            if (distance <= section.BedRadius)
            {
                digs = true;
                hardFloor = true;
                return section.BedWorldY;
            }

            if (distance > section.ShorelineRadius)
            {
                digs = false;
                hardFloor = false;
                return 0f;
            }

            digs = true;
            hardFloor = false;
            var rise = SmoothStep(Mathf.InverseLerp(section.BedRadius, section.ShorelineRadius, distance));
            return Mathf.Lerp(section.BedWorldY, section.SurfaceWorldY, rise);
        }

        /// <summary>
        /// Terrain the concealed bank lifts to. The raise ramps up across the concealed band and back
        /// to zero across the shoulder, so it never disturbs terrain beyond
        /// <see cref="CrossSection.BankRadius"/>.
        /// </summary>
        private static float ResolveRaiseTarget(float distance, in CrossSection section, out bool raises)
        {
            // The bank must start OUTSIDE the interior bed, not at the shoreline. The rasterisation
            // floor can make BedRadius exceed ShorelineRadius (bed 16m vs shoreline 2.04m on a
            // repair-shrunk control), and starting the ramp at the shoreline then draped the whole
            // shoulder ramp across the dug channel - the raise is applied with Mathf.Max, so it lifted
            // the bed straight back up and the bed gate correctly failed on it.
            var raiseStart = Mathf.Max(section.BedRadius, section.ShorelineRadius);
            var concealed = Mathf.Max(section.ConcealedRadius, raiseStart);
            if (section.Freeboard <= 0f || distance <= raiseStart)
            {
                raises = false;
                return 0f;
            }

            float ramp;
            if (distance <= concealed)
                ramp = SmoothStep(Mathf.InverseLerp(raiseStart, concealed, distance));
            else if (distance <= section.BankRadius)
                ramp = 1f - SmoothStep(Mathf.InverseLerp(concealed, section.BankRadius, distance));
            else
            {
                raises = false;
                return 0f;
            }

            raises = true;
            return section.SurfaceWorldY + section.Freeboard * ramp;
        }

        /// <summary>One interpolated cross-section between two footprint control points.</summary>
        private readonly struct CrossSection
        {
            public readonly float SurfaceWorldY;
            public readonly float BedWorldY;
            public readonly float BedRadius;
            public readonly float ShorelineRadius;
            public readonly float ConcealedRadius;
            public readonly float BankRadius;
            public readonly float Freeboard;

            public CrossSection(
                float surfaceWorldY,
                float bedWorldY,
                float bedRadius,
                float shorelineRadius,
                float concealedRadius,
                float bankRadius,
                float freeboard)
            {
                SurfaceWorldY = surfaceWorldY;
                BedWorldY = bedWorldY;
                BedRadius = bedRadius;
                ShorelineRadius = shorelineRadius;
                ConcealedRadius = concealedRadius;
                BankRadius = bankRadius;
                Freeboard = freeboard;
            }
        }

        private static CrossSection ResolveCrossSection(
            InlandWaterFootprintPlan.Point a,
            InlandWaterFootprintPlan.Point b,
            float t,
            HydrologyProfile profile,
            float cellSize,
            bool isRiver)
        {
            var surface = Mathf.Lerp(a.SurfaceWorldY, b.SurfaceWorldY, t);
            var clearance = Mathf.Max(0.25f, Mathf.Lerp(
                a.RequestedBedClearanceMeters, b.RequestedBedClearanceMeters, t));
            var shoreline = Mathf.Lerp(
                InlandWaterFootprintPlan.ResolveShorelineHalfWidth(a, profile),
                InlandWaterFootprintPlan.ResolveShorelineHalfWidth(b, profile), t);
            var concealed = Mathf.Lerp(
                a.TargetWetHalfWidthMeters, b.TargetWetHalfWidthMeters, t);
            var bank = Mathf.Lerp(ResolveBankRadius(a, profile), ResolveBankRadius(b, profile), t);
            var freeboard = Mathf.Lerp(
                InlandWaterFootprintPlan.ResolveBankFreeboard(a, profile),
                InlandWaterFootprintPlan.ResolveBankFreeboard(b, profile), t);

            // Interior bed radius comes from the footprint, resolved once at build time, so the carve
            // and the bed-clearance validation agree on where clearance is actually required.
            var bed = Mathf.Min(
                Mathf.Lerp(
                    InlandWaterFootprintPlan.ResolveInteriorBedHalfWidth(a, profile),
                    InlandWaterFootprintPlan.ResolveInteriorBedHalfWidth(b, profile),
                    t),
                shoreline);

            // Authored bed fraction. Rivers and lakes have SEPARATE knobs (see ResolveTunedBedHalfWidth): a lake
            // keeps its classic shore-blend bed unless the lake override is explicitly set.
            var tuned = InlandWaterFootprintPlan.ResolveTunedBedHalfWidth(
                t <= 0.5f ? a : b, profile, isRiver);
            if (tuned >= 0f)
                bed = Mathf.Min(tuned, shoreline);

            // Rasterisation floor. Repair can shrink a control's half-width below one cell (observed:
            // halfWidth 2.00m against a 16m cell), and a bed that narrow reaches NO cell centre - so
            // the channel is never excavated and the bed gate correctly fails on a stretch repair has
            // effectively deleted. Widening the BED the carver digs is the narrow fix: it changes
            // neither the plan's widths, the rendered ribbon, nor the bank bounds, which is what keeps
            // this inside the plan's "defer all river-width and RadiusMultiplier changes".
            var bedFloor = profile != null && profile.RiverCarveTuning != null
                ? cellSize * profile.RiverCarveTuning.BedFloorCells
                : cellSize;
            if (bedFloor > 0f)
                bed = Mathf.Min(Mathf.Max(bed, bedFloor), Mathf.Max(bank, concealed));
            return new CrossSection(
                surface,
                surface - clearance,
                bed,
                shoreline,
                Mathf.Max(concealed, shoreline),
                Mathf.Max(bank, concealed),
                Mathf.Max(0f, freeboard));
        }

        /// <summary>Outer edge of the carve: the rendered wet extent plus the shoulder.</summary>
        private static float ResolveBankRadius(InlandWaterFootprintPlan.Point point, HydrologyProfile profile)
        {
            if (point == null)
                return 0f;

            var shoulder = point.BankShoulderMeters > 0f
                ? point.BankShoulderMeters
                : profile != null ? profile.CarveShoulderWidthMeters : 0f;
            var tuning = profile != null ? profile.RiverCarveTuning : null;
            if (tuning != null && point.BankShoulderMeters <= 0f)
                shoulder = tuning.BankShoulderMeters;
            return Mathf.Max(0f, point.TargetWetHalfWidthMeters) + Mathf.Max(0f, shoulder);
        }

        /// <summary>
        /// Records one reconstructed primitive judgment for a probed cell, or does nothing when no probe is
        /// attached (every normal run). A primitive is recorded when it reached the cell - anything beyond its
        /// own cross-section is "not relevant" rather than "rejected", which keeps the log readable.
        /// <para>
        /// <paramref name="spanClipped"/> is the exception and is always recorded when the probe asks: that cell
        /// was inside the cross-section yet skipped by a SPAN clip, which is exactly the case this diagnostic
        /// exists to make visible - so <see cref="ApplySegment"/> records it before the clip runs.
        /// </para>
        /// </summary>
        private static void RecordProbeVerdict(
            in CarveContext context,
            InlandWaterCarveProbe probe,
            int cellIndex,
            ulong featureId,
            string primitive,
            float distance,
            float along,
            bool spanClipped,
            bool aboveCeiling,
            bool excluded,
            bool oceanOwned,
            in CrossSection section,
            bool digs,
            bool hardFloor,
            bool raises,
            bool claims,
            float outsideMeters = 0f,
            string veto = null,
            bool committed = false)
        {
            if (probe == null)
                return;

            var relevant = spanClipped || aboveCeiling || excluded || oceanOwned ||
                           digs || raises || claims || distance <= section.BankRadius;
            if (!relevant)
                return;

            var verdict = new InlandWaterCarveProbe.Verdict(
                primitive, featureId, context.Phase.ToString(), distance, along,
                spanClipped, aboveCeiling, excluded, oceanOwned,
                digs, hardFloor, section.BedRadius, section.ShorelineRadius,
                section.BedWorldY, section.SurfaceWorldY, raises, claims,
                outsideMeters, veto, committed,
                context.BedMask != null && cellIndex >= 0 && cellIndex < context.BedMask.Length &&
                context.BedMask[cellIndex],
                context.InteriorBedMask != null && cellIndex >= 0 &&
                cellIndex < context.InteriorBedMask.Length && context.InteriorBedMask[cellIndex]);
            probe.Record(cellIndex, in verdict);
        }

        /// <summary>Smoothstep ramp used by the dig and raise targets.</summary>
        private static float SmoothStep(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }
    }
}
