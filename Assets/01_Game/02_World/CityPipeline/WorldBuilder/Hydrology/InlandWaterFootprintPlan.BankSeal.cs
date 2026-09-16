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
        public int SealRiverBanks(LandformField field, HydrologyProfile profile)
        {
            if (field == null || _features == null)
                return 0;

            var sealedCells = 0;
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature == null || !feature.IsRiver || feature.Points.Count < 2)
                    continue;

                sealedCells += SealFeatureBanks(field, profile, feature);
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

        private static int SealFeatureBanks(LandformField field, HydrologyProfile profile, Feature feature)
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
                var raiseTo = point.SurfaceWorldY + freeboard;

                var next = points[Mathf.Min(p + 1, points.Count - 1)];
                sealedCells += SealBankBand(
                    field, point.CenterXZ, next.CenterXZ, inner, outer, raiseTo);
            }

            return sealedCells;
        }

        /// <summary>Raises the band between <paramref name="inner"/> and <paramref name="outer"/> of one segment.</summary>
        private static int SealBankBand(
            LandformField field,
            Vector2 a,
            Vector2 b,
            float inner,
            float outer,
            float raiseTo)
        {
            var span = outer + field.CellSize;
            var minX = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.x, b.x) - span - field.OriginXZ.x) / field.CellSize));
            var maxX = Mathf.Min(field.Width - 1, Mathf.CeilToInt((Mathf.Max(a.x, b.x) + span - field.OriginXZ.x) / field.CellSize));
            var minZ = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.y, b.y) - span - field.OriginXZ.y) / field.CellSize));
            var maxZ = Mathf.Min(field.Height - 1, Mathf.CeilToInt((Mathf.Max(a.y, b.y) + span - field.OriginXZ.y) / field.CellSize));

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
