using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public sealed partial class WaterRibbonSampler
    {
        /// <summary>
        ///     The same sample, optionally without the left/right edge construction. Callers that only
        ///     read centres and multipliers get identical centre and multiplier values without paying
        ///     for five smoothing passes over both edges. Edges are undefined after a centres-only
        ///     sample; a caller that reads them must sample with <paramref name="buildEdges"/> true.
        /// </summary>
        public bool TrySample(
            IReadOnlyList<Vector3> controls,
            IReadOnlyList<float> controlRadiusMultipliers,
            float splineRadius,
            int subdivisions,
            bool closed,
            bool constrainVerticalTangents,
            bool buildEdges) =>
            TrySampleCore(controls, controlRadiusMultipliers, splineRadius, subdivisions, closed,
                constrainVerticalTangents, buildEdges);

        private bool TrySampleCore(
            IReadOnlyList<Vector3> controls,
            IReadOnlyList<float> controlRadiusMultipliers,
            float splineRadius,
            int subdivisions,
            bool closed,
            bool constrainVerticalTangents,
            bool buildEdges)
        {
            Count = 0;
            ControlCount = 0;
            SplineRadius = Mathf.Max(0.01f, splineRadius);
            if (controls == null || controls.Count < 2)
                return false;
            if (closed && controls.Count < 3)
                return false;

            var controlCount = controls.Count;
            _controlCount = controlCount;
            EnsureControls(controlCount);
            var lengthEstimate = CopyControls(controls, controlRadiusMultipliers, controlCount);

            var pointCount = ResolveSampleCount(lengthEstimate, subdivisions);
            EnsureSamples(pointCount);

            var splinePointCount = closed ? controlCount + 1 : controlCount;
            var hullLength = (splinePointCount - 1) * 3 + 1;
            EnsureHull(hullLength);
            BuildHull(controlCount, hullLength, closed);
            if (constrainVerticalTangents)
                ConstrainVerticalTangents(hullLength);

            _centers[0] = _hull[0];
            _multipliers[0] = _controlMultipliers[0];
            for (var i = 1; i < pointCount; i++)
            {
                var t = i / (float)(pointCount - 1);
                _centers[i] = InterpolateCubicPosition(splinePointCount, t);
                _multipliers[i] = InterpolateMultiplier(t, controlCount);
            }

            // RIVERS ONLY, and the surface the gate measures is the surface the mesh draws.
            if (constrainVerticalTangents && ClampRiverDownhill)
                ClampDownhillCentres(pointCount);

            if (buildEdges)
            {
                BuildEdges(pointCount, closed);
                // Crest fixes the closed-seam edge before resolving overlaps, then smooths both edges.
                if (closed)
                {
                    var midpoint = Vector3.Lerp(_right[0], _right[pointCount - 1], 0.5f);
                    _right[0] = midpoint;
                    _right[pointCount - 1] = midpoint;
                }

                ResolveOverlaps(_left, pointCount);
                ResolveOverlaps(_right, pointCount);
                SmoothEdges(_left, pointCount);
                SmoothEdges(_right, pointCount);
            }

            ControlCount = controlCount;
            Count = pointCount;
            return true;
        }

        /// <summary>
        ///     Holds a river's sampled surface at or below the straight line between the two control levels that
        ///     bracket it, and at or below the sample upstream of it, so the rendered water never runs uphill and
        ///     never bulges above the levels it was authored with.
        /// </summary>
        /// <remarks>
        ///     A terrain-following surface climbs wherever the course crosses rising ground, and the cubic then
        ///     amplifies the climb between controls. The water level cannot be raised to match - that floods the
        ///     upstream reach - so the only correct reading is the lower of the two: the reach becomes a pool at
        ///     the upstream level and the carve cuts the sill. Clamping here rather than in the plan keeps the
        ///     validator and the drawn mesh on the same curve, which is what makes the gate number meaningful.
        ///     <para>
        ///     THE CHORD CAP IS LOAD-BEARING FOR THE BANK GATE. The cubic bulges up to about a metre above the
        ///     control levels on a bend, and the carved bank was shaped to those levels: the ribbon then hangs
        ///     over ground that is lower than the water it draws, which reads as both a narrow waterline and a
        ///     missing bank freeboard. Holding the surface to the chord removes both at the source.
        ///     </para>
        ///     <para>
        ///     shortcut: a climb is rendered as a level pool and may sit under the terrain that caused it, so
        ///     the water there is hidden; replace with a course split at the divide when routing can do that.
        ///     </para>
        /// </remarks>
        private void ClampDownhillCentres(int pointCount)
        {
            for (var i = 1; i < pointCount; i++)
            {
                var y = _centers[i].y;
                var chord = ChordSurfaceY(i, pointCount);
                if (y > chord)
                    y = chord;
                if (y > _centers[i - 1].y)
                    y = _centers[i - 1].y;
                _centers[i].y = y;
            }
        }

        /// <summary>Linear surface between the two controls bracketing a sample, at that sample's parameter.</summary>
        private float ChordSurfaceY(int sampleIndex, int pointCount)
        {
            if (_controlCount <= 1)
                return _controls[0].y;

            var t = sampleIndex / (float)(pointCount - 1) * (_controlCount - 1);
            var index = Mathf.Clamp(Mathf.FloorToInt(t), 0, _controlCount - 2);
            var fraction = Mathf.Clamp01(t - index);
            return Mathf.Lerp(_controls[index].y, _controls[index + 1].y, fraction);
        }
    }
}