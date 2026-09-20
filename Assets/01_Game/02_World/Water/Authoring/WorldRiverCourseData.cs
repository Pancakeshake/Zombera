using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// One authored control point on a course.
    /// </summary>
    /// <remarks>
    ///     Plain serialized data with no dependency on any spline package. The previous authoring component read its
    ///     geometry out of a third-party spline hierarchy, which made the authored data impossible to inspect, diff or
    ///     author without that package present. A course is now an array of these, so a river is a list of numbers in the
    ///     scene file.
    /// </remarks>
    [Serializable]
    public struct AuthoredWaterPoint
    {
        [Tooltip("World position of this control. Y is the authored water surface level here.")]
        public Vector3 Position;

        [SerializeField, Min(0.01f)]
        [Tooltip("Full wet width at this control, in metres. Zero or less falls back to the source's default width.")]
        private float _widthMeters;

        [SerializeField, Min(0.01f)]
        [Tooltip("Carve depth at this control, in metres. The terrain bed is dug this far below the surface.")]
        private float _depthMeters;

        [SerializeField]
        [Tooltip(
            "Marks this control as an explicit waterfall. Only a marked control may introduce a discontinuous drop; " +
            "without one the fit is entitled to smooth every step, which would erase a deliberate cascade.")]
        private bool _waterfall;

        public float WidthMeters
        {
            get => _widthMeters > 0f ? _widthMeters : 0f;
            set => _widthMeters = value;
        }

        public float DepthMeters
        {
            get => _depthMeters > 0f ? _depthMeters : 0f;
            set => _depthMeters = value;
        }

        public bool IsWaterfall
        {
            get => _waterfall;
            set => _waterfall = value;
        }

        /// <summary>Authored width, or <paramref name="fallback"/> when this control carries none.</summary>
        public float ResolveWidth(float fallback) => _widthMeters > 0f ? _widthMeters : fallback;

        /// <summary>
        ///     Authored depth, floored at <see cref="MinDepthMeters"/>, or the fallback when unauthored.
        /// </summary>
        /// <remarks>
        ///     The floor applies to the FALLBACK as well as to an authored value, and that is the whole point: this is the
        ///     last gate before a course asks the carve for a bed, so a source whose default depth is configured below the
        ///     minimum must not be able to slip a sub-cell trench past it. A course cannot ask for a bed shallower than the
        ///     raster can resolve, whichever branch produced the number.
        /// </remarks>
        public float ResolveDepth(float fallback) =>
            Mathf.Max(MinDepthMeters, _depthMeters > 0f ? _depthMeters : fallback);

        /// <summary>Shallowest bed a course may author, in metres. Matches the carve's own floor.</summary>
        public const float MinDepthMeters = 0.25f;

        public AuthoredWaterPoint(Vector3 position, float widthMeters, float depthMeters, bool waterfall = false)
        {
            Position = position;
            _widthMeters = widthMeters;
            _depthMeters = depthMeters;
            _waterfall = waterfall;
        }
    }

    /// <summary>
    /// One authored water course: a river reach, or a closed loop that becomes a lake.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Identity is <see cref="StableId"/> - a GUID the authoring component assigns once and never changes - plus this
    ///     course's index within the source. That pair is what the converter turns into a hydrology stable id, so it is
    ///     what keeps a generated river recognisable across a rebuild, a domain reload and a scene save. A generated name
    ///     or an object reference would not survive those.
    ///     </para>
    ///     <para>
    ///     <see cref="Closed"/> is what distinguishes a lake from a river: a closed course feeds the existing
    ///     authored-lake path, and an open one feeds river routing.
    ///     </para>
    /// </remarks>
    [Serializable]
    public sealed class AuthoredWaterCourseData
    {
        [Tooltip("Display name. Never used as identity: rename freely.")]
        public string Name = "Course";

        [SerializeField]
        [Tooltip(
            "True for a closed loop, which is authored as a LAKE (a level body with an outline) rather than a river " +
            "reach. A closed course must have at least three controls.")]
        private bool _closed;

        [SerializeField]
        [Tooltip(
            "True when the controls are authored MOUTH FIRST (downstream to upstream). Rivers are traced and rendered " +
            "upstream to downstream, so the converter reverses them; getting this wrong puts the mouth at the source and " +
            "the flow runs backwards.")]
        private bool _pointsAreMouthFirst;

        [SerializeField]
        [Tooltip("Control points, in authored order. At least two are required for an open course, three for a closed one.")]
        private List<AuthoredWaterPoint> _points = new();

        public bool Closed
        {
            get => _closed;
            set => _closed = value;
        }

        public bool PointsAreMouthFirst
        {
            get => _pointsAreMouthFirst;
            set => _pointsAreMouthFirst = value;
        }

        public IReadOnlyList<AuthoredWaterPoint> Points => _points ??= new List<AuthoredWaterPoint>();

        /// <summary>
        ///     Mutable control list, for authoring tooling and tests.
        /// </summary>
        /// <remarks>
        ///     Separate from <see cref="Points"/> so the read path used by the provider cannot be used to mutate a course,
        ///     while editor tooling still has somewhere to append a control.
        /// </remarks>
        public List<AuthoredWaterPoint> MutablePoints => _points ??= new List<AuthoredWaterPoint>();

        public int PointCount => Points.Count;

        /// <summary>
        ///     Validates the course and logs every problem found.
        /// </summary>
        /// <returns>True when the course can be converted to hydrology geometry.</returns>
        public bool Validate()
        {
            var reasons = new List<string>(4);
            var valid = Validate(reasons);
            for (var i = 0; i < reasons.Count; i++)
                Debug.LogWarning($"[AuthoredWaterCourse] {reasons[i]}");
            return valid;
        }

        /// <summary>
        ///     Validates the course, appending a human-readable reason to <paramref name="reasons"/> per problem found.
        /// </summary>
        /// <returns>True when the course can be converted to hydrology geometry.</returns>
        public bool Validate(List<string> reasons)
        {
            var valid = true;
            var points = Points;
            var minimum = _closed ? 3 : 2;
            if (points.Count < minimum)
            {
                reasons?.Add(
                    $"'{Name}' has {points.Count} control(s); a {(_closed ? "closed" : "open")} course needs at least " +
                    $"{minimum}.");
                valid = false;
            }

            for (var i = 0; i < points.Count; i++)
            {
                var position = points[i].Position;
                if (float.IsNaN(position.x) || float.IsNaN(position.y) || float.IsNaN(position.z) ||
                    float.IsInfinity(position.x) || float.IsInfinity(position.y) || float.IsInfinity(position.z))
                {
                    reasons?.Add($"'{Name}' control {i} has a non-finite position {position}.");
                    valid = false;
                }
            }

            // A course whose controls are all at the same XZ has no length, so the ribbon sampler refuses it and the
            // carve would be asked to dig a zero-length channel.
            if (points.Count >= 2 && HasNoHorizontalExtent(points))
            {
                reasons?.Add($"'{Name}' has no horizontal extent; every control shares one XZ position.");
                valid = false;
            }

            return valid;
        }

        private static bool HasNoHorizontalExtent(IReadOnlyList<AuthoredWaterPoint> points)
        {
            var first = points[0].Position;
            for (var i = 1; i < points.Count; i++)
            {
                var delta = points[i].Position - first;
                if (delta.x * delta.x + delta.z * delta.z > 1e-4f)
                    return false;
            }

            return true;
        }
    }
}
