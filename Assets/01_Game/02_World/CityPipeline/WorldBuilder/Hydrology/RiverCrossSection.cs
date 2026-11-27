using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Which band of the cross-section a sample fell in, so a caller knows how to commit it.</summary>
    public enum RiverSectionBand : byte
    {
        /// <summary>Outside every band: the cross-section has no opinion and the terrain is left alone.</summary>
        Untouched = 0,

        /// <summary>Flat full-depth bed. Digs, and the depth is EXACT rather than strength-graded.</summary>
        Bed = 1,

        /// <summary>Shore ramp between the bed and the waterline opening. Digs, strength-graded.</summary>
        Shore = 2,

        /// <summary>Bank, from just outside the opening out to the terrain blend. Raises, never digs.</summary>
        Bank = 3
    }

    /// <summary>
    ///     The pure geometry of an inland water cross-section at one station along a course: the ONE definition
    ///     of "how high should the ground be at this lateral distance from the spine", shared by the coarse
    ///     carver and the terrain heightmap overlay so the two cannot disagree.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THIS TYPE EXISTS. The cross-section used to live inside <c>HydrologyInlandCarver</c> as two
    ///     private targets (dig and raise) committed with <c>Mathf.Min</c> and <c>Mathf.Max</c>, and the
    ///     validator carried a SECOND reconstruction of the same maths with a comment telling the next engineer
    ///     to keep the two in step. They are now one function.
    ///     </para>
    ///     <para>
    ///     SEVEN SCALARS, that is the whole shape. Radii are measured from the medial spine of the course, in
    ///     metres, and are monotone by construction: <c>BedRadius &lt;= ShorelineRadius &lt;= ConcealedRadius
    ///     &lt;= BankRadius</c> after <see cref="Interpolate" />, because a rasterisation floor can otherwise
    ///     push the bed outside the opening and invert the ramp.
    ///     </para>
    ///     <para>
    ///     THE BANK LEG LANDS ON THE BASELINE, not on the water surface. It rises from the opening to
    ///     <c>surface + freeboard</c> at the concealed (rendered) edge, then falls back to whatever the ground
    ///     was before the carve at <c>BankRadius</c>. Falling to the surface instead - which is what the old
    ///     outer leg did - left a vertical step of the full ditch depth at the blend edge wherever the ground
    ///     beside the river sat below the water, which is the canyon wall this project kept re-fixing.
    ///     </para>
    /// </remarks>
    public readonly struct RiverCrossSection
    {
        /// <summary>Water surface at this station, in world metres.</summary>
        public readonly float SurfaceWorldY;

        /// <summary>Bed floor at this station; always <c>SurfaceWorldY - clearance</c>.</summary>
        public readonly float BedWorldY;

        /// <summary>Half-width held at the full bed depth.</summary>
        public readonly float BedRadius;

        /// <summary>Half-width of the carved waterline opening: the shoreline, inside the rendered edge.</summary>
        public readonly float ShorelineRadius;

        /// <summary>Half-width of the rendered edge, i.e. the concealed band's outer bound.</summary>
        public readonly float ConcealedRadius;

        /// <summary>Half-width at which the cross-section's influence ends and terrain is untouched.</summary>
        public readonly float BankRadius;

        /// <summary>Maximum height the bank is lifted above the water surface.</summary>
        public readonly float Freeboard;

        public RiverCrossSection(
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
            BedRadius = Mathf.Max(0f, bedRadius);
            ShorelineRadius = Mathf.Max(0f, shorelineRadius);
            ConcealedRadius = Mathf.Max(0f, concealedRadius);
            BankRadius = Mathf.Max(0f, bankRadius);
            Freeboard = Mathf.Max(0f, freeboard);
        }

        /// <summary>True when this station has no shape at all, so a caller can skip it cheaply.</summary>
        public bool IsDegenerate => BankRadius <= 0.01f;

        /// <summary>
        ///     Per-endpoint scalars the pre-resolved <see cref="Interpolate(float, in EndpointShape, in EndpointShape, float)" />
        ///     needs, resolved ONCE per segment instead of once per rasterised cell. Every field is the exact
        ///     value the per-cell path used to recompute from the point and profile; nothing here depends on
        ///     the station parameter.
        /// </summary>
        public readonly struct EndpointShape
        {
            public readonly float Surface;
            public readonly float Clearance;
            public readonly float Shoreline;
            public readonly float TargetWet;
            public readonly float Bank;
            public readonly float Freeboard;
            public readonly float TunedBed;
            public readonly float InteriorBed;

            public EndpointShape(
                InlandWaterFootprintPlan.Point point, HydrologyProfile profile, bool isRiver)
            {
                Surface = point.SurfaceWorldY;
                Clearance = point.RequestedBedClearanceMeters;
                Shoreline = InlandWaterFootprintPlan.ResolveShorelineHalfWidth(point, profile);
                TargetWet = point.TargetWetHalfWidthMeters;
                Bank = InlandWaterFootprintPlan.ResolveBankRadius(point, profile);
                Freeboard = InlandWaterFootprintPlan.ResolveBankFreeboard(point, profile);
                TunedBed = InlandWaterFootprintPlan.ResolveTunedBedHalfWidth(point, profile, isRiver);
                InteriorBed = InlandWaterFootprintPlan.ResolveInteriorBedHalfWidth(point, profile);
            }
        }

        /// <summary>True when a sample at this distance is inside the waterline opening.</summary>
        public bool IsWet(float distance) => distance <= ShorelineRadius;

        /// <summary>
        ///     The cross-section at a single control point. <paramref name="cellSize" /> feeds the rasterisation
        ///     floor on the bed radius, so a narrow channel still reaches cell centres and is really excavated.
        /// </summary>
        public static RiverCrossSection At(
            InlandWaterFootprintPlan.Point point,
            HydrologyProfile profile,
            float cellSize,
            bool isRiver)
        {
            if (point == null)
                return default;

            var shoreline = InlandWaterFootprintPlan.ResolveShorelineHalfWidth(point, profile);
            var concealed = Mathf.Max(point.TargetWetHalfWidthMeters, shoreline);
            var bank = Mathf.Max(InlandWaterFootprintPlan.ResolveBankRadius(point, profile), concealed);
            var bed = ResolveBedRadius(point, profile, cellSize, isRiver, shoreline, concealed, bank);
            var clearance = Mathf.Max(0.25f, point.RequestedBedClearanceMeters);
            var surface = point.SurfaceWorldY;

            return new RiverCrossSection(
                surface,
                surface - clearance,
                bed,
                shoreline,
                concealed,
                bank,
                InlandWaterFootprintPlan.ResolveBankFreeboard(point, profile));
        }

        /// <summary>
        ///     The same interpolation with the endpoint scalars already resolved. Arithmetic and operation
        ///     order are identical to the point-based overload; only the repeated profile/point lookups are
        ///     hoisted, so the result is bit-identical at every <paramref name="t" />.
        /// </summary>
        public static RiverCrossSection Interpolate(
            float t, in EndpointShape a, in EndpointShape b, float bedFloor)
        {
            t = Mathf.Clamp01(t);
            var surface = Mathf.Lerp(a.Surface, b.Surface, t);
            var clearance = Mathf.Max(0.25f, Mathf.Lerp(a.Clearance, b.Clearance, t));
            var shoreline = Mathf.Lerp(a.Shoreline, b.Shoreline, t);
            var concealed = Mathf.Max(Mathf.Lerp(a.TargetWet, b.TargetWet, t), shoreline);
            var bank = Mathf.Max(Mathf.Lerp(a.Bank, b.Bank, t), concealed);
            var bed = ResolveBedRadius(t <= 0.5f ? a : b, shoreline, bedFloor);
            var freeboard = Mathf.Lerp(a.Freeboard, b.Freeboard, t);

            return new RiverCrossSection(
                surface, surface - clearance, bed, shoreline, concealed, bank, Mathf.Max(0f, freeboard));
        }

        /// <summary>
        ///     The bed radius from the endpoint's resolved tuning values. Same three steps as the
        ///     point-based overload: pick the tuned or interior width, apply the rasterisation floor,
        ///     then clamp inside the opening and to zero.
        /// </summary>
        private static float ResolveBedRadius(in EndpointShape shape, float shoreline, float bedFloor)
        {
            var bed = shape.TunedBed >= 0f
                ? Mathf.Min(shape.TunedBed, shoreline)
                : Mathf.Min(shape.InteriorBed, shoreline);
            if (bedFloor > 0f)
                bed = Mathf.Max(bed, bedFloor);
            return Mathf.Min(Mathf.Max(0f, bed), shoreline);
        }

        /// <summary>
        ///     The cross-section at parameter <paramref name="t" /> between two consecutive controls. Widths and
        ///     levels are lerped; the bed floor is re-applied AFTER the lerp, exactly as the carver does, so a
        ///     segment that interpolates into a narrow reach cannot lose its bed.
        /// </summary>
        public static RiverCrossSection Interpolate(
            InlandWaterFootprintPlan.Point a,
            InlandWaterFootprintPlan.Point b,
            float t,
            HydrologyProfile profile,
            float cellSize,
            bool isRiver)
        {
            if (a == null && b == null)
                return default;
            if (a == null)
                return At(b, profile, cellSize, isRiver);
            if (b == null)
                return At(a, profile, cellSize, isRiver);

            t = Mathf.Clamp01(t);
            var surface = Mathf.Lerp(a.SurfaceWorldY, b.SurfaceWorldY, t);
            var clearance = Mathf.Max(0.25f, Mathf.Lerp(
                a.RequestedBedClearanceMeters, b.RequestedBedClearanceMeters, t));
            var shoreline = Mathf.Lerp(
                InlandWaterFootprintPlan.ResolveShorelineHalfWidth(a, profile),
                InlandWaterFootprintPlan.ResolveShorelineHalfWidth(b, profile),
                t);
            var concealed = Mathf.Max(
                Mathf.Lerp(a.TargetWetHalfWidthMeters, b.TargetWetHalfWidthMeters, t),
                shoreline);
            var bank = Mathf.Max(
                Mathf.Lerp(
                    InlandWaterFootprintPlan.ResolveBankRadius(a, profile),
                    InlandWaterFootprintPlan.ResolveBankRadius(b, profile),
                    t),
                concealed);
            var bed = ResolveBedRadius(
                t <= 0.5f ? a : b, profile, cellSize, isRiver, shoreline, concealed, bank);
            var freeboard = Mathf.Lerp(
                InlandWaterFootprintPlan.ResolveBankFreeboard(a, profile),
                InlandWaterFootprintPlan.ResolveBankFreeboard(b, profile),
                t);

            return new RiverCrossSection(
                surface, surface - clearance, bed, shoreline, concealed, bank, Mathf.Max(0f, freeboard));
        }

        /// <summary>
        ///     The bed radius: the tuned fraction of the opening, floored to a cell so the trench is really dug,
        ///     and finally clamped inside both the opening and the blend so the ramp never inverts.
        /// </summary>
        private static float ResolveBedRadius(
            InlandWaterFootprintPlan.Point point,
            HydrologyProfile profile,
            float cellSize,
            bool isRiver,
            float shoreline,
            float concealed,
            float bank)
        {
            var tuned = InlandWaterFootprintPlan.ResolveTunedBedHalfWidth(point, profile, isRiver);
            var bed = tuned >= 0f
                ? Mathf.Min(tuned, shoreline)
                : Mathf.Min(InlandWaterFootprintPlan.ResolveInteriorBedHalfWidth(point, profile), shoreline);

            var tuning = profile != null ? profile.RiverCarveTuning : null;
            var bedFloor = tuning != null ? cellSize * tuning.BedFloorCells : cellSize;
            if (bedFloor > 0f)
                bed = Mathf.Max(bed, bedFloor);

            // CLAMPED TO THE OPENING, LAST. The rasterisation floor above exists so the coarse grid reaches a cell
            // centre at all, and it can be WIDER than this feature's own waterline - a 15 m floor against a 19.5 m
            // opening, or worse against a narrow reach. Letting it through inverts the cross-section: the bed then
            // runs past the shoreline, the shore ramp has negative width, and the carve cuts one flat trench whose
            // walls are vertical steps. Measured on seed 1: a 24 m floor produced a 48 m flat trench and 79
            // EdgeMismatch failures, because the carved field had no waterline left to measure.
            return Mathf.Min(Mathf.Max(0f, bed), shoreline);
        }

        /// <summary>
        ///     Target ground height at <paramref name="distance" /> from the spine, with no baseline: the shape
        ///     the cross-section asks for. The bank leg lands on <see cref="SurfaceWorldY" /> when no baseline is
        ///     supplied, which is the old behaviour and is only correct for a diagnostic.
        /// </summary>
        public float Evaluate(float distance, out RiverSectionBand band) =>
            Evaluate(distance, SurfaceWorldY, out band);

        /// <summary>
        ///     Target ground height at <paramref name="distance" /> from the spine.
        ///     <para>
        ///     <paramref name="baselineWorldY" /> is the ground the cross-section must merge back into at the outer
        ///     blend edge: pre-carve terrain for the heightmap overlay, the current field sample for the coarse
        ///     carver. It is only consulted on the bank leg's outer half, so a dig never depends on it.
        ///     </para>
        /// </summary>
        public float Evaluate(float distance, float baselineWorldY, out RiverSectionBand band)
        {
            distance = Mathf.Max(0f, distance);
            if (distance <= BedRadius)
            {
                band = RiverSectionBand.Bed;
                return BedWorldY;
            }

            if (distance <= ShorelineRadius)
            {
                band = RiverSectionBand.Shore;
                var rise = SmoothStep(Mathf.InverseLerp(BedRadius, ShorelineRadius, distance));
                return Mathf.Lerp(BedWorldY, SurfaceWorldY, rise);
            }

            return EvaluateBank(distance, baselineWorldY, out band);
        }

        private float EvaluateBank(float distance, float baselineWorldY, out RiverSectionBand band)
        {
            band = RiverSectionBand.Untouched;
            var raiseStart = Mathf.Max(BedRadius, ShorelineRadius);
            var concealed = Mathf.Max(ConcealedRadius, raiseStart);
            if (distance <= raiseStart)
                return 0f;

            // THE CREST IS THE WATER SURFACE WHEN FREEBOARD IS ZERO, and the leg still runs.
            //
            // Freeboard's job is to raise a RIM above the water so the rendered ribbon's edge ends buried under
            // higher ground. That rim is a bank the player sees: a lip running along the channel, and a second
            // slope beyond it where the rim falls back to the terrain. Turning it off used to switch the whole
            // outer leg off as well, which is why a zero freeboard looked like "dig only" and every rise back to
            // the surrounding ground became a step at the shoreline.
            //
            // With the crest AT the surface there is no rim and no second slope: the concealed band holds the
            // waterline at the water's own level across the rendered edge, and the outer leg is ONE smooth ramp
            // from there to the terrain the channel is cut into. That is a channel the river sits down inside,
            // with nothing raised beside it.
            var crest = SurfaceWorldY + Freeboard;
            if (distance <= concealed)
            {
                band = RiverSectionBand.Bank;
                return SurfaceWorldY +
                       Freeboard * SmoothStep(Mathf.InverseLerp(raiseStart, concealed, distance));
            }

            if (distance > BankRadius)
                return 0f;

            band = RiverSectionBand.Bank;
            var fall = 1f - SmoothStep(Mathf.InverseLerp(concealed, BankRadius, distance));
            return Mathf.Lerp(baselineWorldY, crest, fall);
        }

        /// <summary>Hermite smoothstep on an already-normalised parameter.</summary>
        public static float SmoothStep(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }
    }

    /// <summary>
    /// Per-segment constants the inland-carve rasterisation loop used to recompute for every cell.
    /// Every value is the exact value the cell-local expression produced; they are hoisted, not
    /// re-derived. Kept beside the cross-section so the 1,200+ line carver gains only the call site.
    /// </summary>
    internal readonly struct InlandCarveSegmentShape
    {
        public readonly float SpanLength;
        public readonly bool Degenerate;
        public readonly Vector2 Unit;
        public readonly RiverCrossSection.EndpointShape A;
        public readonly RiverCrossSection.EndpointShape B;
        public readonly float BedFloor;

        public InlandCarveSegmentShape(
            InlandWaterFootprintPlan.Point a,
            InlandWaterFootprintPlan.Point b,
            Vector2 segment,
            HydrologyProfile profile,
            float cellSize,
            bool isRiver)
        {
            SpanLength = Mathf.Sqrt(segment.sqrMagnitude);
            Degenerate = SpanLength <= 0.0001f;
            Unit = Degenerate ? Vector2.zero : segment / SpanLength;
            A = new RiverCrossSection.EndpointShape(a, profile, isRiver);
            B = new RiverCrossSection.EndpointShape(b, profile, isRiver);
            var tuning = profile != null ? profile.RiverCarveTuning : null;
            BedFloor = tuning != null ? cellSize * tuning.BedFloorCells : cellSize;
        }
    }
}
