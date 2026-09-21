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

        [SerializeField]
        [Tooltip(
            "Asset-backed courses, used only when this component holds none of its own. Set this so the authored " +
            "set survives a domain reload - the world scene is regenerated and never saved, so courses stored only " +
            "here are lost on every recompile.")]
        private WorldRiverCourseAsset _persistentAsset;

        /// <summary>
        ///     The asset this source falls back to when it holds no courses of its own, or null.
        /// </summary>
        public WorldRiverCourseAsset PersistentAsset
        {
            get => _persistentAsset;
            set => _persistentAsset = value;
        }

        /// <summary>
        ///     True when this component is reading the ASSET rather than its own list - i.e. the courses came from
        ///     persistent storage and were not authored on this object.
        /// </summary>
        public bool IsReadingFromAsset =>
            (_courses == null || _courses.Count == 0) && _persistentAsset != null && _persistentAsset.HasCourses;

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

        /// <summary>
        ///     Authored courses, for tooling and tests.
        /// </summary>
        /// <remarks>
        ///     THE COMPONENT'S OWN COURSES WIN; the asset is only a fallback, and only when the component holds none.
        ///     A course edited in the scene is therefore never silently replaced by a stale asset, and a test can build
        ///     a source in memory with no asset at all. See <see cref="WorldRiverCourseAsset" /> for why the fallback
        ///     exists: the world scene is never saved, so scene-only courses die on every domain reload.
        /// </remarks>
        public IReadOnlyList<AuthoredWaterCourseData> Courses
        {
            get
            {
                _courses ??= new List<AuthoredWaterCourseData>();
                if (_courses.Count > 0)
                    return _courses;
                if (_persistentAsset != null && _persistentAsset.HasCourses)
                    return _persistentAsset.Courses;
                return _courses;
            }
        }

        /// <summary>
        ///     Copies this component's own courses into its asset, creating nothing - the asset must already be
        ///     assigned. Returns how many were written, or 0 when there is nothing to write or nowhere to write it.
        /// </summary>
        /// <remarks>
        ///     Deliberately not called on read. Persisting is an explicit act so that a build can never overwrite the
        ///     saved set with whatever happened to be in memory.
        /// </remarks>
        public int PersistCoursesToAsset()
        {
            if (_persistentAsset == null || _courses == null || _courses.Count == 0)
                return 0;

            return _persistentAsset.ReplaceAll(_courses);
        }

        /// <summary>Replaces this component's own courses with deep copies of the asset's, and clears the fallback.</summary>
        public int LoadCoursesFromAsset()
        {
            if (_persistentAsset == null || !_persistentAsset.HasCourses)
                return 0;

            _courses = new List<AuthoredWaterCourseData>();
            var from = _persistentAsset.Courses;
            for (var i = 0; i < from.Count; i++)
            {
                var copy = WorldRiverCourseAsset.CopyOf(from[i]);
                if (copy != null)
                    _courses.Add(copy);
            }

            return _courses.Count;
        }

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
        ///     Removes every course this component owns, leaving it to read the ASSET's set instead.
        /// </summary>
        /// <remarks>
        ///     Needed because a source can accumulate courses across a session - each authoring call that adds rather
        ///     than replaces leaves the previous one behind, and persisted together they make a set nobody intended.
        ///     Removing is deliberately not implicit: an authoring tool has to say it means to discard.
        /// </remarks>
        public void ClearCourses() => _courses?.Clear();

        /// <summary>Removes the course at <paramref name="index" />. Returns false when it is out of range.</summary>
        public bool RemoveCourseAt(int index)
        {
            if (_courses == null || index < 0 || index >= _courses.Count)
                return false;

            _courses.RemoveAt(index);
            return true;
        }

        /// <summary>Removes the first course with this name. Returns false when there is none.</summary>
        public bool RemoveCourse(string name)
        {
            if (_courses == null)
                return false;

            for (var i = 0; i < _courses.Count; i++)
            {
                if (string.Equals(_courses[i]?.Name, name, StringComparison.Ordinal))
                    return RemoveCourseAt(i);
            }

            return false;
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
