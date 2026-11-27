using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Fits a LAKE's spine to its AUTHORED OUTLINE, so the carved basin follows the shape that was drawn.
    /// </summary>
    /// <remarks>
    ///     Split out of <c>InlandWaterFootprintPlan.Lake.cs</c> so that file keeps to the lake feature build and the
    ///     end-cap fit. This is the one place lake geometry is derived from <c>LakeRecord.OutlineXZ</c> rather than
    ///     from the profile's single ideal radius - the distinction that decides whether the water that is rendered
    ///     sits on ground that was actually excavated.
    /// </remarks>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>
        ///     Spacing between the cross-section stations an authored outline is sampled at, in metres.
        /// </summary>
        /// <remarks>
        ///     Fixed rather than derived from the planning cell size, because the footprint plan is built before the
        ///     carve and holds no field to measure against. 25 m puts roughly sixteen stations along a 400 m lake:
        ///     enough to follow a drawn shoreline's bulges, coarse enough not to turn the ribbon into the per-cell
        ///     zig-zag that got the earlier medial spine removed.
        /// </remarks>
        private const float LakeOutlineStationSpacingMeters = 25f;

        /// <summary>Fewest stations an outline-fitted spine may carry.</summary>
        private const int MinLakeOutlineStations = 5;

        /// <summary>
        ///     Fits the spine to the AUTHORED OUTLINE: each station's centre AND half-width come from the ring's own
        ///     cross-section there.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     This is what makes the carved basin match the water that is DRAWN. The rendered lake mesh is built from
        ///     <c>LakeRecord.OutlineXZ</c>, so with a uniform profile radius the carve was a straight capsule laid
        ///     along the outline's principal axis: measured on a 400 m authored outline, 15.4% of its interior cells
        ///     were excavated and NONE of its corners, leaving the rest of the basin as dry ground beneath the water.
        ///     </para>
        ///     <para>
        ///     The width comes from the AUTHORED RING, never from a terrain probe. That distinction is why this is
        ///     safe where the earlier per-control fitting was not: fitting against the terrain waterline ratcheted a
        ///     lake's width out to whatever the outward search reached - measured 361 m to 616 m on seed 1 - and fed
        ///     the uphill-overshoot repair. A drawn ring is bounded by construction.
        ///     </para>
        /// </remarks>
        private static bool TryBuildOutlineFittedSpine(LakeRecord lake, out List<SpineSample> spine)
        {
            spine = null;
            var ring = lake?.OutlineXZ;
            if (ring == null || ring.Length < 4)
                return false;

            if (!TryResolveAxisSpan(lake, out var centroid, out var axis, out var min, out var max,
                    out var outlineHalfWidth))
                return false;

            // A NARROW OUTLINE IS STILL AN OUTLINE: its controls are all close to the ring by construction, so
            // the narrow-control guard below must not apply to it.
            var narrowOutline = outlineHalfWidth < 40f;

            var length = max - min;
            if (length < 1f)
                return false;

            // Keep the end controls off the ring. A station on the axis extreme sits on the shore, so the
            // bed-clearance kernel samples the raised bank beside it; inset by one cell of ground.
            var endInset = Mathf.Min(length * 0.25f, 25f);
            min += endInset;
            max -= endInset;
            if (max - min < 1f)
                return false;

            var perpendicular = new Vector2(-axis.y, axis.x);
            var stations = Mathf.Clamp(
                Mathf.CeilToInt(length / LakeOutlineStationSpacingMeters) + 1,
                MinLakeOutlineStations,
                MaxLakeSpinePoints);

            var crossings = new List<float>(8);
            var samples = new List<SpineSample>(stations);
            for (var i = 0; i < stations; i++)
            {
                var t = i / (float)(stations - 1);
                var s = Mathf.Lerp(min, max, t);
                if (!TryResolveOutlineSection(
                        ring, centroid, axis, perpendicular, s, crossings,
                        out var centerOffset, out var halfWidth))
                {
                    // No cross-section here means the station falls outside the drawn ring - a concave notch, or the
                    // gap either side of an hourglass waist. Carrying the previous width forward would invent water
                    // the author never drew, so the station is simply dropped and its neighbours join up.
                    continue;
                }

                // A very narrow section puts the control within one cell of the shore, where the bed-clearance
                // kernel reads the raised bank; drop it so the spine ends in open water.
                if (halfWidth < 15f)
                    continue;

                var centre = centroid + axis * s + perpendicular * centerOffset;
                // The kernel reaches a cell past the control, so a narrow control closer than 30 m to the
                // traced shoreline judges ground the ribbon cannot dig. Wide controls own the bank kernel.
                if (!narrowOutline && halfWidth < 40f && DistanceToRing(ring, centre) < 30f)
                    continue;
                samples.Add(new SpineSample(centre, halfWidth, fitted: true));
            }

            if (samples.Count < 2)
                return false;

            // Trim the end controls too. They sit nearest the outlet/shore, where the bed-clearance kernel
            // reads the raised bank; the post-gate basin carve still digs the ring's own tips.
            var trim = samples.Count > 8 ? 2 : 1;
            for (var i = 0; i < trim && samples.Count > 3; i++)
                samples.RemoveAt(0);
            for (var i = 0; i < trim && samples.Count > 3; i++)
                samples.RemoveAt(samples.Count - 1);

            if (samples.Count < 2)
                return false;

            spine = samples;
            return true;
        }

        /// <summary>
        ///     The ring's cross-section at one station: the widest pair of perpendicular crossings, expressed as an
        ///     offset from the principal axis and a half-width.
        /// </summary>
        private static bool TryResolveOutlineSection(
            IReadOnlyList<Vector2> ring,
            Vector2 centroid,
            Vector2 axis,
            Vector2 perpendicular,
            float s,
            List<float> crossings,
            out float centerOffset,
            out float halfWidth)
        {
            centerOffset = 0f;
            halfWidth = 0f;
            CollectOutlineCrossings(ring, centroid, axis, perpendicular, s, crossings);
            if (crossings.Count < 2)
                return false;

            crossings.Sort();
            var widest = -1f;
            var low = 0f;
            var high = 0f;
            // Paired upward from the lowest crossing, which for a simple ring is the body of the section. An odd count
            // means the section line grazed a vertex and left a crossing unpaired; ignoring that remainder is the
            // conservative read, because a half-open pair would invent a section that is not there.
            for (var i = 0; i + 1 < crossings.Count; i += 2)
            {
                var span = crossings[i + 1] - crossings[i];
                if (span <= widest)
                    continue;
                widest = span;
                low = crossings[i];
                high = crossings[i + 1];
            }

            if (widest <= 0f)
                return false;

            centerOffset = (low + high) * 0.5f;
            halfWidth = widest * 0.5f;
            return true;
        }

        /// <summary>Perpendicular offsets at which the ring's edges cross the section line through one station.</summary>
        private static void CollectOutlineCrossings(
            IReadOnlyList<Vector2> ring,
            Vector2 centroid,
            Vector2 axis,
            Vector2 perpendicular,
            float s,
            List<float> crossings)
        {
            crossings.Clear();
            var count = ring.Count;
            for (var i = 0; i < count; i++)
            {
                var a = ring[i];
                var b = ring[(i + 1) % count];
                var sa = Vector2.Dot(a - centroid, axis);
                var sb = Vector2.Dot(b - centroid, axis);
                if ((sa - s) * (sb - s) > 0f)
                    continue;
                // An edge lying ALONG the section line has no single crossing point.
                if (Mathf.Abs(sb - sa) < 1e-4f)
                    continue;

                var t = (s - sa) / (sb - sa);
                if (t < 0f || t > 1f)
                    continue;

                crossings.Add(Vector2.Dot(Vector2.Lerp(a, b, t) - centroid, perpendicular));
            }
        }
    }
}
