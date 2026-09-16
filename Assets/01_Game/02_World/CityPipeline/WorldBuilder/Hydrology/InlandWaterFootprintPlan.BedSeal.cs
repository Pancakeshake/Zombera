using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Holds the bed of every river down to its required clearance.
    /// <para>
    /// The counterpart to <see cref="SealRiverBanks"/>, and it exists for the same reason: inside the bounded
    /// repair loop the dig, the bank raise and <c>ApplyInlandBathymetry</c> race each other and whichever runs
    /// last wins, so a control can finish the loop with its bed barely excavated. Measured on seed 1 with the
    /// authored width enforced: 13 controls ended at 0.32-0.57 m of clearance against a 2.00 m requirement,
    /// which the bed gate treats as fatal.
    /// </para>
    /// <para>
    /// This pass runs after convergence and only ever LOWERS, and only cells inside the interior bed, so it
    /// cannot raise a bank or touch the rim the bank seal just built. The two bands are disjoint by
    /// construction: the bed is inside <c>ResolveInteriorBedHalfWidth</c>, the rim starts at the waterline.
    /// </para>
    /// </summary>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>
        /// Lowers every river's interior bed to <c>SurfaceWorldY - RequestedBedClearanceMeters</c>.
        /// Returns the number of cells deepened.
        /// </summary>
        public int DeepenRiverBeds(LandformField field, HydrologyProfile profile)
        {
            if (field == null || _features == null)
                return 0;

            var deepened = 0;
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature == null || !feature.IsRiver || feature.Points.Count < 2)
                    continue;

                deepened += DeepenFeatureBeds(field, profile, feature);
            }

            return deepened;
        }

        private static int DeepenFeatureBeds(LandformField field, HydrologyProfile profile, Feature feature)
        {
            var points = feature.Points;
            var deepened = 0;
            for (var p = 0; p < points.Count; p++)
            {
                var point = points[p];
                if (point == null || point.CarveSkipped)
                    continue;

                var clearance = Mathf.Max(0.25f, point.RequestedBedClearanceMeters);
                var bedHalf = ResolveInteriorBedHalfWidth(point, profile);
                if (bedHalf <= 0f)
                    continue;

                // One cell of margin past the interior radius (authored): the gate samples the bed through a
                // bilinear kernel, so a high neighbour just outside the bed bleeds into a sample inside it.
                var marginCells = profile != null && profile.RiverCarveTuning != null
                    ? profile.RiverCarveTuning.BedSealMarginCells
                    : 1f;
                var radius = bedHalf + field.CellSize * marginCells;
                var bedY = point.SurfaceWorldY - clearance;
                var next = points[Mathf.Min(p + 1, points.Count - 1)];
                deepened += LowerBedBand(field, point.CenterXZ, next.CenterXZ, radius, bedY);
            }

            return deepened;
        }

        /// <summary>Lowers cells within <paramref name="radius"/> of one segment to <paramref name="bedY"/>.</summary>
        private static int LowerBedBand(
            LandformField field, Vector2 a, Vector2 b, float radius, float bedY)
        {
            var span = radius + field.CellSize;
            var minX = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.x, b.x) - span - field.OriginXZ.x) / field.CellSize));
            var maxX = Mathf.Min(field.Width - 1, Mathf.CeilToInt((Mathf.Max(a.x, b.x) + span - field.OriginXZ.x) / field.CellSize));
            var minZ = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.y, b.y) - span - field.OriginXZ.y) / field.CellSize));
            var maxZ = Mathf.Min(field.Height - 1, Mathf.CeilToInt((Mathf.Max(a.y, b.y) + span - field.OriginXZ.y) / field.CellSize));

            var lowered = 0;
            for (var z = minZ; z <= maxZ; z++)
            {
                for (var x = minX; x <= maxX; x++)
                {
                    var center = field.CellCenterXZ(x, z);
                    if (DistanceToSegment(center, a, b) > radius)
                        continue;

                    var index = field.Index(x, z);
                    if (index < 0 || index >= field.WorldHeights.Length)
                        continue;
                    if (field.WorldHeights[index] <= bedY)
                        continue;

                    field.WorldHeights[index] = bedY;
                    lowered++;
                }
            }

            return lowered;
        }
    }
}
