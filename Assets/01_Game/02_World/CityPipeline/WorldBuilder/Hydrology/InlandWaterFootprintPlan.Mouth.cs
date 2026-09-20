using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     The river's connection to the SEA: which cells must stay open when a later pass re-asserts authored terrain
    ///     over the carved channel.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THIS EXISTS. <c>LandformOceanCoastAssertion</c> re-asserts the authored ocean beach after erosion, and
    ///     it does so with an UNCONDITIONAL write (<c>heights[index] = sample.Height</c>) over every recorded
    ///     coast-core cell. <c>CarveWaterFeaturesStage</c> runs that assertion AFTER the carve, deliberately, because
    ///     erosion is not the only thing that destroys the coast. The carve destroys it too - and among the cells it
    ///     destroys is the river MOUTH, so the beach is stamped straight back over the water's only way out.
    ///     </para>
    ///     <para>
    ///     MEASURED, seed 1: the terminal ocean-overlap control's own cell read 7.21 m ABOVE sea level while the plan
    ///     recorded 0.25 m of ocean depth there. Both were right - the carve had dug the cell to sea - 0.25 and the
    ///     assertion had put the authored beach back. The river ended against its own beach.
    ///     </para>
    ///     <para>
    ///     The mask is the cross-section's own OUTER EXTENT (<c>ResolveBankRadius</c>) around the controls that cross
    ///     the shoreline: exactly where the river's cross-section has an opinion, and no further, so the beach inland
    ///     of the mouth is still re-asserted as authored.
    ///     </para>
    /// </remarks>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>
        ///     True for cells a later authored-terrain re-assertion must NOT overwrite: the channel through the
        ///     shoreline, from the final land control out through every ocean-overlap control.
        /// </summary>
        public bool[] BuildMouthKeepOpenMask(LandformField field)
        {
            if (field == null)
                return System.Array.Empty<bool>();

            var mask = new bool[field.Width * field.Height];
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature == null || !feature.IsRiver || feature.Points.Count == 0)
                    continue;

                var mouthIndex = ResolveMouthControlIndex(feature.Points);
                for (var i = 0; i < feature.Points.Count; i++)
                {
                    var point = feature.Points[i];
                    if (!point.InOceanOverlap && i != mouthIndex)
                        continue;

                    StampDisc(mask, field, point.CenterXZ, ResolveBankRadius(point, null));
                }
            }

            return mask;
        }

        /// <summary>Marks every in-grid cell centre within <paramref name="radiusMeters" /> of a world position.</summary>
        private static void StampDisc(bool[] mask, LandformField field, Vector2 centerXZ, float radiusMeters)
        {
            var radius = Mathf.Max(field.CellSize, radiusMeters);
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
                    if ((field.CellCenterXZ(x, z) - centerXZ).sqrMagnitude > radiusSq)
                        continue;
                    mask[field.Index(x, z)] = true;
                }
            }
        }
    }
}
