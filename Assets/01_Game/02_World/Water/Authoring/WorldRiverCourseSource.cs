using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Authors inland water courses as plain serialized point data, and serves them to the WorldBuilder as
    /// <see cref="IWorldWaterSourceProvider"/>.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Replaces the previous authoring component, which derived its geometry from a third-party spline hierarchy.
    ///     Each course here is an array of control points carrying position, width, depth, waterfall state and
    ///     open/closed state, so a river is authored and inspected without any spline package installed - and the owned
    ///     water system therefore has no dependency on one.
    ///     </para>
    ///     <para>
    ///     <see cref="SourceGuid"/> plus each course's index IS the identity. Generated bodies and the reconciliation
    ///     fingerprint derive from that pair, so it must be stable across a domain reload - which is why it is a
    ///     serialized GUID rather than an object reference or a generated name.
    ///     </para>
    ///     <para>
    ///     An EMPTY course list is a valid state meaning "this source authors no rivers", which is different from "no
    ///     source configured". The hydrology solver treats the two differently, so this never fabricates a course.
    ///     </para>
    /// </remarks>
    [AddComponentMenu("Zombera/World/Ocean/World River Course Source")]
    [DisallowMultipleComponent]
    public sealed class WorldRiverCourseSource : MonoBehaviour, IWorldWaterSourceProvider
    {
        [SerializeField]
        [Tooltip("Stable identity of this source object. Assigned automatically; do not clear it once courses exist.")]
        private string _sourceGuid;

        [SerializeField, Min(0.01f)]
        [Tooltip("Width in metres used by any control that does not author its own.")]
        private float _fallbackWidthMeters = 40f;

        [SerializeField, Min(0.25f)]
        [Tooltip("Carve depth in metres used by any control that does not author its own.")]
        private float _fallbackDepthMeters = 4f;

        [SerializeField]
        [Tooltip("Authored courses. An open course is a river reach; a closed one becomes a lake.")]
        private List<AuthoredWaterCourseData> _courses = new();

        /// <summary>Stable identity of this source. Auto-assigned, and settable for tests and tooling.</summary>
        public string SourceGuid
        {
            get => _sourceGuid;
            set => _sourceGuid = value;
        }

        public float FallbackWidthMeters
        {
            get => _fallbackWidthMeters;
            set => _fallbackWidthMeters = Mathf.Max(0.01f, value);
        }

        public float FallbackDepthMeters
        {
            get => _fallbackDepthMeters;
            set => _fallbackDepthMeters = Mathf.Max(0.25f, value);
        }

        /// <summary>Authored courses, for tooling and tests.</summary>
        public IReadOnlyList<AuthoredWaterCourseData> Courses => _courses ??= new List<AuthoredWaterCourseData>();

        /// <summary>Adds a course and returns it, assigning identity if needed.</summary>
        public AuthoredWaterCourseData AddCourse(string name, bool closed)
        {
            EnsureGuid();
            _courses ??= new List<AuthoredWaterCourseData>();
            var course = new AuthoredWaterCourseData { Name = name, Closed = closed };
            _courses.Add(course);
            return course;
        }

        /// <summary>
        ///     Converts every valid authored course into the plain data the hydrology solver consumes.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     Invalid courses are SKIPPED with a warning rather than aborting the whole set, so one malformed course does
        ///     not silently remove every other river in the map. Skipping is still loud: the warning names the course and
        ///     the reason, because an authored river that quietly never appears is the hardest kind of content bug to
        ///     find.
        ///     </para>
        ///     <para>
        ///     Reading never mutates the scene. Reversing a mouth-first course reverses a COPY, so opening and closing the
        ///     provider cannot reorder what the author typed.
        ///     </para>
        /// </remarks>
        public IReadOnlyList<AuthoredWaterCourse> BuildRiverCourses()
        {
            EnsureGuid();
            var courses = Courses;
            if (courses.Count == 0)
                return Array.Empty<AuthoredWaterCourse>();

            var result = new List<AuthoredWaterCourse>(courses.Count);
            var reasons = new List<string>(4);
            for (var i = 0; i < courses.Count; i++)
            {
                var course = courses[i];
                if (course == null)
                    continue;

                reasons.Clear();
                if (!course.Validate(reasons))
                {
                    Debug.LogWarning(
                        $"[WorldRiverCourseSource] Skipping invalid course {i}: {string.Join(" | ", reasons)}", this);
                    continue;
                }

                result.Add(BuildCourse(course, i));
            }

            return result;
        }

        private AuthoredWaterCourse BuildCourse(AuthoredWaterCourseData course, int index)
        {
            var points = course.Points;
            var count = points.Count;
            var positionsXZ = new Vector2[count];
            var surfaces = new float[count];
            var widths = new float[count];
            var depths = new float[count];
            var waterfalls = new bool[count];
            var anyWaterfall = false;

            for (var i = 0; i < count; i++)
            {
                // Mouth-first courses are reversed into the upstream-to-downstream order the router and renderer expect.
                var source = course.PointsAreMouthFirst ? count - 1 - i : i;
                var point = points[source];
                positionsXZ[i] = new Vector2(point.Position.x, point.Position.z);
                surfaces[i] = point.Position.y;
                widths[i] = point.ResolveWidth(_fallbackWidthMeters);
                depths[i] = point.ResolveDepth(_fallbackDepthMeters);
                waterfalls[i] = point.IsWaterfall;
                anyWaterfall |= point.IsWaterfall;
            }

            return new AuthoredWaterCourse
            {
                SourceGuid = _sourceGuid,
                SplineIndex = index,
                Closed = course.Closed,
                PointsXZ = positionsXZ,
                SurfaceWorldYMeters = surfaces,
                WidthMeters = widths,
                DepthMeters = depths,
                // Left EMPTY when nothing is marked, which is the contract's way of saying "this reach declares no
                // waterfall" as distinct from "every point is a waterfall".
                Waterfall = anyWaterfall ? waterfalls : Array.Empty<bool>()
            };
        }

        /// <summary>
        ///     Assigns the identity GUID when missing. Idempotent, so re-saving a scene never re-identifies a source and
        ///     never invalidates the stable ids derived from it.
        /// </summary>
        public void EnsureGuid()
        {
            if (!string.IsNullOrEmpty(_sourceGuid))
                return;
            _sourceGuid = Guid.NewGuid().ToString("N");
        }

        /// <summary>
        ///     Validates every course and logs the result. Called by the editor tooling and available to tests.
        /// </summary>
        public bool ValidateAll(List<string> reasons = null)
        {
            reasons ??= new List<string>();
            var valid = true;
            var courses = Courses;
            for (var i = 0; i < courses.Count; i++)
            {
                if (courses[i] == null)
                {
                    reasons.Add($"Course {i} is null.");
                    valid = false;
                    continue;
                }

                valid &= courses[i].Validate(reasons);
            }

            return valid;
        }

        private void OnValidate()
        {
            // Auto-fill on load/import so a hand-placed source has identity without the author having to press a button -
            // but never overwrite one, because that would re-identify every course downstream of it.
            EnsureGuid();
        }
    }
}
