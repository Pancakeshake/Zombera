using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Lake features are fitted as a STRAIGHT spine along the lake's own major axis: four control points,
    /// evenly spaced, all carrying ONE half-width.
    /// <para>
    /// The generator used to fit a medial spine that wiggled across the basin with a per-control width. That
    /// produced 16-37 controls whose centres zig-zagged across the water - visible in-scene as a stepped seam
    /// down the length of the lake - and half-widths varying from 62 m to 448 m. A hand-authored replacement
    /// for seed 1's lake used four controls in a straight line at a single radius and read markedly cleaner,
    /// so that shape is what is reproduced here. A straight axis also gives the uniform width a meaning:
    /// <c>area / (2 * axisLength)</c> is the basin's average half-span.
    /// </para>
    /// <para>
    /// The controls deliberately do NOT always share one surface: <see cref="DipLakesUnderHighGround"/> lowers
    /// the ones standing under high ground so the water is concealed there instead of raising terrain to meet
    /// it, which is the mechanism the hand-authored replacement used for a clean cut-off at a city.
    /// </para>
    /// </summary>
    public sealed partial class InlandWaterFootprintPlan
    {
        private const int MaxLakeSpinePoints = 48;

        /// <summary>Controls in a lake ribbon: the two axis ends plus two evenly spaced between them.</summary>
        private const int LakeStraightControlCount = 4;

        private readonly struct SpineSample
        {
            public readonly Vector2 Center;
            public readonly float HalfWidth;

            /// <summary>
            ///     True when <see cref="HalfWidth" /> was measured from an AUTHORED outline rather than derived from
            ///     the profile's single ideal radius. A fitted sample's own width wins over that radius; see
            ///     <see cref="ResolveTargetHalfWidth" />.
            /// </summary>
            public readonly bool Fitted;

            public SpineSample(Vector2 center, float halfWidth, bool fitted = false)
            {
                Center = center;
                HalfWidth = halfWidth;
                Fitted = fitted;
            }
        }

        private static void AddLakes(
            InlandWaterFootprintPlan result,
            HydrologyPlan plan,
            HydrologyProfile profile)
        {
            if (plan.Lakes == null)
                return;
            for (var i = 0; i < plan.Lakes.Length; i++)
            {
                var lake = plan.Lakes[i];
                if (lake == null)
                    continue;
                // A drawn ring is the lake. The feature keeps the ring's own profile so the footprint,
                // the renderer and the tests agree, and its controls are CarveSkipped: the bowl in
                // CarveLakeBasins owns the ground, so no ribbon spills past the outline.
                AddFeature(result, BuildLakeFeature(lake, profile));
            }
        }

        private static Feature BuildLakeFeature(LakeRecord lake, HydrologyProfile profile)
        {
            var feature = new Feature
            {
                StableId = lake.StableId,
                Kind = FeatureKind.Lake,
                Closed = false,
                SurfaceWorldY = lake.SurfaceWorldY
            };

            var spine = ResolveLakeSpine(lake, profile);
            var uniformHalfWidth = ResolveUniformHalfWidth(lake, spine);
            var idealHalfWidth = Mathf.Max(0f, profile.LakeWidthMeters * 0.5f);
            var shoulder = Mathf.Max(0f, profile.CarveShoulderWidthMeters);
            var outlined = lake.OutlineXZ != null && lake.OutlineXZ.Length >= 3;
            // Lake beds are flooded cell-by-cell, so the requested clearance has to match the
            // clearance the bathymetry pass is able to guarantee.
            var clearance = Mathf.Max(0.5f, profile.MinLakeBedDepthBelowSea);
            for (var i = 0; i < spine.Count; i++)
            {
                var target = ResolveTargetHalfWidth(spine[i], idealHalfWidth, uniformHalfWidth);
                // Dig the rendered water to its edge. A concealed band made the validation resolve a wider
                // bed than the carve did, so its kernel judged undug shore on every pass.
                feature.Points.Add(new Point
                {
                    CenterXZ = spine[i].Center,
                    SurfaceWorldY = lake.SurfaceWorldY,
                    TargetWetHalfWidthMeters = target,
                    BedHalfWidthMeters = target,
                    ConcealedEdgeMeters = 0f,
                    BankShoulderMeters = shoulder,
                    RequestedBedClearanceMeters = clearance,
                    CarveSkipped = outlined,
                    Role = ResolveLakeEndpointRole(i, spine.Count)
                });
            }

            return feature;
        }

        /// <summary>
        /// One rendered half-width for the whole lake, from its own area and spine length.
        /// <para>
        /// Each control used to take its own half-width from the axial scan, and that field varied wildly -
        /// measured on seed 1 lake 13308609463662049896: 61 m at the thin end and 392 m mid-basin against a
        /// mean near 300 m. The variation buys nothing visible. A hand-authored replacement using ONE radius
        /// for all four of its controls (rendered half-width about 300 m) reads markedly cleaner, and because
        /// width variation is what drives the cubic ribbon's convexity it is also the source of the
        /// uphill-overshoot failures that had been getting repaired downstream all session.
        /// </para>
        /// <para>
        /// <c>area / (2 * spineLength)</c> is the spine's average half-span: the ribbon covers roughly
        /// <c>2 * halfWidth * length</c>, so this reproduces the basin's area with no outlier possible. It is
        /// a FLOOR rather than the answer, because that relation describes a rectangle and a lake is nearer an
        /// ellipse: for seed 1 lake 13308609463662049896 it asks for 290 m over a 1,150 m axis, while the
        /// basin is 370 m across (<c>area / (pi * a)</c>). The caller takes the larger of this and the
        /// measured transverse extent so the ribbon can never be narrower than its own basin.
        /// </para>
        /// </summary>
        private static float ResolveUniformHalfWidth(LakeRecord lake, List<SpineSample> spine)
        {
            if (lake == null || lake.AreaMetersSq <= 0f || spine == null || spine.Count < 2)
                return 0f;

            var length = 0f;
            for (var i = 1; i < spine.Count; i++)
                length += (spine[i].Center - spine[i - 1].Center).magnitude;
            if (length < 1f)
                return 0f;

            return Mathf.Max(0.5f, lake.AreaMetersSq / (2f * length));
        }

        private static PointRole ResolveLakeEndpointRole(int index, int count)
        {
            if (index == 0)
                return PointRole.Source | PointRole.LakeConnection;
            return index == count - 1 ? PointRole.Mouth | PointRole.LakeConnection : PointRole.None;
        }

        /// <summary>Ground within this of the lake's level counts as "reached the waterline".</summary>
        private const float WaterlineToleranceMeters = 0.25f;

        /// <summary>
        /// Consecutive outward stations that must sit at the waterline before the basin end is accepted, so a
        /// single noisy bump inside the basin cannot truncate the lake.
        /// </summary>
        private const int WaterlineConfirmStations = 2;

        /// <summary>
        /// Fits every lake's spine to the terrain's own waterline: the spline is re-spanned so it runs between
        /// the two points along its axis where the ground first REACHES the lake's level, each overshot by
        /// <paramref name="overshootMeters"/> so the ribbon's end cap finishes inside the shore rather than
        /// exactly on it. Every control keeps the lake's spill level and the ideal width.
        /// <para>
        /// This is the rule the authored capsules were a reference for. Measured on seed 1 lake
        /// 13308609463662049896, the generated spine ran ~320 m too far past a plateau standing at exactly the
        /// lake's level (water flush with the ground, nothing to hide it) and stopped ~370 m short on the other
        /// side, deep inside the basin before the ground rose to meet the water.
        /// </para>
        /// <para>
        /// The SURFACE is not touched: an authored lake keeps a level surface and the TERRAIN is shaped to meet
        /// it (see the raise closure in <c>HydrologyInlandCarver</c>). Measured from the authored seed-1 lake,
        /// all four controls sat at exactly the spill level with the ground raised around the ends - the reverse
        /// of lowering the water at the ends, which is what an earlier revision of this did.
        /// </para>
        /// </summary>
        public int ApplyTerrainDerivedSpans(LandformField field, float overshootMeters)
        {
            if (field == null || _features == null)
                return 0;

            var applied = 0;
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature == null || feature.IsRiver || feature.Points.Count < 2)
                    continue;

                var points = feature.Points;
                var last = points.Count - 1;
                var span = points[last].CenterXZ - points[0].CenterXZ;
                if (span.sqrMagnitude < 1f)
                    continue;

                var axis = span.normalized;
                // Fit each end from ITS OWN control, walking out of the basin or back into it as required. A
                // single walk from the spine's MIDDLE is not robust: that midpoint can land on a bump inside the
                // basin, and the walk then stops at the bump and collapses the whole lake - measured on seed 1,
                // a 1.5 km lake fitted to 506 m.
                // The end is decided ACROSS THE RIBBON'S WHOLE WIDTH, not on the axis alone: the ground has to be
                // above the lake's level at the centre AND at both edge offsets, or the end cap hangs over low
                // ground and the water plane shows proud of the terrain at the ends.
                var endHalfWidth = points[0].TargetWetHalfWidthMeters;
                // A lake may fit its ends to its own shore, never reach out to high ground in a
                // neighbouring basin: on a perched lake that walked the ribbon kilometres past the
                // drawn basin and the bank raise filled the low ground it crossed.
                var spineLength = (points[last].CenterXZ - points[0].CenterXZ).magnitude;
                var maxExtension = Mathf.Max(field.CellSize * 2f, spineLength * 0.3f);
                if (!TryResolveBasinEnd(field, feature.SurfaceWorldY, points[0].CenterXZ, -axis, endHalfWidth,
                        overshootMeters, maxExtension, out var endA) ||
                    !TryResolveBasinEnd(field, feature.SurfaceWorldY, points[last].CenterXZ, axis, endHalfWidth,
                        overshootMeters, maxExtension, out var endB))
                    continue;

                for (var i = 0; i <= last; i++)
                    points[i].CenterXZ = Vector2.Lerp(endA, endB, i / (float)last);

                // The SURFACE is deliberately left alone: the lake stays flat at its spill level. An authored
                // lake keeps a level surface and the TERRAIN is shaped to meet it (the closure raise), which is
                // the reverse of lowering the water at the ends. Measured from the authored seed-1 lake: all
                // four controls sat at exactly the spill level, 88.95, with the ground raised around the ends.

                // Feature.SurfaceWorldY stays the lake's spill level on purpose: it is the reference the
                // concealed-sample tests compare against.
                applied++;
            }

            return applied;
        }

        /// <summary>
        ///     The spine chord a feature's geometry is measured against: its first control, the unit axis toward its
        ///     last, and the chord's length. Shared so the carver, the end-cap cut below and the gate's diagnostics
        ///     all measure "along the spine" with the same quantity - the carver used to derive this inline while
        ///     the diagnostics used the FIRST SEGMENT's direction instead, which only coincides while the spine is
        ///     perfectly straight.
        /// </summary>
        public static void ResolveSpine(
            List<Point> points,
            out Vector2 originXZ,
            out Vector2 axisXZ,
            out float lengthMeters)
        {
            originXZ = points[0].CenterXZ;
            var spine = points[points.Count - 1].CenterXZ - originXZ;
            lengthMeters = spine.magnitude;
            axisXZ = lengthMeters > 0.0001f ? spine / lengthMeters : Vector2.zero;
        }

        /// <summary>
        ///     True when <paramref name="worldXZ"/> lies past a lake's END CAP, which the carver deliberately does
        ///     not dig: the ribbon stops at the spine's own end, so the ground beyond belongs to the raise closure
        ///     and not to the bed.
        ///     <para>
        ///     A SINGLE definition, shared by the carver that applies the cut and the gate that must respect it.
        ///     When those two disagree the gate demands bed clearance in ground the carve was forbidden to touch;
        ///     a one-cell margin cannot prevent that on its own, because the margin is measured in CELLS while the
        ///     gate samples at fixed fractions of the bed half-width - so it holds at a 16 m cell and fails at a
        ///     15 m one, which is what made the cell size look like a knife-edge rather than a knob.
        ///     </para>
        ///     <para>
        ///     The cut sits one cell BEYOND the spine's end rather than on it: the end control's bed-clearance
        ///     sample interpolates the four cells around it, so dropping those just outside the cut pulls natural
        ///     ground into a sample that the carve was otherwise entitled to support.
        ///     </para>
        /// </summary>
        public static bool IsPastLakeEndCut(
            bool clipStart,
            bool clipEnd,
            Vector2 worldXZ,
            Vector2 spineOriginXZ,
            Vector2 spineAxisXZ,
            float spineLengthMeters,
            float cellSize)
        {
            if (!clipStart && !clipEnd)
                return false;
            if (spineLengthMeters <= 0.0001f)
                return false;

            var along = Vector2.Dot(worldXZ - spineOriginXZ, spineAxisXZ);
            var endBand = cellSize;
            return (clipStart && along < -endBand) || (clipEnd && along > spineLengthMeters + endBand);
        }

        /// <summary>
        ///     <see cref="IsPastLakeEndCut"/> for a feature and one of its controls, resolving the spine itself.
        ///     False for rivers, closed ribbons and interior controls, none of which have an end cap.
        /// </summary>
        public static bool IsPastLakeEndCut(
            Feature feature,
            int controlIndex,
            Vector2 worldXZ,
            float cellSize)
        {
            if (feature == null || feature.Closed || feature.IsRiver || feature.Points.Count < 2)
                return false;

            var clipStart = controlIndex == 0;
            var clipEnd = controlIndex == feature.Points.Count - 1;
            if (!clipStart && !clipEnd)
                return false;

            ResolveSpine(feature.Points, out var originXZ, out var axisXZ, out var lengthMeters);
            return IsPastLakeEndCut(
                clipStart, clipEnd, worldXZ, originXZ, axisXZ, lengthMeters, cellSize);
        }

        /// <summary>
        ///     Resolves one end of a lake's span from the control that currently sits there, returning where the
        ///     ground is HIGHER THAN THE WATER ACROSS THE RIBBON'S WHOLE WIDTH, pushed
        ///     <paramref name="overshootMeters"/> further out so the end cap finishes inside the shore.
        ///     <para>
        ///     Two cases, because the generated control can be on either side of the waterline: over water it walks
        ///     outward to the first station that is enclosed, and on dry ground it walks back in until the
        ///     cross-section is no longer enclosed, taking the last enclosed station as the edge. False when
        ///     enclosure is not reached within the search reach, so an unbounded basin is left alone rather than
        ///     fitted to a guess.
        ///     </para>
        /// </summary>
        private static bool TryResolveBasinEnd(
            LandformField field,
            float spillWorldY,
            Vector2 fromXZ,
            Vector2 outward,
            float halfWidthMeters,
            float overshootMeters,
            float maxOutwardMeters,
            out Vector2 endXZ)
        {
            endXZ = fromXZ;
            var step = Mathf.Max(2f, field.CellSize * 0.5f);
            var reach = Mathf.Max(512f, field.CellSize * 200f);
            // Outward is limited to the lake's own extent; inward (shortening a spine that started on
            // dry ground) is always safe, so it keeps the full search.
            var outwardReach = Mathf.Min(reach, Mathf.Max(0f, maxOutwardMeters));
            var overshoot = Mathf.Max(0f, overshootMeters);
            var level = spillWorldY - WaterlineToleranceMeters;
            var perpendicular = new Vector2(-outward.y, outward.x);

            if (!IsEndSealed(field, fromXZ, outward, perpendicular, halfWidthMeters, level))
            {
                var run = 0;
                for (var distance = step; distance <= outwardReach; distance += step)
                {
                    var probe = fromXZ + outward * distance;
                    if (!IsEndSealed(field, probe, outward, perpendicular, halfWidthMeters, level))
                    {
                        run = 0;
                        continue;
                    }

                    if (++run < WaterlineConfirmStations)
                        continue;

                    // Back off the confirming stations so the edge sits at the FIRST station that was enclosed,
                    // then overshoot it into the shore.
                    endXZ = probe - outward * (step * (WaterlineConfirmStations - 1)) + outward * overshoot;
                    return true;
                }

                return false;
            }

            var lastEnclosed = fromXZ;
            for (var distance = step; distance <= reach; distance += step)
            {
                var probe = fromXZ - outward * distance;
                if (!IsEndSealed(field, probe, outward, perpendicular, halfWidthMeters, level))
                {
                    endXZ = lastEnclosed + outward * overshoot;
                    return true;
                }

                lastEnclosed = probe;
            }

            return false;
        }

        /// <summary>
        /// True when the ground JUST BEYOND this station is at or above the lake's level across the ribbon's
        /// entire width - two bands in front of the end cut, each sampled from edge to edge.
        /// <para>
        /// This is the condition the authored lake satisfies, and it is deliberately measured in FRONT of the
        /// cut rather than on it: the samples on the station itself are the lake's own bed, which the carve is
        /// about to dig below the water, so demanding dry ground there would ask the basin to be above its own
        /// lake. What has to be higher than the water is the ground the water's end FACE runs into. Measured on
        /// seed 1 with the axis-only crossing, the ribbon stopped where the centre line met the water and the
        /// water then stood proud of a shelf 4 m below it for 200 m past each end - the "reaching not enough
        /// length, water higher than terrain" failure.
        /// </para>
        /// </summary>
        private static bool IsEndSealed(
            LandformField field,
            Vector2 station,
            Vector2 outward,
            Vector2 perpendicular,
            float halfWidthMeters,
            float level)
        {
            const int CrossSectionSamples = 5;
            const int Bands = 2;
            var halfWidth = Mathf.Max(1f, halfWidthMeters);
            var ahead = Mathf.Max(field.CellSize * 2f, halfWidth * 0.1f);
            for (var band = 1; band <= Bands; band++)
            {
                var line = station + outward * (ahead * band);
                for (var i = 0; i < CrossSectionSamples; i++)
                {
                    var t = i / (float)(CrossSectionSamples - 1) * 2f - 1f;
                    var probe = line + perpendicular * (halfWidth * t);
                    if (LandformFieldSampling.SampleBilinear(field, probe.x, probe.y) < level)
                        return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Straight spine: the two ends of the lake's major axis with two controls evenly spaced between
        /// them. Replaces the medial spine, whose zig-zag centres were a rendering artefact rather than a
        /// measurement - the ribbon is a tube along the axis, so following the basin's wiggles bought nothing.
        /// </summary>
        private static List<SpineSample> ResolveLakeSpine(LakeRecord lake, HydrologyProfile profile)
        {
            // An AUTHORED outline is FOLLOWED when there is one: its per-station cross-sections supply both the centre
            // and the width, so the basin is dug to the shape that was drawn - and the mesh is built from that same
            // ring, so the two finally describe the same water.
            if (TryBuildOutlineFittedSpine(lake, out var fitted))
                return fitted;

            // Otherwise the profile's ONE ideal radius, exactly as before. A generated lake, or one that reached the
            // footprint plan carrying bounds alone, has no outline to follow and must not change shape.
            if (TryResolveAxisSpan(lake, out var centroid, out var axis, out var min, out var max,
                    out var halfWidth))
                return BuildStraightSpine(centroid, axis, min, max, halfWidth);
            return BuildBoundsSpine(lake, profile);
        }

        /// <summary>
        ///     The rendered half-width for one lake control: a FITTED sample's own width, otherwise the profile radius.
        /// </summary>
        /// <remarks>
        ///     The profile's ideal radius is a single design number for the whole map, so applying it to every control
        ///     carves a straight capsule through a drawn shape. It remains the answer for a lake with no outline to
        ///     follow, which is why this is a per-sample choice rather than a change of policy.
        /// </remarks>
        private static float ResolveTargetHalfWidth(
            SpineSample sample,
            float idealHalfWidth,
            float uniformHalfWidth) =>
            sample.Fitted
                ? Mathf.Max(MinCredibleBankMeters, sample.HalfWidth)
                : (idealHalfWidth > 0f ? idealHalfWidth : Mathf.Max(uniformHalfWidth, sample.HalfWidth));

        /// <summary>
        /// The lake's own major axis and its transverse half-extent, measured from the ordered shoreline
        /// loop when it has one and from the basin cell raster otherwise.
        /// </summary>
        private static bool TryResolveAxisSpan(
            LakeRecord lake,
            out Vector2 centroid,
            out Vector2 axis,
            out float min,
            out float max,
            out float halfWidth)
        {
            centroid = Vector2.zero;
            axis = Vector2.right;
            min = 0f;
            max = 0f;
            halfWidth = 0f;
            if (lake == null)
                return false;

            IReadOnlyList<Vector2> ring = null;
            if (lake.OutlineXZ != null && lake.OutlineXZ.Length >= 4)
            {
                // The traced shoreline repeats its first vertex; that duplicate would skew the principal
                // axis and the extent, so fit against the de-duplicated ring.
                ring = WithoutClosingDuplicate(lake.OutlineXZ);
            }
            else if (lake.BasinCellCentersXZ != null && lake.BasinCellCentersXZ.Length >= 3)
            {
                ring = lake.BasinCellCentersXZ;
            }

            if (ring == null || !TryResolveMajorAxis(ring, out centroid, out axis))
                return false;

            ResolveAxisExtent(ring, centroid, axis, out min, out max);
            if (max - min < 1f)
                return false;

            // The basin's true half-width across the axis. This is what the uniform ribbon has to cover,
            // measured from the same shoreline the axis came from.
            var perpendicular = new Vector2(-axis.y, axis.x);
            for (var i = 0; i < ring.Count; i++)
                halfWidth = Mathf.Max(halfWidth, Mathf.Abs(Vector2.Dot(ring[i] - centroid, perpendicular)));
            halfWidth = Mathf.Max(halfWidth, MinCredibleBankMeters);
            return true;
        }

        /// <summary>
        /// Evenly spaced controls along the axis, inset so every one sits strictly inside the shoreline rather
        /// than on the traced boundary.
        /// </summary>
        private static List<SpineSample> BuildStraightSpine(
            Vector2 centroid,
            Vector2 axis,
            float min,
            float max,
            float halfWidth)
        {
            var length = max - min;
            var inset = Mathf.Min(length * 0.25f, Mathf.Max(0.5f, length * 0.02f));
            if (length > inset * 4f)
            {
                min += inset;
                max -= inset;
            }

            var count = Mathf.Clamp(LakeStraightControlCount, 2, MaxLakeSpinePoints);
            var samples = new List<SpineSample>(count);
            for (var i = 0; i < count; i++)
            {
                var t = i / (float)(count - 1);
                samples.Add(new SpineSample(
                    centroid + axis * Mathf.Lerp(min, max, t), halfWidth));
            }

            return samples;
        }

        /// <summary>
        /// Last resort: a straight spine with one constant width from the lake bounds. Always emits two
        /// distinct points so a bounds-only lake can never reach the hard-failing water stage degenerate.
        /// </summary>
        private static List<SpineSample> BuildBoundsSpine(LakeRecord lake, HydrologyProfile profile)
        {
            var bounds = lake.BoundsXZ;
            var horizontal = bounds.width >= bounds.height;
            var span = Mathf.Max(1f, horizontal ? bounds.width : bounds.height);
            var halfWidth = Mathf.Max(
                profile.MinRiverWidthMeters * 0.5f,
                (horizontal ? bounds.height : bounds.width) * 0.5f);
            var axis = horizontal ? new Vector2(1f, 0f) : new Vector2(0f, 1f);
            var halfSpan = Mathf.Max(span * 0.5f, halfWidth);
            return new List<SpineSample>(2)
            {
                new(bounds.center - axis * halfSpan, halfWidth),
                new(bounds.center + axis * halfSpan, halfWidth)
            };
        }

        /// <summary>
        /// Drops a trailing vertex that repeats the first one, which is how the lake outline tracer
        /// closes its ring.
        /// </summary>
        private static IReadOnlyList<Vector2> WithoutClosingDuplicate(Vector2[] ring)
        {
            if (ring.Length < 2)
                return ring;
            var last = ring[ring.Length - 1];
            var first = ring[0];
            if ((last - first).sqrMagnitude > 0.0001f)
                return ring;

            var trimmed = new Vector2[ring.Length - 1];
            System.Array.Copy(ring, trimmed, trimmed.Length);
            return trimmed;
        }

        private static bool TryResolveMajorAxis(
            IReadOnlyList<Vector2> points,
            out Vector2 centroid,
            out Vector2 axis)
        {
            centroid = Vector2.zero;
            axis = Vector2.right;
            if (points == null || points.Count == 0)
                return false;

            for (var i = 0; i < points.Count; i++)
                centroid += points[i];
            centroid /= points.Count;

            float sxx = 0f, sxz = 0f, szz = 0f;
            for (var i = 0; i < points.Count; i++)
            {
                var dx = points[i].x - centroid.x;
                var dz = points[i].y - centroid.y;
                sxx += dx * dx;
                sxz += dx * dz;
                szz += dz * dz;
            }

            if (sxx + szz < 1e-4f)
                return false;

            var half = (sxx + szz) * 0.5f;
            var lambda = half + Mathf.Sqrt(((sxx - szz) * 0.5f) * ((sxx - szz) * 0.5f) + sxz * sxz);
            axis = Mathf.Abs(sxz) > 1e-6f
                ? new Vector2(lambda - szz, sxz)
                : (sxx >= szz ? Vector2.right : Vector2.up);
            axis = axis.sqrMagnitude < 1e-8f ? Vector2.right : axis.normalized;
            return true;
        }

        private static void ResolveAxisExtent(
            IReadOnlyList<Vector2> points,
            Vector2 centroid,
            Vector2 axis,
            out float min,
            out float max)
        {
            min = float.PositiveInfinity;
            max = float.NegativeInfinity;
            for (var i = 0; i < points.Count; i++)
            {
                var t = Vector2.Dot(points[i] - centroid, axis);
                min = Mathf.Min(min, t);
                max = Mathf.Max(max, t);
            }
        }
    }
}
