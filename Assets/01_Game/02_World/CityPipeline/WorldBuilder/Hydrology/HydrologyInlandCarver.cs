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
        /// <summary>Rasterises every feature at full strength.</summary>
        public static void Apply(
            LandformField field,
            HydrologyPlan plan,
            HydrologyProfile profile,
            InlandWaterFootprintPlan footprint,
            bool[] exclusionMask,
            bool markWater,
            bool[] stampedMask = null) =>
            Apply(field, plan, profile, footprint, exclusionMask, 1f, markWater, stampedMask);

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
            bool[] stampedMask = null)
        {
            if (field == null || plan == null || profile == null || footprint == null)
                return;

            var features = footprint.Features;
            if (features == null)
                return;

            var context = new CarveContext(
                field, plan, profile, footprint, exclusionMask,
                Mathf.Clamp01(carveStrength), markWater, stampedMask, null,
                CarvePhase.Dig, null);
            context = context.WithConnectionMask(BuildConnectionMask(in context));

            for (var f = 0; f < features.Count; f++)
                ApplyFeature(in context, features[f]);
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
                bool[] bedMask)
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
            }

            /// <summary>Same context plus the resolved connection mask.</summary>
            public CarveContext WithConnectionMask(bool[] connectionMask) =>
                new(Field, Plan, Profile, Footprint, ExclusionMask, Strength, MarkWater, StampedMask,
                    connectionMask, Phase, BedMask);

            /// <summary>Same context in another carve phase, sharing the feature's bed mask.</summary>
            public CarveContext WithPhase(CarvePhase phase, bool[] bedMask) =>
                new(Field, Plan, Profile, Footprint, ExclusionMask, Strength, MarkWater, StampedMask,
                    ConnectionMask, phase, bedMask);
        }

        /// <summary>
        /// Carves one feature in two phases.
        /// <para>
        /// Phase 1 digs (and classifies) every segment and control disc, recording each cell it put below
        /// the water surface. Phase 2 walks the same geometry again and raises the bank, skipping only the
        /// cells phase 1 recorded as wet bed.
        /// </para>
        /// <para>
        /// The split exists because digging and raising are per segment while the interpolated sections
        /// differ. In one pass, a cell inside a WIDE segment's bed can sit beyond a NARROWER neighbouring
        /// segment's <c>raiseStart</c> and be lifted back above the water; the earlier attempt to guard
        /// that per section could only choose between never firing and firing almost always, and it
        /// suppressed 78% of all bank raises (measured: computed 597,254, applied 109,454) - which is why
        /// lake shorelines went missing and the water plane stood proud of the ground. A bed mask recorded
        /// across the whole feature is the only test that can tell "my bed" from "a neighbour's bed".
        /// </para>
        /// </summary>
        private static void ApplyFeature(
            in CarveContext context,
            InlandWaterFootprintPlan.Feature feature)
        {
            var points = feature?.Points;
            if (points == null || points.Count == 0)
                return;

            var bedMask = new bool[context.Plan.WaterClass.Length];
            var dig = context.WithPhase(CarvePhase.Dig, bedMask);
            ApplyFeatureGeometry(in dig, feature, points);
            var raise = context.WithPhase(CarvePhase.Raise, bedMask);
            ApplyFeatureGeometry(in raise, feature, points);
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
                    in context, feature, points[i], points[(i + 1) % points.Count]);
            }

            // Also stamp a disc at every control. The ribbon is otherwise a union of capsules along the
            // spine, and a capsule union does not cover the OUTSIDE of a sharp bend: with controls 26-61 m
            // apart and a 17 m interior bed radius, cells beside a control can sit further than the bed
            // radius from both adjacent segments, so nothing ever digs them - while validation, which
            // probes around the control itself, correctly expects a bed there. Digging and raising are both
            // monotone, so the overlap is harmless.
            for (var i = 0; i < points.Count; i++)
                ApplySegment(in context, feature, points[i], points[i]);
        }

        private static void ApplySegment(
            in CarveContext context,
            InlandWaterFootprintPlan.Feature feature,
            InlandWaterFootprintPlan.Point a,
            InlandWaterFootprintPlan.Point b)
        {
            var field = context.Field;
            var profile = context.Profile;
            var outerRadius = Mathf.Max(ResolveBankRadius(a, profile), ResolveBankRadius(b, profile));
            if (outerRadius <= 0f)
                return;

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
                    var t = lengthSq <= 0.0001f
                        ? 0f
                        : Mathf.Clamp01(Vector2.Dot(center - a.CenterXZ, segment) / lengthSq);
                    var distance = (center - (a.CenterXZ + segment * t)).magnitude;

                    var section = ResolveCrossSection(a, b, t, profile, field.CellSize);
                    if (distance > section.BankRadius)
                        continue;

                    ApplyCell(
                        in context, cellIndex, planIndex, before, distance, in section, isRiver,
                        ownedByOtherKind);
                }
            }
        }

        /// <summary>
        /// Diagnostic counters for the bank raise decision, accumulated across every carve pass of a run.
        /// Temporary instrumentation: if <see cref="DiagRaiseComputed"/> is large while
        /// <see cref="DiagRaiseApplied"/> is zero, the raise is being suppressed rather than mis-tuned.
        /// </summary>
        public static int DiagRaiseComputed;
        public static int DiagRaiseApplied;
        public static int DiagRaiseSkippedWetBed;
        public static int DiagRaiseSkippedConnection;

        /// <summary>
        /// Applies the dig and the bank raise for one cell. They are deliberately independent: a dig
        /// only lowers, a raise only lifts, so overlapping segments cannot fight each other.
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
            in CrossSection section,
            bool isRiver,
            bool ownedByOtherKind)
        {
            var field = context.Field;
            if (context.Phase == CarvePhase.Raise)
            {
                // Raise only. Bank raising deliberately ignores carveStrength: RiverCarveStrength tunes how
                // hard the bed is dug, but the freeboard guarantee is a correctness requirement, not a look
                // - scaling it would leave low perimeter terrain short of the surface and fail the
                // perimeter gate.
                var raiseTo = ResolveRaiseTarget(distance, in section, out var raisesOnly);
                if (!raisesOnly)
                    return;

                DiagRaiseComputed++;
                if (IsConnectionCell(in context, cellIndex))
                {
                    DiagRaiseSkippedConnection++;
                    return;
                }

                // The feature's own wet bed, recorded across ALL of its segments in phase 1. Raising it
                // would lift the channel back above the water.
                if (context.BedMask != null && cellIndex < context.BedMask.Length &&
                    context.BedMask[cellIndex])
                {
                    DiagRaiseSkippedWetBed++;
                    return;
                }

                DiagRaiseApplied++;
                field.WorldHeights[cellIndex] = Mathf.Max(field.WorldHeights[cellIndex], raiseTo);
                return;
            }

            var target = ResolveDigTarget(distance, in section, out var digs, out var hardFloor);
            if (digs)
            {
                // The interior bed is a hard floor. RiverCarveStrength grades the bank, but it must not
                // leave the bed shallower than its configured clearance: the previous carver clamped to
                // surface - clearance unconditionally, and bed-clearance validation depends on it.
                var dug = hardFloor ? target : Mathf.Lerp(before, target, context.Strength);
                field.WorldHeights[cellIndex] = Mathf.Min(field.WorldHeights[cellIndex], dug);

                // Record the feature's actual wet bed for the raise phase. Measured after digging, so a
                // graded shore cell that RiverCarveStrength left above the surface does not count.
                if (context.BedMask != null && cellIndex < context.BedMask.Length &&
                    field.WorldHeights[cellIndex] < section.SurfaceWorldY)
                    context.BedMask[cellIndex] = true;
            }

            if (ownedByOtherKind || !context.MarkWater || distance > section.ShorelineRadius)
                return;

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
            float cellSize)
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

            // Rasterisation floor. Repair can shrink a control's half-width below one cell (observed:
            // halfWidth 2.00m against a 16m cell), and a bed that narrow reaches NO cell centre - so
            // the channel is never excavated and the bed gate correctly fails on a stretch repair has
            // effectively deleted. Widening the BED the carver digs is the narrow fix: it changes
            // neither the plan's widths, the rendered ribbon, nor the bank bounds, which is what keeps
            // this inside the plan's "defer all river-width and RadiusMultiplier changes".
            bed = Mathf.Min(Mathf.Max(bed, cellSize), Mathf.Max(bank, concealed));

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
            return Mathf.Max(0f, point.TargetWetHalfWidthMeters) + Mathf.Max(0f, shoulder);
        }

        private static float SmoothStep(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }
    }
}
