using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Seals the ground in front of a lake's two end cuts.
    /// <para>
    /// A lake is a LEVEL water plane clipped to its ribbon, so the water visibly stops on a flat cut across
    /// the ribbon's full width at each end. Nothing about the surface can hide a cut that lands on ground
    /// BELOW the water: the plane stands proud of the terrain as a wall, which is the failure the authored
    /// lake avoided by raising the ground at its ends. The carve's own raise closure cannot be relied on for
    /// this: it competes with the dig and the bathymetry top-up inside the same bounded repair loop, and
    /// whichever runs last wins - measured on seed 1, a flat shelf at exactly
    /// <c>surface - MinLakeBedDepthBelowSea</c> survived 6 m in front of every lake end after the closure had
    /// already raised it, because <c>ApplyInlandBathymetry</c> re-dug the cell afterwards.
    /// </para>
    /// <para>
    /// So the seal is its own pass, run after the repair loop has converged and after every gate has passed,
    /// immediately before the terrain is baked. It touches only cells OUTSIDE the ribbon and only in front of
    /// an end cut - the ribbon's sides are the concealed band's job - and it only ever lifts, so it can
    /// neither dig a bed nor bury the water's own edge.
    /// </para>
    /// </summary>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>
        /// How far past an end cut the seal reaches, in metres. Matches the carve's raise-closure reach so the
        /// sealed ring and the carved shore agree on the size of the lip that contains the water.
        /// </summary>
        public const float LakeEndSealReachMeters = 64f;

        /// <summary>
        /// Raises every cell in front of a lake's end cuts, within <see cref="LakeEndSealReachMeters"/> of the
        /// wet footprint, to the lake's level plus its bank freeboard. Returns the number of cells lifted.
        /// </summary>
        public int SealLakeEnds(LandformField field, HydrologyProfile profile)
        {
            if (field == null || _features == null)
                return 0;

            var sealedCells = 0;
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature == null || feature.IsRiver || feature.Points.Count < 2)
                    continue;

                sealedCells += SealFeatureEnds(field, profile, feature, SourcePlan);
            }

            return sealedCells;
        }

        private static int SealFeatureEnds(
            LandformField field, HydrologyProfile profile, Feature feature, HydrologyPlan plan)
        {
            var points = feature.Points;
            var first = points[0];
            var last = points[points.Count - 1];
            var spine = last.CenterXZ - first.CenterXZ;
            var length = spine.magnitude;
            if (length < 1f)
                return 0;

            var axis = spine / length;
            var perpendicular = new Vector2(-axis.y, axis.x);
            // The rubber of the ribbon at its ends: the wet half-width and the waterline radius agree for a lake
            // (one uniform width), but take the larger so a widened control cannot leave a sliver outside.
            var edge = Mathf.Max(
                Mathf.Max(first.TargetWetHalfWidthMeters, last.TargetWetHalfWidthMeters),
                Mathf.Max(
                    ResolveShorelineHalfWidth(first, profile),
                    ResolveShorelineHalfWidth(last, profile)));
            var freeboard = Mathf.Max(
                ResolveBankFreeboard(first, profile),
                ResolveBankFreeboard(last, profile));
            var raiseTo = feature.SurfaceWorldY + freeboard;

            var sealedCells = 0;
            for (var end = 0; end < 2; end++)
            {
                var isLast = end == 1;
                var anchor = isLast ? last.CenterXZ : first.CenterXZ;
                var outward = isLast ? axis : -axis;
                sealedCells += SealEndCut(field, anchor, outward, perpendicular, edge, raiseTo, plan);
            }

            return sealedCells;
        }

        /// <summary>
        /// One end cut: every cell in front of it, out to the reach, across the ribbon's whole width.
        /// <para>
        /// Distance is measured to the cut's FOOTPRINT, not to the spine's end point, so the seal covers the
        /// full width of the cut face - a cell 200 m off-axis and 8 m in front of the cut is 8 m outside, not
        /// 200 m - which is what makes the ends read like the sides do: water on one side, rising ground on
        /// the other, all the way around.
        /// </para>
        /// </summary>
        private static int SealEndCut(
            LandformField field,
            Vector2 anchor,
            Vector2 outward,
            Vector2 perpendicular,
            float edge,
            float raiseTo,
            HydrologyPlan plan)
        {
            var reach = LakeEndSealReachMeters;
            var span = reach + edge + field.CellSize;
            var minX = Mathf.Max(0, Mathf.FloorToInt((anchor.x - span - field.OriginXZ.x) / field.CellSize));
            var maxX = Mathf.Min(field.Width - 1, Mathf.CeilToInt((anchor.x + span - field.OriginXZ.x) / field.CellSize));
            var minZ = Mathf.Max(0, Mathf.FloorToInt((anchor.y - span - field.OriginXZ.y) / field.CellSize));
            var maxZ = Mathf.Min(field.Height - 1, Mathf.CeilToInt((anchor.y + span - field.OriginXZ.y) / field.CellSize));

            var sealedCells = 0;
            for (var z = minZ; z <= maxZ; z++)
            {
                for (var x = minX; x <= maxX; x++)
                {
                    var center = field.CellCenterXZ(x, z);
                    var offset = center - anchor;
                    var forward = Vector2.Dot(offset, outward);
                    // One cell of the ribbon is taken as well. The terrain is baked from this field by bilinear
                    // sampling, so the surface a few metres in FRONT of the cut mixes the four cells around it -
                    // including the bed cell just BEHIND the cut, which reads `surface - clearance`. Leaving that
                    // cell alone left the baked ground dipping below the water right at the cut (measured on seed
                    // 1: 85.4 against a 88.95 surface 6 m in front of a cut whose own cell was sealed to 89.95),
                    // which is the water's edge hanging in the air. Sealing back one cell buries the ribbon's
                    // outermost sliver in the shore instead - the same thing the concealed band does along the
                    // sides - so the water visibly ends in rising ground.
                    if (forward < -field.CellSize)
                        continue;

                    var lateral = Mathf.Abs(Vector2.Dot(offset, perpendicular));
                    var overshoot = Mathf.Max(0f, lateral - edge);
                    var clamped = Mathf.Max(forward, 0f);
                    var outside = overshoot <= 0f ? clamped : Mathf.Sqrt(clamped * clamped + overshoot * overshoot);
                    if (outside > reach)
                        continue;

                    var index = field.Index(x, z);
                    if (index < 0 || index >= field.WorldHeights.Length)
                        continue;
                    // The end seal is for the cut face, not the water behind it. Filling a bed cell
                    // classified as the lake would put dry ground inside the water plane.
                    if (plan?.WaterClass != null && x >= 0 && z >= 0 && x < plan.Width && z < plan.Height &&
                        plan.WaterClass[plan.Index(x, z)] == WorldWaterClass.Lake)
                        continue;
                    if (field.WorldHeights[index] >= raiseTo)
                        continue;

                    field.WorldHeights[index] = raiseTo;
                    sealedCells++;
                }
            }

            return sealedCells;
        }
    }
}
