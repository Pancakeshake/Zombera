using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Binds the LOD0 wheels of a Generated car prefab and spins them. Only LOD0 is searched: each car
    ///     carries one wheel set per LOD, so a <c>GetComponentsInChildren</c> sweep binds 12 transforms for
    ///     4 wheels and spins three of them against hidden meshes.
    /// </summary>
    /// <remarks>
    ///     The wheel's local frame is useless for spinning: LOD0 is scaled 100x and rotated -90 degrees in X.
    ///     Spin is therefore applied about the CAR's world right axis with <c>Rotate(..., Space.World)</c>,
    ///     which is correct regardless of the LOD child's scale or rotation.
    /// </remarks>
    public sealed class TrafficCarVisual : MonoBehaviour
    {
        private static readonly string[] WheelSuffixes =
        {
            "_Wheel_FL", "_Wheel_FR", "_Wheel_RL", "_Wheel_RR", "_Wheel_Front", "_Wheel_Rear"
        };

        private static readonly string[] ShortWheelPrefixes =
        {
            "FL", "FR", "BL", "BR", "RL", "RR"
        };

        private static readonly Vector3[] BoundsCorners = new Vector3[8];

        private readonly List<Transform> _wheels = new(6);

        // Contact layout in the car root's local space: FL, FR, RL, RR. Y is always 0 (the contact plane),
        // so the cached points are only the four XZ positions a height sample is taken at.
        private readonly Vector3[] _contacts = new Vector3[4];
        private float _wheelbaseMeters;
        private float _trackMeters;
        private float _wheelRadius;
        private bool _bound;
        private bool _contactsBound;

        /// <summary>Wheel transforms found under LOD0.</summary>
        public int WheelCount => _wheels.Count;

        /// <summary>Radius measured from the LOD0 wheel renderers, in metres.</summary>
        public float WheelRadiusMeters => _wheelRadius;

        /// <summary>
        ///     The four wheel contacts in the car root's local space (FL, FR, RL, RR), Y = 0. Read-only after
        ///     <see cref="Bind" />; shared with the binding so no per-spawn copy is made.
        /// </summary>
        public Vector3[] Contacts => _contacts;

        /// <summary>Axle separation of <see cref="Contacts" />, in metres.</summary>
        public float WheelbaseMeters => _wheelbaseMeters;

        /// <summary>Left-to-right separation of <see cref="Contacts" />, in metres.</summary>
        public float TrackMeters => _trackMeters;

        /// <summary>Finds the LOD0 wheel transforms and the contact layout once. Safe to call repeatedly.</summary>
        public void Bind()
        {
            if (_bound) return;
            _bound = true;

            var lod0 = FindLod0();
            if (lod0 != null)
            {
                for (var i = 0; i < lod0.childCount; i++)
                {
                    var child = lod0.GetChild(i);
                    if (!HasWheelSuffix(child.name)) continue;
                    _wheels.Add(child);
                    if (_wheelRadius <= 0f) _wheelRadius = MeasureRadius(child);
                }
            }

            BindContacts();
        }

        /// <summary>Spins every bound wheel by the distance travelled this tick.</summary>
        public void ApplySpin(float speedMetersPerSecond, float deltaTime)
        {
            if (_wheels.Count == 0 || _wheelRadius <= 0.01f) return;
            if (deltaTime <= 0f || Mathf.Abs(speedMetersPerSecond) < 0.001f) return;

            var revolutions = speedMetersPerSecond * deltaTime / (2f * Mathf.PI * _wheelRadius);
            var degrees = revolutions * 360f;
            var axis = transform.right;
            for (var i = 0; i < _wheels.Count; i++)
                _wheels[i].Rotate(axis, degrees, Space.World);
        }

        private Transform FindLod0()
        {
            for (var i = 0; i < transform.childCount; i++)
            {
                var child = transform.GetChild(i);
                if (child.name == "LOD0" || child.name.StartsWith("LOD0", System.StringComparison.Ordinal))
                    return child;
            }

            var group = GetComponent<LODGroup>();
            if (group == null) return null;

            var lods = group.GetLODs();
            if (lods == null || lods.Length == 0 || lods[0].renderers == null || lods[0].renderers.Length == 0)
                return null;

            var body = lods[0].renderers[0];
            return body != null ? body.transform.parent : null;
        }

        private static bool HasWheelSuffix(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            for (var i = 0; i < WheelSuffixes.Length; i++)
            {
                if (name.EndsWith(WheelSuffixes[i], System.StringComparison.Ordinal)) return true;
            }

            // Support Stylized Vehicles Pack & Military Pack wheel names: FL, FR, BL, BR, FL1..FL4, etc.
            for (var i = 0; i < ShortWheelPrefixes.Length; i++)
            {
                var pre = ShortWheelPrefixes[i];
                if (name.Equals(pre, System.StringComparison.Ordinal)) return true;
                if (name.Length == pre.Length + 1 && name.StartsWith(pre, System.StringComparison.Ordinal) &&
                    char.IsDigit(name[pre.Length])) return true;
            }

            return false;
        }

        private static float MeasureRadius(Transform wheel)
        {
            var renderer = wheel.GetComponent<Renderer>();
            if (renderer == null) return 0f;

            var extents = renderer.bounds.extents;
            var radius = Mathf.Max(extents.x, Mathf.Max(extents.y, extents.z));
            return Mathf.Max(0.05f, radius);
        }

        /// <summary>
        ///     Caches the four contacts once per pooled instance: the lowest points of the four LOD0 wheels
        ///     when all four are present, else a footprint from the prefab's renderer bounds
        ///     (±half-width × 0.85, ±half-length × 0.8). The result is in the car root's local space, so it
        ///     stays valid as the instance is re-used and re-posed.
        /// </summary>
        private void BindContacts()
        {
            if (_contactsBound) return;
            _contactsBound = true;

            if (_wheels.Count == 4 && TryBindWheelContacts()) return;
            BindBoundsContacts();
        }

        private bool TryBindWheelContacts()
        {
            var minX = float.PositiveInfinity;
            var maxX = float.NegativeInfinity;
            var minZ = float.PositiveInfinity;
            var maxZ = float.NegativeInfinity;
            for (var i = 0; i < 4; i++)
            {
                if (!TryWheelBottomLocal(_wheels[i], out var point)) return false;
                _contacts[i] = point;
                minX = Mathf.Min(minX, point.x);
                maxX = Mathf.Max(maxX, point.x);
                minZ = Mathf.Min(minZ, point.z);
                maxZ = Mathf.Max(maxZ, point.z);
            }

            var centreX = 0.5f * (minX + maxX);
            var centreZ = 0.5f * (minZ + maxZ);
            var ordered = new Vector3[4];
            var filled = new bool[4];
            for (var i = 0; i < 4; i++)
            {
                var isFront = _contacts[i].z >= centreZ;
                var isRight = _contacts[i].x >= centreX;
                var slot = (isFront ? 0 : 2) + (isRight ? 1 : 0);
                if (filled[slot]) return false;
                filled[slot] = true;
                ordered[slot] = _contacts[i];
            }

            var wheelbase = Mathf.Abs(0.5f * (ordered[0].z + ordered[1].z) -
                                      0.5f * (ordered[2].z + ordered[3].z));
            var track = Mathf.Abs(0.5f * (ordered[0].x + ordered[2].x) -
                                  0.5f * (ordered[1].x + ordered[3].x));
            if (wheelbase < 0.5f || track < 0.5f) return false;

            for (var i = 0; i < 4; i++) _contacts[i] = ordered[i];
            _wheelbaseMeters = wheelbase;
            _trackMeters = track;
            return true;
        }

        private bool TryWheelBottomLocal(Transform wheel, out Vector3 local)
        {
            local = default;
            var renderer = wheel != null ? wheel.GetComponent<Renderer>() : null;
            if (renderer == null) return false;

            var bounds = renderer.bounds;
            local = transform.InverseTransformPoint(new Vector3(bounds.center.x, bounds.min.y, bounds.center.z));
            local.y = 0f;
            return true;
        }

        private void BindBoundsContacts()
        {
            if (!TryMeasureLocalBounds(out var min, out var max))
            {
                min = new Vector3(-0.9f, 0f, -2.2f);
                max = new Vector3(0.9f, 0f, 2.2f);
            }

            var centreX = 0.5f * (min.x + max.x);
            var centreZ = 0.5f * (min.z + max.z);
            var halfWidth = Mathf.Max(0.4f, 0.5f * (max.x - min.x) * 0.85f);
            var halfLength = Mathf.Max(0.8f, 0.5f * (max.z - min.z) * 0.8f);
            _contacts[0] = new Vector3(centreX - halfWidth, 0f, centreZ + halfLength);
            _contacts[1] = new Vector3(centreX + halfWidth, 0f, centreZ + halfLength);
            _contacts[2] = new Vector3(centreX - halfWidth, 0f, centreZ - halfLength);
            _contacts[3] = new Vector3(centreX + halfWidth, 0f, centreZ - halfLength);
            _wheelbaseMeters = 2f * halfLength;
            _trackMeters = 2f * halfWidth;
        }

        private bool TryMeasureLocalBounds(out Vector3 min, out Vector3 max)
        {
            min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            var renderers = GetComponentsInChildren<Renderer>(true);
            var has = false;
            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                var localBounds = renderer.localBounds;
                if (localBounds.size.sqrMagnitude < 0.00000001f) continue;

                var matrix = transform.worldToLocalMatrix * renderer.localToWorldMatrix;
                var centre = localBounds.center;
                var extents = localBounds.extents;
                BoundsCorners[0] = centre + new Vector3(-extents.x, -extents.y, -extents.z);
                BoundsCorners[1] = centre + new Vector3(-extents.x, -extents.y, extents.z);
                BoundsCorners[2] = centre + new Vector3(-extents.x, extents.y, -extents.z);
                BoundsCorners[3] = centre + new Vector3(-extents.x, extents.y, extents.z);
                BoundsCorners[4] = centre + new Vector3(extents.x, -extents.y, -extents.z);
                BoundsCorners[5] = centre + new Vector3(extents.x, -extents.y, extents.z);
                BoundsCorners[6] = centre + new Vector3(extents.x, extents.y, -extents.z);
                BoundsCorners[7] = centre + new Vector3(extents.x, extents.y, extents.z);
                for (var corner = 0; corner < 8; corner++)
                {
                    var point = matrix.MultiplyPoint3x4(BoundsCorners[corner]);
                    min = Vector3.Min(min, point);
                    max = Vector3.Max(max, point);
                }

                has = true;
            }

            return has;
        }
    }
}
