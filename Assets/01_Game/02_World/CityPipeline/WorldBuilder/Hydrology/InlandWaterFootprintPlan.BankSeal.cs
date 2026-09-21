using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Seals the banks along a river's sides.
    /// <para>
    /// A river's water surface is a LEVEL plane clipped to its ribbon, so at the rendered edge the water simply
    /// stops. If the ground there is below the surface the plane stands proud of its own bank as a wall - the
    /// river has no rim and spills. The carve's raise closure cannot be relied on for this, for the same reason
    /// <see cref="SealLakeEnds"/> exists: inside the bounded repair loop the raise competes with the dig and the
    /// bathymetry top-up, and whichever runs last wins. It is also suppressed outright on controls whose bed
    /// radius reaches the rendered extent, because <c>ResolveRaiseTarget</c> returns zero at or inside
    /// <c>raiseStart</c>.
    /// </para>
    /// <para>
    /// So the rim is its own pass, run after the loop has converged and before the terrain is baked. It only
    /// ever LIFTS, and only cells at or outside the waterline, so it can neither dig a bed nor raise the visible
    /// water. The band it covers starts at the shoreline - the concealed band inside the rendered edge is
    /// <i>meant</i> to be buried, so lifting it is the design, not a side effect - and reaches one cell beyond
    /// the edge, which is what the perimeter gate samples through its bilinear kernel.
    /// </para>
    /// </summary>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>
        /// How far outside the rendered edge the rim reaches, in metres. One landform cell plus a margin: the
        /// gate samples AT the edge, and bilinear interpolation mixes the cell just inside it, so the band has
        /// to cover both sides of that boundary and no more. A wide apron here would flatten the countryside.
        /// </summary>
        public const float RiverBankSealReachMeters = 20f;

        /// <summary>
        /// Raises the ground at every river's sides, from the waterline out to
        /// <see cref="RiverBankSealReachMeters"/> past the rendered edge, to that control's surface plus its
        /// bank freeboard. Returns the number of cells lifted.
        /// </summary>
        /// <remarks>
        ///     Cells in <see cref="CarveExclusionMask" /> are never lifted. That mask is the carve's own
        ///     "do not touch" set - pad cores plus every cell the OCEAN owns - and the ocean half of it is what keeps
        ///     a river's mouth an open inlet rather than a wall. See <c>SealBankBand</c> for the measurement.
        /// </remarks>
        public int SealRiverBanks(LandformField field, HydrologyProfile profile)
        {
            if (field == null || _features == null)
                return 0;

            var noRaise = CarveExclusionMask;
            var sealedCells = 0;
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature == null || !feature.IsRiver || feature.Points.Count < 2)
                    continue;

                sealedCells += SealFeatureBanks(field, profile, feature, noRaise);
            }

            return sealedCells;
        }

        /// <summary>
        ///     Raises the ground around every LAKE's shore, the same way <see cref="SealRiverBanks"/> does for a
        ///     river's sides.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     WHY A LAKE NEEDED THIS AND DID NOT HAVE IT. <see cref="SealRiverBanks"/> skips every non-river
        ///     feature, so a lake got no rim at all. A lake's surface is a level plane clipped to its ribbon exactly
        ///     as a river's is, so wherever the ground just outside the spline sits below that level the plane simply
        ///     stops in the air - and the authored seed-1 lake measured BADLY on this: a perimeter scan at its own
        ///     spline found only 46 of 100 stations with ground above the water, and a worst deficit of 13.98 m, so
        ///     more than half its rim stood proud of the terrain it was supposed to blend into. The deficit grew
        ///     outward rather than shrinking (16.76 m at +10 m, 22.63 m at +60 m), which is the signature of a lake
        ///     dropped onto a hillside rather than one lying in a hollow.
        ///     </para>
        ///     <para>
        ///     The machinery is identical because the geometry is: <c>SealFeatureBanks</c> walks the spine segment by
        ///     segment between the waterline and the rendered edge plus the reach, and for a lake that band IS the
        ///     shoreline ring. Lakes are fitted to an outline-fitted SPINE with per-control half-widths
        ///     (<c>ResolveLakeSpine</c>), so their points and widths mean the same thing a river's do, and the same
        ///     lift-only band applies unchanged.
        ///     </para>
        ///     <para>
        ///     Runs after the repair loop has converged and before the terrain is baked, for the reason the class
        ///     comment gives: inside the loop the raise competes with the dig and the bathymetry top-up, and whichever
        ///     runs last wins.
        ///     </para>
        /// </remarks>
        public int SealLakeShores(LandformField field, HydrologyProfile profile)
        {
            if (field == null || _features == null)
                return 0;

            var noRaise = CarveExclusionMask;
            var sealedCells = 0;
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature == null || feature.IsRiver || feature.Points.Count < 2)
                    continue;

                sealedCells += SealFeatureBanks(field, profile, feature, noRaise);
            }

            return sealedCells;
        }

        /// <summary>
        ///     The bank-seal reach actually in force: the tuning asset's value when it is bound, otherwise the
        ///     authored constant. A SINGLE definition, shared with the log in <c>CarveWaterFeaturesStage</c> -
        ///     that log used to print the constant while the seal really reached the tuning value (20 m reported
        ///     against 67.7 m in force), so it named a number the carve never used.
        /// </summary>
        public static float ResolveBankSealReachMeters(HydrologyProfile profile) =>
            profile != null && profile.RiverCarveTuning != null
                ? profile.RiverCarveTuning.BankSealReachMeters
                : RiverBankSealReachMeters;

        private static int SealFeatureBanks(
            LandformField field, HydrologyProfile profile, Feature feature, bool[] noRaise)
        {
            var points = feature.Points;
            var reach = ResolveBankSealReachMeters(profile);
            var sealedCells = 0;
            for (var p = 0; p < points.Count; p++)
            {
                var point = points[p];
                if (point == null || point.CarveSkipped)
                    continue;

                var freeboard = ResolveBankFreeboard(point, profile);
                if (freeboard <= 0f)
                    continue;

                // Inner bound is the WATERLINE, not the rendered edge: the concealed band between them is the
                // strip the ribbon's outermost sliver is buried in, so raising it is the intent. Never inside the
                // interior bed, which must stay dug.
                var inner = Mathf.Max(
                    ResolveShorelineHalfWidth(point, profile),
                    Mathf.Max(0f, point.BedHalfWidthMeters));
                var outer = Mathf.Max(inner, point.TargetWetHalfWidthMeters) + reach;

                var next = points[Mathf.Min(p + 1, points.Count - 1)];
                sealedCells += SealBankBand(
                    field, point.CenterXZ, next.CenterXZ, inner, outer,
                    point.SurfaceWorldY, next.SurfaceWorldY, freeboard, noRaise);
            }

            return sealedCells;
        }

        /// <summary>
        ///     Raises the band between <paramref name="inner"/> and <paramref name="outer"/> of one segment, to
        ///     the water surface INTERPOLATED along it.
        /// </summary>
        /// <remarks>
        ///     WHY THE LEVEL IS INTERPOLATED, NOT TAKEN FROM ONE ENDPOINT. The band is 20 m wide but follows the
        ///     whole segment, and a segment between two controls can be hundreds of metres long. Using the
        ///     upstream control's surface for all of it lifted ground to a level that belongs to a different
        ///     station entirely: measured on seed 1, one long segment of river 4707761655080371282 starts at a
        ///     140.73 m surface and ends near 10 m, so the seal raised a 20 m ribbon of hillside - whose own
        ///     ground is 24-52 m - to a flat 140.98 m. That ribbon is the tall thin wall that runs beside the
        ///     carved channel. The carve resolves its cross-section by interpolating between the same two
        ///     controls, so the seal has to interpolate too or it is sealing against a different river.
        /// </remarks>
        private static int SealBankBand(
            LandformField field,
            Vector2 a,
            Vector2 b,
            float inner,
            float outer,
            float surfaceA,
            float surfaceB,
            float freeboard,
            bool[] noRaise)
        {
            var span = outer + field.CellSize;
            var minX = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.x, b.x) - span - field.OriginXZ.x) / field.CellSize));
            var maxX = Mathf.Min(field.Width - 1, Mathf.CeilToInt((Mathf.Max(a.x, b.x) + span - field.OriginXZ.x) / field.CellSize));
            var minZ = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.y, b.y) - span - field.OriginXZ.y) / field.CellSize));
            var maxZ = Mathf.Min(field.Height - 1, Mathf.CeilToInt((Mathf.Max(a.y, b.y) + span - field.OriginXZ.y) / field.CellSize));

            var axis = b - a;
            var lengthSq = axis.sqrMagnitude;
            var sealedCells = 0;
            for (var z = minZ; z <= maxZ; z++)
            {
                for (var x = minX; x <= maxX; x++)
                {
                    var center = field.CellCenterXZ(x, z);
                    var distance = DistanceToSegment(center, a, b);
                    // At or inside the waterline is the channel; past the outer bound is the countryside.
                    if (distance < inner || distance > outer)
                        continue;

                    var index = field.Index(x, z);
                    if (index < 0 || index >= field.WorldHeights.Length)
                        continue;

                    // NEVER LIFT GROUND THE OCEAN OWNS. CarveOcean writes seaLevel - 0.25 to every cell it owns, so
                    // those cells are already below the water by construction and a rim there is not a rim - at a
                    // river's MOUTH it is a wall straight across the sea connection. Measured on seed 1: the rim
                    // stamped from the last land control (surface 6.96 m) along the segment TO the mouth raised the
                    // inlet to 7.21 m, which is exactly surface + freeboard, and the river ended against its own
                    // bank with the plan still recording 0.25 m of ocean depth under it. Note this has to be a
                    // per-CELL test over the WHOLE segment: the mouth control itself is already skipped for being
                    // CarveSkipped, and that is not enough, because the segment's landward end carries the stamp.
                    if (noRaise != null && index < noRaise.Length && noRaise[index])
                        continue;

                    var t = lengthSq <= 0.0001f
                        ? 0f
                        : Mathf.Clamp01(Vector2.Dot(center - a, axis) / lengthSq);
                    var raiseTo = Mathf.Lerp(surfaceA, surfaceB, t) + freeboard;
                    if (field.WorldHeights[index] >= raiseTo)
                        continue;

                    field.WorldHeights[index] = raiseTo;
                    sealedCells++;
                }
            }

            return sealedCells;
        }

        /// <summary>Shortest distance from a point to a line segment, in the XZ plane.</summary>
        private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var lengthSq = ab.sqrMagnitude;
            if (lengthSq <= 0.0001f)
                return Vector2.Distance(point, a);

            var t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSq);
            return Vector2.Distance(point, a + ab * t);
        }
    }
}
