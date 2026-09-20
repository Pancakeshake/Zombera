using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Containment geometry for one generated river reach, plus its surface and flow data.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Built from the RIBBON SAMPLES the mesh was built from - the same <c>WaterRibbonSampler</c> output the
    ///     carve was validated against - so a query and the drawn ribbon cannot disagree about where the water is.
    ///     That coupling is the whole reason the owned renderer reuses the sampler rather than inventing its own
    ///     centreline: if the query used a different curve than the mesh, a player could stand on water or sink
    ///     through a bank, and no test would catch it because both halves would be individually self-consistent.
    ///     </para>
    ///     <para>
    ///     Containment is per-SEGMENT, each segment an oriented rectangle spanning its two samples. A ribbon is a
    ///     swept band, not a polygon, so a point-in-polygon test does not apply; the rectangles tile the band and
    ///     their union is the ribbon. Using rectangles rather than an exact swept boundary means a point in the
    ///     small wedge outside a sharp bend reads as inside - a difference of at most a fraction of the width at a
    ///     bend, which is below the resolution anything gameplay-facing cares about, and it makes the test branch-free
    ///     and allocation-free per query.
    ///     </para>
    /// </remarks>
    public sealed class WaterRibbonShape
    {
        /// <summary>Two samples of the ribbon, as an oriented box: origin, forward axis, half extents.</summary>
        private readonly struct Segment
        {
            public readonly Vector2 Origin;
            public readonly Vector2 Axis;
            public readonly Vector2 Normal;
            public readonly float Length;
            public readonly float HalfWidthStart;
            public readonly float HalfWidthEnd;
            public readonly float DepthStart;
            public readonly float DepthEnd;
            public readonly float BaseSurfaceYStart;
            public readonly float BaseSurfaceYEnd;
            public readonly Vector3 Flow;

            public Segment(
                Vector2 origin,
                Vector2 axis,
                Vector2 normal,
                float length,
                float halfWidthStart,
                float halfWidthEnd,
                float depthStart,
                float depthEnd,
                float baseSurfaceYStart,
                float baseSurfaceYEnd,
                Vector3 flow)
            {
                Origin = origin;
                Axis = axis;
                Normal = normal;
                Length = length;
                HalfWidthStart = halfWidthStart;
                HalfWidthEnd = halfWidthEnd;
                DepthStart = depthStart;
                DepthEnd = depthEnd;
                BaseSurfaceYStart = baseSurfaceYStart;
                BaseSurfaceYEnd = baseSurfaceYEnd;
                Flow = flow;
            }
        }

        private readonly List<Segment> _segments = new();
        private readonly List<Vector2> _centers = new();

        public int SegmentCount => _segments.Count;

        /// <summary>Ribbon centreline, upstream to downstream, for diagnostics and gizmos.</summary>
        public IReadOnlyList<Vector2> Centers => _centers;

        public Rect BoundsXZ { get; private set; }

        public static WaterRibbonShape Build(
            IReadOnlyList<Vector3> centers,
            IReadOnlyList<float> halfWidths,
            IReadOnlyList<float> depths,
            IReadOnlyList<Vector3> flows)
        {
            if (centers == null || centers.Count < 2 || halfWidths == null)
                return null;

            var shape = new WaterRibbonShape();
            var minX = float.PositiveInfinity;
            var minZ = float.PositiveInfinity;
            var maxX = float.NegativeInfinity;
            var maxZ = float.NegativeInfinity;

            for (var i = 0; i < centers.Count - 1; i++)
            {
                var a = centers[i];
                var b = centers[i + 1];
                var delta = new Vector2(b.x - a.x, b.z - a.z);
                var length = delta.magnitude;
                if (length < 1e-4f)
                    continue;

                var axis = delta / length;
                var normal = new Vector2(-axis.y, axis.x);
                var start = new Vector2(a.x, a.z);
                shape._segments.Add(new Segment(
                    start,
                    axis,
                    normal,
                    length,
                    HalfWidthAt(halfWidths, i),
                    HalfWidthAt(halfWidths, i + 1),
                    DepthAt(depths, i),
                    DepthAt(depths, i + 1),
                    a.y,
                    b.y,
                    FlowAt(flows, i)));

                shape._centers.Add(start);
                Expand(ref minX, ref minZ, ref maxX, ref maxZ, a, HalfWidthAt(halfWidths, i));
                Expand(ref minX, ref minZ, ref maxX, ref maxZ, b, HalfWidthAt(halfWidths, i + 1));
            }

            if (shape._segments.Count == 0)
                return null;

            shape._centers.Add(new Vector2(centers[^1].x, centers[^1].z));
            shape.BoundsXZ = new Rect(minX, minZ, maxX - minX, maxZ - minZ);
            return shape;
        }

        private static void Expand(
            ref float minX, ref float minZ, ref float maxX, ref float maxZ, Vector3 center, float halfWidth)
        {
            if (center.x - halfWidth < minX) minX = center.x - halfWidth;
            if (center.x + halfWidth > maxX) maxX = center.x + halfWidth;
            if (center.z - halfWidth < minZ) minZ = center.z - halfWidth;
            if (center.z + halfWidth > maxZ) maxZ = center.z + halfWidth;
        }

        private static float HalfWidthAt(IReadOnlyList<float> widths, int index) =>
            widths != null && index >= 0 && index < widths.Count ? Mathf.Max(0f, widths[index]) : 0f;

        private static float DepthAt(IReadOnlyList<float> depths, int index) =>
            depths != null && index >= 0 && index < depths.Count ? Mathf.Max(0.01f, depths[index]) : 1f;

        private static Vector3 FlowAt(IReadOnlyList<Vector3> flows, int index) =>
            flows != null && index >= 0 && index < flows.Count ? flows[index] : Vector3.zero;

        public bool Contains(Vector2 pointXZ) =>
            TryLocate(pointXZ, out _, out _, out _);

        /// <summary>
        ///     Locates <paramref name="pointXZ"/> inside the ribbon, reporting the interpolated surface Y, flow and
        ///     depth at that spot. Uses the CLOSEST containing segment, so a query in the overlap at a bend reports the
        ///     reach it is actually standing on rather than whichever segment happened to be tested first.
        /// </summary>
        public bool TryLocate(Vector2 pointXZ, out float baseSurfaceY, out Vector3 flow, out float depth)
        {
            baseSurfaceY = 0f;
            flow = Vector3.zero;
            depth = 0f;
            if (!BoundsContainsEdges(pointXZ))
                return false;

            var found = false;
            var bestDistance = float.PositiveInfinity;
            for (var i = 0; i < _segments.Count; i++)
            {
                var segment = _segments[i];
                var local = pointXZ - segment.Origin;
                var along = Vector2.Dot(local, segment.Axis);
                if (along < 0f || along > segment.Length)
                    continue;

                var t = segment.Length > 1e-5f ? along / segment.Length : 0f;
                var halfWidth = Mathf.Lerp(segment.HalfWidthStart, segment.HalfWidthEnd, t);
                var across = Vector2.Dot(local, segment.Normal);
                if (Mathf.Abs(across) > halfWidth)
                    continue;

                // Closest to the centreline wins, measured in half-widths so a narrow segment is not beaten by a wide
                // neighbour simply because its centreline is further away in metres.
                var normalized = halfWidth > 1e-4f ? Mathf.Abs(across) / halfWidth : 0f;
                if (normalized >= bestDistance)
                    continue;

                bestDistance = normalized;
                baseSurfaceY = Mathf.Lerp(segment.BaseSurfaceYStart, segment.BaseSurfaceYEnd, t);
                flow = segment.Flow;
                depth = Mathf.Lerp(segment.DepthStart, segment.DepthEnd, t);
                found = true;
            }

            return found;
        }

        /// <summary>
        ///     River depth at a point, tapering toward the banks.
        /// </summary>
        /// <remarks>
        ///     A river is shallowest at its edge and deepest on the centreline, which is what makes wading feel right
        ///     and what a swim/buoyancy system will need. The cross-section is the same shape the terrain carve used -
        ///     a smooth taper from the centreline out to the waterline - so the depth reported here matches the bed
        ///     that was actually dug.
        /// </remarks>
        public static float TaperDepth(float depthAtCenter, float acrossHalfWidths)
        {
            var clamped = Mathf.Clamp01(Mathf.Abs(acrossHalfWidths));
            var profile = 1f - clamped * clamped;
            return Mathf.Max(0.02f, depthAtCenter * profile);
        }

        /// <summary>
        ///     Broad-phase reject, inclusive on all four edges.
        /// </summary>
        /// <remarks>
        ///     Deliberately not <see cref="Rect.Contains"/>, which is exclusive on the max edge and would drop a query
        ///     sitting exactly on the far bank. A broad phase must be conservative: rejecting a point that is really
        ///     inside is a wrong answer, while accepting one that is outside only costs the narrow phase.
        /// </remarks>
        private bool BoundsContainsEdges(Vector2 point) =>
            point.x >= BoundsXZ.xMin && point.x <= BoundsXZ.xMax &&
            point.y >= BoundsXZ.yMin && point.y <= BoundsXZ.yMax;
    }
}
