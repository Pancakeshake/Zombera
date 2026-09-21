using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Turns sampled spline positions into the plain <see cref="AuthoredWaterCourse" /> the WorldBuilder consumes.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     DELIBERATELY SPLINE-FREE. Every method here takes and returns only plain data, so the conversion is
    ///     testable without a <c>SplineContainer</c> - which matters, because that type exposes no public API to add
    ///     a spline, so a container-based test could only be written by writing its private serialized list through
    ///     a <c>SerializedObject</c>. The MonoBehaviour that reads real splines is a thin adapter over this.
    ///     </para>
    ///     <para>
    ///     Resampling is not cosmetic. The router and the carve both reason about a course whose controls are
    ///     reasonably dense: two knots a kilometre apart describe a line, and a lake authored as four widely spaced
    ///     knots would be read as a quadrilateral by every consumer downstream.
    ///     </para>
    /// </remarks>
    public static class WorldRiverCourseSampler
    {
        /// <summary>
        ///     Fewest segments a course is resampled into, whatever its length.
        /// </summary>
        /// <remarks>
        ///     Three rather than one: a CLOSED course samples one point per segment, so fewer than three segments
        ///     cannot produce the three distinct vertices a lake ring needs.
        /// </remarks>
        public const int MinSegments = 3;

        /// <summary>Ceiling on segments, so a pathological spline cannot stall a solve.</summary>
        public const int MaxSegments = 512;

        /// <summary>Distinct vertices a closed course needs; below this it is not a ring.</summary>
        public const int MinClosedPoints = 3;

        /// <summary>Vertices an open course needs; below this it has no direction.</summary>
        public const int MinOpenPoints = 2;

        /// <summary>
        ///     Segments for a course of this length, so consecutive controls are never further apart than
        ///     <paramref name="maxSpacingMeters" />.
        /// </summary>
        public static int ResolveSegments(float lengthMeters, float maxSpacingMeters)
        {
            var spacing = Mathf.Max(1f, maxSpacingMeters);
            var length = Mathf.Max(0f, lengthMeters);
            return Mathf.Clamp(Mathf.CeilToInt(length / spacing), MinSegments, MaxSegments);
        }

        /// <summary>
        ///     How many points a course with <paramref name="segments" /> samples to.
        /// </summary>
        /// <remarks>
        ///     A closed course takes ONE POINT PER SEGMENT: its last sample would land exactly on its first, and a
        ///     ring is implicitly closed, so emitting that duplicate would hand the converter a repeated vertex and
        ///     the renderer a zero-area triangle.
        /// </remarks>
        public static int ResolvePointCount(int segments, bool closed)
        {
            var safe = Mathf.Clamp(segments, MinSegments, MaxSegments);
            return closed ? safe : safe + 1;
        }

        /// <summary>Normalized parameter of sample <paramref name="index" />.</summary>
        public static float ResolveT(int index, int segments) =>
            Mathf.Clamp01(index / (float)Mathf.Max(1, segments));

        /// <summary>
        ///     Builds one course from already-sampled world positions, or reports why it cannot.
        /// </summary>
        /// <remarks>
        ///     The fallback width and depth are written PER POINT rather than left absent, so the value the author
        ///     configured on the source is carried explicitly. A short array would read downstream as
        ///     "the source did not author this", which is a different statement and resolves to a different default.
        /// </remarks>
        public static bool TryBuildCourse(
            IReadOnlyList<Vector3> samples,
            bool closed,
            string sourceGuid,
            int splineIndex,
            float fallbackWidthMeters,
            float fallbackDepthMeters,
            bool pointsAreMouthFirst,
            out AuthoredWaterCourse course,
            out string error)
        {
            course = null;
            error = null;

            if (samples == null)
            {
                error = "the course sampled no positions";
                return false;
            }

            var minimum = closed ? MinClosedPoints : MinOpenPoints;
            if (samples.Count < minimum)
            {
                error = "the course sampled " + samples.Count + " control(s); a " +
                        (closed ? "closed" : "open") + " course needs at least " + minimum;
                return false;
            }

            if (string.IsNullOrEmpty(sourceGuid))
            {
                error = "the source has no GUID, so the course has no stable identity";
                return false;
            }

            var count = samples.Count;
            var positionsXZ = new Vector2[count];
            var surfaces = new float[count];
            var widths = new float[count];
            var depths = new float[count];
            // Floored against the same constant the point-list source uses, so a source whose configured default is
            // below the carve's own floor still cannot ask for a bed shallower than the raster can resolve.
            var depth = Mathf.Max(AuthoredWaterPoint.MinDepthMeters, fallbackDepthMeters);
            var width = Mathf.Max(0.01f, fallbackWidthMeters);

            for (var i = 0; i < count; i++)
            {
                // Mouth-first courses are reversed into the upstream-to-downstream order the router and renderer
                // expect. Reading never mutates the spline: only the emitted order changes.
                var source = pointsAreMouthFirst ? count - 1 - i : i;
                var sample = samples[source];
                positionsXZ[i] = new Vector2(sample.x, sample.z);
                // The knot's own height IS the authored water level, matching the point-list source's contract.
                surfaces[i] = sample.y;
                widths[i] = width;
                depths[i] = depth;
            }

            course = new AuthoredWaterCourse
            {
                SourceGuid = sourceGuid,
                SplineIndex = splineIndex,
                Closed = closed,
                PointsXZ = positionsXZ,
                SurfaceWorldYMeters = surfaces,
                WidthMeters = widths,
                DepthMeters = depths,
                // A spline carries no waterfall channel, so this reach declares none - which is different from
                // declaring none at any particular point.
                Waterfall = Array.Empty<bool>()
            };
            return true;
        }
    }
}
