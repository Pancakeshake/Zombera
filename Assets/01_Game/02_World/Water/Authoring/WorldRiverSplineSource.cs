using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Splines;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Authors inland water courses by DRAWING them as Unity splines, and serves them to the WorldBuilder as
    /// <see cref="IWorldWaterSourceProvider" />.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     An OPEN spline is a river reach and a CLOSED spline is a lake, which is the same reading
    ///     <see cref="WorldRiverCourseSource" /> gives its courses - so the two authoring surfaces are
    ///     interchangeable and the pipeline cannot tell them apart. This component is the spline-facing half of
    ///     that pair: it reads the splines and hands over plain data, and nothing downstream of
    ///     <see cref="AuthoredWaterCourse" /> learns that a spline package exists.
    ///     </para>
    ///     <para>
    ///     NODE IDENTITY is <see cref="SourceGuid" /> plus the spline's INDEX in the container, exactly as the
    ///     point-list source uses its GUID plus the course index. That pair names the generated water root and
    ///     feeds the reconciliation fingerprint, so it must survive a domain reload - which is why it is a
    ///     serialized GUID rather than an object reference. It also means REORDERING splines in the container
    ///     re-identifies them, and the water is rebuilt rather than moved.
    ///     </para>
    ///     <para>
    ///     NOT AUTO-PROVISIONED, deliberately. The point-list source is attached automatically because an
    ///     unauthored map still wants somewhere to put courses; this one is only useful when an author has actually
    ///     drawn something, so it is added by hand. When it is present on the host,
    ///     <c>WorldWaterStackRegistration</c> prefers it.
    ///     </para>
    /// </remarks>
    [AddComponentMenu("Zombera/World/Ocean/World River Spline Source")]
    [DisallowMultipleComponent]
    public sealed class WorldRiverSplineSource : MonoBehaviour, IWorldWaterSourceProvider
    {
        [SerializeField]
        [Tooltip("Stable identity of this source object. Assigned automatically; do not clear it once courses exist.")]
        private string _sourceGuid;

        [SerializeField]
        [Tooltip("The splines that author the water. An open spline is a river reach; a closed one is a lake.")]
        private SplineContainer _splines;

        [SerializeField, Min(0.01f)]
        [Tooltip("Wet width in metres for every river control. A spline carries no width channel.")]
        private float _fallbackWidthMeters = 40f;

        [SerializeField, Min(0.25f)]
        [Tooltip("Carve depth in metres for every control. A spline carries no depth channel.")]
        private float _fallbackDepthMeters = 4f;

        [SerializeField, Min(1f)]
        [Tooltip(
            "Longest gap allowed between resampled controls, in metres. The spline is resampled so no two " +
            "consecutive controls are further apart than this, because a course of widely spaced knots reads as a " +
            "straight line to every consumer downstream.")]
        private float _maxControlSpacingMeters = 60f;

        [SerializeField]
        [Tooltip(
            "True when the splines are drawn MOUTH FIRST (downstream to upstream). Courses are traced and rendered " +
            "upstream to downstream, so this reverses them; getting it wrong puts the mouth at the source.")]
        private bool _pointsAreMouthFirst;

        /// <summary>Stable identity of this source. Auto-assigned, and settable for tests and tooling.</summary>
        public string SourceGuid
        {
            get => _sourceGuid;
            set => _sourceGuid = value;
        }

        /// <summary>The splines that author the water.</summary>
        public SplineContainer Splines
        {
            get => _splines;
            set => _splines = value;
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

        public float MaxControlSpacingMeters
        {
            get => _maxControlSpacingMeters;
            set => _maxControlSpacingMeters = Mathf.Max(1f, value);
        }

        public bool PointsAreMouthFirst
        {
            get => _pointsAreMouthFirst;
            set => _pointsAreMouthFirst = value;
        }

        /// <summary>
        ///     Converts every usable spline in the bound container into the plain data the hydrology solver
        ///     consumes.
        /// </summary>
        /// <remarks>
        ///     One unusable spline is SKIPPED with a warning rather than aborting the set, so a single malformed
        ///     course cannot silently remove every other river in the map. Skipping is still loud, because an
        ///     authored river that quietly never appears is the hardest kind of content bug to find.
        ///     <para>
        ///     Reading never mutates the container.
        ///     </para>
        /// </remarks>
        public IReadOnlyList<AuthoredWaterCourse> BuildRiverCourses()
        {
            EnsureGuid();
            if (_splines == null)
            {
                // NOT the same statement as "this source authors no rivers": the component exists to read splines,
                // so a missing container is a misconfiguration and is reported as one.
                Debug.LogWarning(
                    "[WorldRiverSplineSource] No SplineContainer is bound, so no course can be read.", this);
                return Array.Empty<AuthoredWaterCourse>();
            }

            var splines = _splines.Splines;
            if (splines == null || splines.Count == 0)
                return Array.Empty<AuthoredWaterCourse>();

            var result = new List<AuthoredWaterCourse>(splines.Count);
            for (var i = 0; i < splines.Count; i++)
                AppendCourse(i, splines, result);
            return result;
        }

        private void AppendCourse(
            int index,
            IReadOnlyList<Spline> splines,
            List<AuthoredWaterCourse> result)
        {
            var spline = splines[index];
            if (spline == null)
                return;

            var closed = spline.Closed;
            var minimum = closed
                ? WorldRiverCourseSampler.MinClosedPoints
                : WorldRiverCourseSampler.MinOpenPoints;
            if (spline.Count < minimum)
            {
                Debug.LogWarning(
                    $"[WorldRiverSplineSource] Spline {index} has {spline.Count} knot(s); a " +
                    $"{(closed ? "closed" : "open")} course needs at least {minimum}. Skipped.", this);
                return;
            }

            var samples = SampleSpline(index, closed);
            if (WorldRiverCourseSampler.TryBuildCourse(
                    samples, closed, _sourceGuid, index,
                    _fallbackWidthMeters, _fallbackDepthMeters, _pointsAreMouthFirst,
                    out var course, out var error))
            {
                result.Add(course);
                return;
            }

            Debug.LogWarning($"[WorldRiverSplineSource] Spline {index} skipped: {error}", this);
        }

        /// <summary>
        ///     Resamples one spline into world-space positions no further apart than the configured spacing.
        /// </summary>
        /// <remarks>
        ///     <c>EvaluatePosition</c> answers in the container's own space, so the result is transformed - the
        ///     course the hydrology pipeline reasons about is in WORLD XZ, and a container that has been moved or
        ///     scaled would otherwise author water somewhere else entirely.
        /// </remarks>
        private Vector3[] SampleSpline(int index, bool closed)
        {
            var segments = WorldRiverCourseSampler.ResolveSegments(
                _splines.CalculateLength(index), _maxControlSpacingMeters);
            var count = WorldRiverCourseSampler.ResolvePointCount(segments, closed);
            var samples = new Vector3[count];
            for (var i = 0; i < count; i++)
            {
                var local = _splines.EvaluatePosition(index, WorldRiverCourseSampler.ResolveT(i, segments));
                samples[i] = _splines.transform.TransformPoint((Vector3)local);
            }

            return samples;
        }

        /// <summary>
        ///     Assigns the identity GUID when missing. Idempotent, so re-saving a scene never re-identifies a source
        ///     and never invalidates the stable ids derived from it.
        /// </summary>
        public void EnsureGuid()
        {
            if (!string.IsNullOrEmpty(_sourceGuid))
                return;
            _sourceGuid = Guid.NewGuid().ToString("N");
        }

        private void OnValidate()
        {
            // Auto-fill on load/import so a hand-placed source has identity without the author pressing a button -
            // but never overwrite one, because that would re-identify every course downstream of it.
            EnsureGuid();
        }
    }
}
