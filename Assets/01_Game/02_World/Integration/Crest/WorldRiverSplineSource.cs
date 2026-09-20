using System.Collections.Generic;
using Crest;
using Crest.Spline;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Crest
{
    /// <summary>
    /// Publishes this object's authored Crest river splines as the WorldBuilder's water source.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE AUTHORING HALF of inland water. One child with a Crest <c>Spline</c> is one river; its
    ///     <c>SplinePoint</c> children, in sibling order, are the reach's controls. A point's transform is read as
    ///     <b>the water level the designer wants</b>, not as ground height - the carve digs to meet it - and its
    ///     width comes from Crest's own <c>RadiusMultiplier</c>, so the rendered ribbon and the carved channel
    ///     keep describing the same river.
    ///     </para>
    ///     <para>
    ///     WHY IT LIVES IN THIS ASSEMBLY. The City assembly cannot reference Crest (Crest references City), so
    ///     the interface is declared on the City side in plain data and this component is the only thing that
    ///     knows about <c>Crest.Spline</c>. Nothing downstream learns where a course came from.
    ///     </para>
    ///     <para>
    ///     The GUID is serialized and auto-filled on first validate. Generated roots are named from it and the
    ///     reconcile fingerprint is keyed on it, so a GUID that changed would make the reconciler delete and
    ///     rebuild every river this source owns.
    ///     </para>
    /// </remarks>
    [AddComponentMenu("Zombera/World/World River Spline Source")]
    [DisallowMultipleComponent]
    public sealed class WorldRiverSplineSource : MonoBehaviour, IWorldWaterSourceProvider
    {
        [Tooltip(
            "Serialized identity of this source. Generated root names and the reconcile fingerprint come from " +
            "it, so changing it renames the water. Filled automatically when empty.")]
        [SerializeField] private string _sourceGuid;

        [Tooltip("Optional container holding one Crest Spline per river. Defaults to this object.")]
        [SerializeField] private Transform _splinesRoot;

        [Tooltip("Width for a spline point that has no SplinePointData radius multiplier.")]
        [SerializeField] private float _fallbackWidthMeters = 40f;

        [Tooltip("Carve depth for a spline point that has no World River Point Metadata.")]
        [SerializeField] private float _fallbackDepthMeters = 4f;

        [Tooltip("Tick when this spline's point order runs downstream FIRST (mouth towards source).")]
        [SerializeField] private bool _pointsAreMouthFirst;

        /// <summary>
        ///     Serialized identity of this source. Settable so tooling and tests can pin it; empty is rejected by
        ///     the converter rather than hashed, because a hash of nothing is not an identity.
        /// </summary>
        public string SourceGuid
        {
            get => _sourceGuid;
            set => _sourceGuid = value;
        }

        /// <summary>Width used for a spline point that authors no radius multiplier.</summary>
        public float FallbackWidthMeters
        {
            get => _fallbackWidthMeters;
            set => _fallbackWidthMeters = value;
        }

        /// <summary>Carve depth used for a spline point that carries no metadata.</summary>
        public float FallbackDepthMeters
        {
            get => _fallbackDepthMeters;
            set => _fallbackDepthMeters = value;
        }

        /// <summary>True when the authored point order runs downstream first.</summary>
        public bool PointsAreMouthFirst
        {
            get => _pointsAreMouthFirst;
            set => _pointsAreMouthFirst = value;
        }

        /// <summary>Fills the GUID on first inspect, so a designer never has to invent one.</summary>
        private void OnValidate()
        {
            if (string.IsNullOrEmpty(_sourceGuid))
                _sourceGuid = System.Guid.NewGuid().ToString("N");
        }

        /// <summary>
        ///     One course per child that carries a Crest <c>Spline</c>, in child order with a child-less point
        ///     list skipped. Reading a designer's scene never mutates it.
        /// </summary>
        public IReadOnlyList<AuthoredWaterCourse> BuildRiverCourses()
        {
            var root = _splinesRoot != null ? _splinesRoot : transform;
            var courses = new List<AuthoredWaterCourse>();
            if (root == null)
                return courses;

            var splineIndex = 0;
            for (var i = 0; i < root.childCount; i++)
            {
                var child = root.GetChild(i);
                if (child.GetComponent<Spline>() == null)
                    continue;

                var course = ReadCourse(child, splineIndex);
                // The index advances even for a skipped spline: renumbering the ones that survive would rename
                // roots every time a designer parked a two-point spline in the container.
                splineIndex++;
                if (course != null)
                    courses.Add(course);
            }

            return courses;
        }

        private AuthoredWaterCourse ReadCourse(Transform splineRoot, int splineIndex)
        {
            var spline = splineRoot.GetComponent<Spline>();
            var points = CollectPoints(splineRoot);
            if (spline == null || points.Count < 2)
                return null;

            var count = points.Count;
            var positions = new Vector2[count];
            var levels = new float[count];
            var widths = new float[count];
            var depths = new float[count];
            var waterfalls = new bool[count];
            var anyWaterfall = false;

            for (var i = 0; i < count; i++)
            {
                var source = _pointsAreMouthFirst ? count - 1 - i : i;
                var point = points[source];
                var position = point.transform.position;

                positions[i] = new Vector2(position.x, position.z);
                // TRANSFORM Y IS THE AUTHORED WATER LEVEL. The designer places the spline at the surface they
                // want - the carve is what digs the channel underneath it.
                levels[i] = position.y;

                var data = point.GetComponent<SplinePointData>();
                widths[i] = data != null
                    ? Mathf.Max(0.01f, spline.Radius * data.RadiusMultiplier)
                    : Mathf.Max(0.01f, _fallbackWidthMeters);

                var metadata = point.GetComponent<WorldRiverPointMetadata>();
                depths[i] = metadata != null ? metadata.CarveDepthMeters : _fallbackDepthMeters;
                waterfalls[i] = metadata != null && metadata.IsWaterfall;
                anyWaterfall |= waterfalls[i];
            }

            return new AuthoredWaterCourse
            {
                SourceGuid = _sourceGuid,
                SplineIndex = splineIndex,
                Closed = spline._closed,
                PointsXZ = positions,
                SurfaceWorldYMeters = levels,
                WidthMeters = widths,
                DepthMeters = depths,
                // Kept empty when nothing is marked, so "declares no waterfalls" stays distinguishable.
                Waterfall = anyWaterfall ? waterfalls : System.Array.Empty<bool>()
            };
        }

        /// <summary>Spline point children in sibling order, which IS spline order.</summary>
        private static List<SplinePoint> CollectPoints(Transform splineRoot)
        {
            var points = new List<SplinePoint>(splineRoot.childCount);
            for (var i = 0; i < splineRoot.childCount; i++)
            {
                var point = splineRoot.GetChild(i).GetComponent<SplinePoint>();
                if (point != null)
                    points.Add(point);
            }

            return points;
        }
    }
}
