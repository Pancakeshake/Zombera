using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// One authored water course, as handed over by a scene-visible source.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Deliberately plain data with no Crest or Unity type beyond <see cref="Vector2" />. The City assembly
    ///     cannot reference the Crest assembly (Crest references City, not the other way round), so the reader
    ///     that walks <c>Crest.Spline</c> points lives on the Crest side and implements
    ///     <see cref="IWorldWaterSourceProvider" />; everything downstream of this type stays in the City
    ///     assembly and never learns where the course came from.
    ///     </para>
    ///     <para>
    ///     <see cref="SourceGuid" /> plus <see cref="SplineIndex" /> IS the identity. Generated root names and the
    ///     reconciliation fingerprint are derived from them, so they must be stable across a domain reload, which
    ///     is why the identity is a serialized GUID and an index rather than an object reference.
    ///     </para>
    /// </remarks>
    [Serializable]
    public sealed class AuthoredWaterCourse
    {
        /// <summary>Stable identity of the authoring object. Empty is rejected, not silently hashed.</summary>
        public string SourceGuid;

        /// <summary>Index of this spline within the source object. Two splines on one object are two rivers.</summary>
        public int SplineIndex;

        /// <summary>True for a closed course (a lake body rather than a river reach).</summary>
        public bool Closed;

        /// <summary>Course centreline, upstream to downstream. Must be in the authored order.</summary>
        public Vector2[] PointsXZ = Array.Empty<Vector2>();

        /// <summary>Authored water level per point (a spline point's transform Y).</summary>
        public float[] SurfaceWorldYMeters = Array.Empty<float>();

        /// <summary>Authored wet width per point, in metres.</summary>
        public float[] WidthMeters = Array.Empty<float>();

        /// <summary>Authored carve depth per point, in metres.</summary>
        public float[] DepthMeters = Array.Empty<float>();

        /// <summary>True where this point is an explicit waterfall: the one place a drop is intended.</summary>
        public bool[] Waterfall = Array.Empty<bool>();

        /// <summary>Number of points, taken from the centreline.</summary>
        public int PointCount => PointsXZ?.Length ?? 0;

        /// <summary>
        ///     The authored value at <paramref name="index" />, or <paramref name="fallback" /> when the array is
        ///     absent or short - so a source may supply only the fields it authors.
        /// </summary>
        public float ValueAt(float[] values, int index, float fallback) =>
            values != null && index >= 0 && index < values.Length ? values[index] : fallback;

        /// <summary>True when <paramref name="index" /> is marked as an explicit waterfall.</summary>
        public bool IsWaterfallAt(int index) =>
            Waterfall != null && index >= 0 && index < Waterfall.Length && Waterfall[index];
    }

    /// <summary>
    /// Supplies the WorldBuilder with AUTHORED inland water instead of the placeholder course.
    /// </summary>
    /// <remarks>
    ///     Implemented on the Crest side (a component that reads its own Crest splines) and referenced explicitly
    ///     by the WorldBuilder stack, so nothing here searches the scene at runtime.
    /// </remarks>
    public interface IWorldWaterSourceProvider
    {
        /// <summary>
        ///     Authored river courses. An EMPTY list means this source authors no rivers, which is a valid state
        ///     (a map with no rivers) and must not be confused with "no source configured".
        /// </summary>
        IReadOnlyList<AuthoredWaterCourse> BuildRiverCourses();
    }
}
