using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Zombera.World.City
{
    /// <summary>
    ///     Scene marker for one city block / named district in the prefab creation hub.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CityNamedAreaMarker : MonoBehaviour
    {
        [SerializeField] private int areaId;
        [SerializeField] private string displayName = "Residential";
        [SerializeField] private string clusterName = string.Empty;
        [SerializeField] private int gridX;
        [SerializeField] private int gridZ;
        [SerializeField] private CityDistrictType districtType = CityDistrictType.Residential;
        [SerializeField] private Rect boundsXZ;
        [SerializeField] private float areaSquareMeters;
        [SerializeField] private Vector2 cityCenterXZ;
        [SerializeField] private CityBlockCornerMask roundedCorners = CityBlockCornerMask.None;
        [SerializeField] private float arterialCornerRadiusMeters;
        [SerializeField] private Vector2[] outlineXZ = System.Array.Empty<Vector2>();
        [SerializeField, HideInInspector] private Vector2[] _openFrontage;
        [SerializeField, HideInInspector] private float _lotSizeScale;
        [SerializeField, HideInInspector] private bool _isResidentialFrontage;
        [SerializeField] private Vector2 gizmoPivotWorldXZ;
        [SerializeField] private bool hasGizmoPivot;

        private readonly List<Vector2> _hubShiftedOutlineScratch = new(16);

        public int AreaId => areaId;
        public string DisplayName => displayName;
        public string ClusterName => clusterName;
        public int GridX => gridX;
        public int GridZ => gridZ;
        public CityDistrictType DistrictType => districtType;
        public Rect BoundsXZ => boundsXZ;
        public float AreaSquareMeters => areaSquareMeters;
        public Vector2 CityCenterXZ => cityCenterXZ;
        public CityBlockCornerMask RoundedCorners => roundedCorners;
        public float ArterialCornerRadiusMeters => arterialCornerRadiusMeters;
        public Vector2[] OutlineXZ => outlineXZ;
        internal bool NeedsPolygonLotLayout => HasOpenFrontage ||
            (roundedCorners == CityBlockCornerMask.None &&
            outlineXZ != null && outlineXZ.Length >= 3 &&
            !CityNamedAreaPolygonUtility.IsRectPolygon(outlineXZ, boundsXZ));
        internal IReadOnlyList<Vector2> OpenFrontage => _openFrontage;
        internal float LotSizeScale => _lotSizeScale;
        internal bool IsResidentialFrontage => _isResidentialFrontage;
        private bool HasOpenFrontage => _openFrontage != null && _openFrontage.Length > 0;

        /// <summary>
        ///     A marker carrying the area's lot-plan inputs without a scene object, for callers that only
        ///     subdivide lots (the offline review has no GameObjects).
        /// </summary>
        public static CityNamedAreaMarker CreateDetached(CityNamedArea area) =>
            CreateDetached(area, area.districtType);

        /// <summary>Same, with a fallback district so the commercial plan is not tried a second time.</summary>
        internal static CityNamedAreaMarker CreateDetached(CityNamedArea area, CityDistrictType districtType)
        {
            var marker = (CityNamedAreaMarker)System.Runtime.CompilerServices.RuntimeHelpers
                .GetUninitializedObject(typeof(CityNamedAreaMarker));
            marker.areaId = area.id;
            marker.displayName = area.displayName;
            marker.clusterName = area.clusterName;
            marker.gridX = area.gridX;
            marker.gridZ = area.gridZ;
            marker.districtType = districtType;
            marker.boundsXZ = area.boundsXZ;
            marker.areaSquareMeters = area.areaSquareMeters;
            marker.cityCenterXZ = area.cityCenterXZ;
            marker.roundedCorners = area.roundedCorners;
            marker.arterialCornerRadiusMeters = area.arterialCornerRadiusMeters;
            marker.outlineXZ = area.outlineXZ ?? System.Array.Empty<Vector2>();
            marker._openFrontage = area.OpenFrontage;
            marker._lotSizeScale = area.LotSizeScale;
            marker._isResidentialFrontage = area.IsResidentialFrontage;
            return marker;
        }

        public void Apply(CityNamedArea area)
        {
            if (area == null) return;

            areaId = area.id;
            displayName = area.displayName;
            clusterName = area.clusterName;
            gridX = area.gridX;
            gridZ = area.gridZ;
            districtType = area.districtType;
            boundsXZ = area.boundsXZ;
            areaSquareMeters = area.areaSquareMeters;
            cityCenterXZ = area.cityCenterXZ;
            roundedCorners = area.roundedCorners;
            arterialCornerRadiusMeters = area.arterialCornerRadiusMeters;
            outlineXZ = area.outlineXZ ?? System.Array.Empty<Vector2>();
            _openFrontage = area.OpenFrontage;
            _lotSizeScale = area.LotSizeScale;
            _isResidentialFrontage = area.IsResidentialFrontage;
            name = "Area_" + displayName + "_" + areaId;
            RefreshGizmoPivot();
        }

        /// <summary>The block this marker records, for the scene-free lot pass.</summary>
        public CityNamedArea ToArea() => new()
        {
            id = areaId,
            displayName = displayName,
            clusterName = clusterName,
            gridX = gridX,
            gridZ = gridZ,
            districtType = districtType,
            boundsXZ = boundsXZ,
            centerXZ = boundsXZ.center,
            areaSquareMeters = areaSquareMeters,
            roundedCorners = roundedCorners,
            arterialCornerRadiusMeters = arterialCornerRadiusMeters,
            cityCenterXZ = cityCenterXZ,
            outlineXZ = outlineXZ ?? System.Array.Empty<Vector2>(),
            OpenFrontage = _openFrontage,
            LotSizeScale = _lotSizeScale,
            IsResidentialFrontage = _isResidentialFrontage
        };

        /// <summary>
        ///     Call after <see cref="Apply"/> once the transform world position is final.
        /// </summary>
        public void RefreshGizmoPivot()
        {
            gizmoPivotWorldXZ = new Vector2(transform.position.x, transform.position.z);
            hasGizmoPivot = true;
        }

        /// <summary>
        ///     World-space delta from serialized outline/bounds coords to the marker's current transform.
        /// </summary>
        public Vector2 GetHubShiftXZ()
        {
            if (!hasGizmoPivot)
                RefreshGizmoPivot();

            var pos = transform.position;
            return new Vector2(pos.x - gizmoPivotWorldXZ.x, pos.z - gizmoPivotWorldXZ.y);
        }

        public IReadOnlyList<Vector2> GetHubShiftedOutlineXZ()
        {
            var shift = GetHubShiftXZ();
            _hubShiftedOutlineScratch.Clear();

            if (outlineXZ != null && outlineXZ.Length >= 3)
            {
                for (var i = 0; i < outlineXZ.Length; i++)
                    _hubShiftedOutlineScratch.Add(outlineXZ[i] + shift);
                return _hubShiftedOutlineScratch;
            }

            var rect = boundsXZ;
            _hubShiftedOutlineScratch.Add(new Vector2(rect.xMin + shift.x, rect.yMin + shift.y));
            _hubShiftedOutlineScratch.Add(new Vector2(rect.xMax + shift.x, rect.yMin + shift.y));
            _hubShiftedOutlineScratch.Add(new Vector2(rect.xMax + shift.x, rect.yMax + shift.y));
            _hubShiftedOutlineScratch.Add(new Vector2(rect.xMin + shift.x, rect.yMax + shift.y));
            return _hubShiftedOutlineScratch;
        }

        public Rect GetHubShiftedBoundsXZ()
        {
            var shift = GetHubShiftXZ();
            return new Rect(boundsXZ.x + shift.x, boundsXZ.y + shift.y, boundsXZ.width, boundsXZ.height);
        }

        public static RoadCityZone ToRoadCityZone(CityDistrictType district)
        {
            return district switch
            {
                CityDistrictType.Residential => RoadCityZone.Residential,
                CityDistrictType.Commercial => RoadCityZone.Commercial,
                CityDistrictType.Industrial => RoadCityZone.Industrial,
                CityDistrictType.Hospital => RoadCityZone.Service,
                CityDistrictType.Military => RoadCityZone.Service,
                CityDistrictType.CityCore => RoadCityZone.CityCore,
                CityDistrictType.Park => RoadCityZone.Mixed,
                _ => RoadCityZone.Mixed
            };
        }

        /// <summary>Whether the area FILL is drawn. The OUTLINE is always drawn.</summary>
        /// <remarks>
        ///     This replaces the per-area DistrictFill MESH. Each of those cost a renderer, a unique mesh and a
        ///     unique Material created with <c>new Material(...)</c> per area — 473 materials, which was 68% of
        ///     the scene's 696 distinct materials, for 0.2% of its renderers. The marker already carries the
        ///     outline data (<see cref="outlineXZ" /> / <see cref="boundsXZ" />) and already knew how to draw
        ///     it; that is precisely why the mesh had to SUPPRESS the gizmo. With the mesh gone the gizmo can
        ///     simply draw. The old show/hide setting keeps its user-facing meaning by driving this flag.
        /// </remarks>
        public static bool ShowAreaFillGizmo = true;

        private void OnDrawGizmos() => DrawAreaGizmo(0.22f);

        private void OnDrawGizmosSelected() => DrawAreaGizmo(0.38f);

        private void DrawAreaGizmo(float alpha)
        {
            if (boundsXZ.width <= 0f || boundsXZ.height <= 0f) return;

            var color = DistrictColor(districtType);
            var y = transform.position.y + 0.05f;
            var hubShift = GetHubShiftXZ();

            if (ShowAreaFillGizmo)
            {
                var fillColor = color;
                fillColor.a = alpha;
                DrawAreaFill(fillColor, hubShift, y);
            }

            Gizmos.color = new Color(color.r, color.g, color.b, Mathf.Min(1f, alpha + 0.35f));
            DrawOutline(y, hubShift);
        }

        private void DrawAreaFill(Color color, Vector2 hubShift, float y)
        {
#if UNITY_EDITOR
            if (outlineXZ != null && outlineXZ.Length >= 3)
            {
                var fill = new Vector3[outlineXZ.Length];
                for (var i = 0; i < outlineXZ.Length; i++)
                    fill[i] = ToShiftedWorld(outlineXZ[i], hubShift, y);

                Handles.color = color;
                Handles.DrawAAConvexPolygon(fill);
                return;
            }
#endif
            DrawBoundsCubeFill(color, boundsXZ, hubShift, y);
        }

        private static void DrawBoundsCubeFill(Color color, Rect bounds, Vector2 hubShift, float y)
        {
            Gizmos.color = color;
            var center = ToShiftedWorld(bounds.center, hubShift, y);
            var size = new Vector3(bounds.width, 0.08f, bounds.height);
            Gizmos.DrawCube(center, size);
        }

        private static Vector3 ToShiftedWorld(Vector2 worldXZ, Vector2 hubShift, float y)
        {
            return new Vector3(worldXZ.x + hubShift.x, y, worldXZ.y + hubShift.y);
        }

        private void DrawOutline(float y, Vector2 hubShift)
        {
            if (outlineXZ != null && outlineXZ.Length >= 2)
            {
                for (var i = 0; i < outlineXZ.Length; i++)
                {
                    var a = ToShiftedWorld(outlineXZ[i], hubShift, y);
                    var b = ToShiftedWorld(outlineXZ[(i + 1) % outlineXZ.Length], hubShift, y);
                    Gizmos.DrawLine(a, b);
                }

                return;
            }

            DrawRectOutline(y, boundsXZ, hubShift);
        }

        private static void DrawRectOutline(float y, Rect rect, Vector2 hubShift)
        {
            var y0 = rect.yMin + hubShift.y;
            var y1 = rect.yMax + hubShift.y;
            var x0 = rect.xMin + hubShift.x;
            var x1 = rect.xMax + hubShift.x;
            var a = new Vector3(x0, y, y0);
            var b = new Vector3(x1, y, y0);
            var c = new Vector3(x1, y, y1);
            var d = new Vector3(x0, y, y1);
            Gizmos.DrawLine(a, b);
            Gizmos.DrawLine(b, c);
            Gizmos.DrawLine(c, d);
            Gizmos.DrawLine(d, a);
        }

        public static Color DistrictColor(CityDistrictType district)
        {
            return district switch
            {
                CityDistrictType.Residential => new Color(0.35f, 0.72f, 1f),
                CityDistrictType.Commercial => new Color(1f, 0.82f, 0.2f),
                CityDistrictType.Industrial => new Color(0.75f, 0.75f, 0.78f),
                CityDistrictType.Hospital => new Color(1f, 0.35f, 0.45f),
                CityDistrictType.Military => new Color(0.45f, 0.85f, 0.45f),
                CityDistrictType.CityCore => new Color(1f, 0.55f, 0.15f),
                CityDistrictType.Park => new Color(0.3f, 0.9f, 0.45f),
                _ => new Color(0.8f, 0.8f, 0.85f)
            };
        }
    }
}
