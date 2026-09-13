using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Fits each lake control's rendered half-width to the terrain's own waterline.
    /// <para>
    /// A lake's surface is its spill level, so every part of the basin below that level should be
    /// underwater. The rendered water is a medial ribbon whose half-widths are measured from the traced
    /// outline, and that measurement under-covers: on seed 1 the ground at the ribbon's edge still sat a
    /// mean 15.4 m BELOW the water surface (measured by <see cref="DescribeShoreProfile"/>, band x1.00), so
    /// the water plane ended well inside the basin and stood proud of the ground as a vertical wall. The
    /// bank raise cannot close that - it only reaches <c>target + CarveShoulderWidthMeters</c>, so it
    /// seals the near rim while the basin floor beyond stays below water.
    /// </para>
    /// <para>
    /// This walks the terrain outward from each control until it reaches the water surface and adopts that
    /// distance, so the water edge lands where the ground meets the water by construction. Run it against
    /// the natural terrain BEFORE the carve: after carving, the waterline has already been moved to
    /// wherever the previous ribbon ended, and the fit would chase itself.
    /// </para>
    /// </summary>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>
        /// Walks the terrain outward from each control and adopts the waterline distance as the rendered
        /// half-width. Returns how many controls changed. Lakes only: a river's course is set by the flow
        /// network, not by the terrain's local waterline.
        /// </summary>
        public int WidenLakesToWaterline(LandformField field, float maxReachMeters)
        {
            if (field == null || _features == null)
                return 0;

            var changed = 0;
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature == null || feature.IsRiver || feature.Points.Count == 0)
                    continue;

                for (var p = 0; p < feature.Points.Count; p++)
                {
                    var point = feature.Points[p];
                    if (point.CarveSkipped)
                        continue;

                    var normal = ResolveBankDirection(feature.Points, p);

                    // Only a control actually sitting in a basin can be fitted. On flat or already-dry
                    // ground the very first outward step is at or above the surface, and adopting it would
                    // collapse the ribbon to a single step - which took a synthetic lake fixture from water
                    // to no water at all.
                    if (LandformFieldSampling.SampleBilinear(field, point.CenterXZ.x, point.CenterXZ.y)
                        >= point.SurfaceWorldY - 0.01f)
                        continue;

                    var reach = Mathf.Max(maxReachMeters, point.TargetWetHalfWidthMeters * 4f);
                    var sideA = ResolveWaterlineDistance(field, point, normal, reach);
                    var sideB = ResolveWaterlineDistance(field, point, -normal, reach);

                    // Symmetric ribbon, irregular basin: adopt the NEARER crossing so the water can never
                    // be laid over ground that is already above the surface. That leaves the edge exactly
                    // where the terrain meets the water on the tighter side, which is what removes the step.
                    var adopted = Mathf.Min(sideA, sideB);

                    // Widen only. A measured waterline NARROWER than the planned half-width is the
                    // ribbon's own edge showing through, not the terrain's, and adopting it would ratchet
                    // the lake shut over successive repair passes.
                    if (adopted < MinCredibleBankMeters ||
                        adopted <= point.TargetWetHalfWidthMeters + 1f)
                        continue;

                    point.TargetWetHalfWidthMeters = adopted;
                    changed++;
                }
            }

            return changed;
        }

        /// <summary>
        /// Distance from a control, along one bank direction, to the first sample whose terrain reaches the
        /// control's water surface. Returns <paramref name="reach"/> when the ground never rises that far,
        /// so an open-ended basin still gets the full allowance rather than collapsing to zero.
        /// </summary>
        private static float ResolveWaterlineDistance(
            LandformField field,
            Point point,
            Vector2 direction,
            float reach)
        {
            var step = Mathf.Max(2f, field.CellSize * 0.5f);
            for (var distance = step; distance <= reach; distance += step)
            {
                var probe = point.CenterXZ + direction * distance;
                if (probe.x < field.OriginXZ.x || probe.y < field.OriginXZ.y)
                    return distance;

                var terrain = LandformFieldSampling.SampleBilinear(field, probe.x, probe.y);
                if (terrain >= point.SurfaceWorldY)
                    return distance;
            }

            return reach;
        }
    }
}
