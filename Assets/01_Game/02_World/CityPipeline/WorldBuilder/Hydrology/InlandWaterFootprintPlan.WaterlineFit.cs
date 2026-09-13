using System.Collections.Generic;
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
        /// Lowers a lake control's water surface so it sits BELOW whatever ground is above it.
        /// <para>
        /// This is the mechanism a hand-authored replacement of seed 1's lake used, and it is the reverse of
        /// raising terrain to meet the water. Where the ground is at or above the lake surface - a city pad,
        /// a basin rim, a ridge - dropping the surface clear of that ground conceals the water instead. The
        /// authored version lowered one control from 88.9 m to 79.9 m where it passed over a pad flattened
        /// to 88.9 m, i.e. a margin of about 9 m, and that single edit produced a clean cut-off at the city
        /// with no terrain moved at all. The terrain-side approach (bank raise, raise closure) is expensive,
        /// builds a rim around every lake, and fights the ribbon's own gate.
        /// </para>
        /// <para>
        /// Only ground within <paramref name="marginMeters"/> above the surface is touched, so a control
        /// over deep water keeps the lake's level and ground already well clear of the water is left alone:
        /// where the ground stands more than the margin above the surface the water is concealed already
        /// and nothing is required. Dipping a control to <c>ground - margin</c> can only ever lower it.
        /// </para>
        /// <para>
        /// The SPANS between controls are sampled too, and this is the part that matters: every generated
        /// control sits over deep water, so a control-only walk fires zero times even where a city pad
        /// crosses the lake (proved on seed 1 - identical output). A pad lies BETWEEN two controls, so the
        /// span is walked and each high-ground sample dips the nearer control, which is the automated form
        /// of the hand-authored edit.
        /// </para>
        /// </summary>
        public int DipLakesUnderHighGround(LandformField field, float marginMeters)
        {
            if (field == null || _features == null)
                return 0;

            var margin = Mathf.Max(0f, marginMeters);
            var dipped = 0;
            for (var f = 0; f < _features.Count; f++)
            {
                var feature = _features[f];
                if (feature == null || feature.IsRiver || feature.Points.Count == 0)
                    continue;

                dipped += DipLakeUnderHighGround(field, feature, margin);
            }

            return dipped;
        }

        /// <summary>
        /// Lowers the INTERIOR controls of one lake that stand under high ground crossing the basin. Returns how
        /// many changed.
        /// <para>
        /// INTERIOR ONLY, because the two END controls are owned by the terrain-derived span fit
        /// (<see cref="ApplyTerrainDerivedSpans"/>), which places them where the ground meets the lake's level
        /// and sets their surface just under it. A fitted end is buried BY CONSTRUCTION, so this dip would read
        /// it as "high ground standing above the water" and sink it a further whole margin - measured on seed 1
        /// that put an already-hidden west end 50 m below its plateau, and the steep ramp it created left the
        /// next middle control's bed 2.12 m high. Dipping an interior control cannot move the span: it is
        /// already between the two ends.
        /// </para>
        /// </summary>
        private static int DipLakeUnderHighGround(LandformField field, Feature feature, float margin)
        {
            var points = feature.Points;
            var last = points.Count - 1;
            if (last <= 1)
                return 0;

            var targets = new float[points.Count];
            for (var i = 0; i < targets.Length; i++)
                targets[i] = float.PositiveInfinity;

            CollectSpanDipTargets(field, feature, points, targets, margin);

            var dipped = 0;
            for (var i = 1; i < last; i++)
            {
                var point = points[i];
                if (point.CarveSkipped || targets[i] >= point.SurfaceWorldY)
                    continue;

                point.SurfaceWorldY = targets[i];
                dipped++;
            }

            return dipped;
        }

        /// <summary>
        /// Walks every span between consecutive controls and records the dip each high-ground sample demands
        /// on its nearer control; the caller decides which controls may actually take one. A control takes the
        /// DEEPEST requirement over all its samples.
        /// </summary>
        private static void CollectSpanDipTargets(
            LandformField field,
            Feature feature,
            List<Point> points,
            float[] targets,
            float margin)
        {
            for (var i = 0; i + 1 < points.Count; i++)
            {
                var a = points[i];
                var b = points[i + 1];
                if (a.CarveSkipped && b.CarveSkipped)
                    continue;

                var length = (b.CenterXZ - a.CenterXZ).magnitude;
                if (length < 0.01f)
                    continue;

                var step = Mathf.Max(2f, field.CellSize * 0.5f);
                var samples = Mathf.Max(1, Mathf.CeilToInt(length / step));
                for (var s = 0; s <= samples; s++)
                {
                    var t = s / (float)samples;
                    var xz = Vector2.Lerp(a.CenterXZ, b.CenterXZ, t);
                    // Reference the SPILL level, not the interpolated current surfaces: those are already
                    // dipped, and comparing against them is the ratchet described above.
                    var target = ResolveDipTarget(field, xz, feature.SurfaceWorldY, margin);
                    if (float.IsPositiveInfinity(target))
                        continue;

                    var owner = t < 0.5f ? i : i + 1;
                    if (points[owner].CarveSkipped)
                        owner = t < 0.5f ? i + 1 : i;
                    if (points[owner].CarveSkipped)
                        continue;

                    targets[owner] = Mathf.Min(targets[owner], target);
                }
            }
        }

        /// <summary>
        /// The surface level that keeps this ground clear of the water, or positive infinity when no dip is
        /// warranted. A non-finite answer means "leave this ground alone", so callers never raise a surface.
        /// </summary>
        private static float ResolveDipTarget(
            LandformField field,
            Vector2 centerXZ,
            float surfaceWorldY,
            float margin)
        {
            var ground = LandformFieldSampling.SampleBilinear(field, centerXZ.x, centerXZ.y);
            if (ground < surfaceWorldY)
                return float.PositiveInfinity;

            return ground - margin;
        }

        /// <summary>
        /// Walks the terrain outward from each control and, if the lake needs more, adopts the widest
        /// waterline it measured as the rendered half-width for EVERY control of that lake.
        /// <para>
        /// Uniform is the contract, not an optimisation. Fitting each control independently is what put
        /// seed 1's lake at 62 m at the thin end and 448 m mid-basin, and width variation is exactly what
        /// drives the cubic ribbon's convexity - the source of the uphill-overshoot failures that had been
        /// getting repaired downstream all session. So the measurement is taken per control and the WIDEST
        /// requirement is applied to the whole feature: the ribbon stays uniform and the edge still lands
        /// in the ground that hides it.
        /// </para>
        /// <para>
        /// Widen only, and only as a feature. A measured waterline narrower than the planned half-width is
        /// the ribbon's own edge showing through, not the terrain's, and adopting it per control would both
        /// break the uniform width and ratchet the lake shut over successive repair passes.
        /// </para>
        /// <para>
        /// Lakes only: a river's course is set by the flow network, not by the terrain's local waterline.
        /// Returns how many controls changed.
        /// </para>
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

                changed += WidenLakeToWaterline(field, feature, maxReachMeters);
            }

            return changed;
        }

        /// <summary>
        /// Widens one lake uniformly to its own widest measured waterline. Returns how many controls changed.
        /// </summary>
        private static int WidenLakeToWaterline(
            LandformField field,
            Feature feature,
            float maxReachMeters)
        {
            var points = feature.Points;
            var current = 0f;
            var required = 0f;
            for (var p = 0; p < points.Count; p++)
            {
                var point = points[p];
                if (point.CarveSkipped)
                    continue;

                current = Mathf.Max(current, point.TargetWetHalfWidthMeters);
                required = Mathf.Max(
                    required, ResolveAdoptableHalfWidth(field, points, p, maxReachMeters));
            }

            if (required < MinCredibleBankMeters || required <= current + 1f)
                return 0;

            var changed = 0;
            for (var p = 0; p < points.Count; p++)
            {
                var point = points[p];
                if (point.CarveSkipped || point.TargetWetHalfWidthMeters >= required)
                    continue;

                point.TargetWetHalfWidthMeters = required;
                changed++;
            }

            return changed;
        }

        /// <summary>
        /// The half-width this control's waterline requires, or zero when the control cannot be fitted.
        /// </summary>
        private static float ResolveAdoptableHalfWidth(
            LandformField field,
            List<Point> points,
            int index,
            float maxReachMeters)
        {
            var point = points[index];

            // Only a control actually sitting in a basin can be fitted. On flat or already-dry ground the
            // very first outward step is at or above the surface, and adopting it would collapse the ribbon
            // to a single step - which took a synthetic lake fixture from water to no water at all.
            if (LandformFieldSampling.SampleBilinear(field, point.CenterXZ.x, point.CenterXZ.y)
                >= point.SurfaceWorldY - 0.01f)
                return 0f;

            var normal = ResolveBankDirection(points, index);
            var reach = Mathf.Max(maxReachMeters, point.TargetWetHalfWidthMeters * 4f);
            var sideA = ResolveWaterlineDistance(field, point, normal, reach, out var foundA);
            var sideB = ResolveWaterlineDistance(field, point, -normal, reach, out var foundB);

            // A side that never reached the waterline within reach is NOT a measurement, and must not
            // contribute. It used to fall back to the full allowance, which was harmless while each control
            // adopted its own fit, but a feature-wide maximum amplifies it: one open-ended control then
            // drags the whole lake out to the reach. Measured on seed 1 lake 13308609463662049896: that
            // turned the uniform 303 m into 616 = 600 (reach) + 16 (concealed). The area-derived width is
            // the better estimate there, so an unfound waterline simply contributes nothing.
            if (!foundA && !foundB)
                return 0f;

            sideA = foundA ? sideA : 0f;
            sideB = foundB ? sideB : 0f;

            // OVERSHOOT, then add the concealed band. This is the whole point: where the ribbon runs past
            // the waterline into ground that rises above the surface, the terrain hides the ribbon's edge
            // and the water terminates cleanly (confirmed by eye in-scene). Where it stops exactly at the
            // waterline the edge is exposed. Taking the FARTHER crossing guarantees the edge is buried on
            // the nearer side; the rendered half-width is then waterline + ConcealedEdgeMeters so that
            // ResolveShorelineHalfWidth (= target - concealed) lands back ON the measured waterline and the
            // water still covers the basin.
            return Mathf.Max(sideA, sideB) + Mathf.Max(0f, point.ConcealedEdgeMeters);
        }

        /// <summary>
        /// Distance from a control, along one bank direction, to the first sample whose terrain reaches the
        /// control's water surface. Returns <paramref name="reach"/> and sets <paramref name="found"/> false
        /// when the ground never rises that far, so the caller can tell "the waterline is at least this far
        /// out" from a real crossing instead of adopting the allowance as if it were measured.
        /// </summary>
        private static float ResolveWaterlineDistance(
            LandformField field,
            Point point,
            Vector2 direction,
            float reach,
            out bool found)
        {
            found = false;
            var step = Mathf.Max(2f, field.CellSize * 0.5f);
            for (var distance = step; distance <= reach; distance += step)
            {
                var probe = point.CenterXZ + direction * distance;
                if (probe.x < field.OriginXZ.x || probe.y < field.OriginXZ.y)
                {
                    found = true;
                    return distance;
                }

                var terrain = LandformFieldSampling.SampleBilinear(field, probe.x, probe.y);
                if (terrain >= point.SurfaceWorldY)
                {
                    found = true;
                    return distance;
                }
            }

            return reach;
        }
    }
}
