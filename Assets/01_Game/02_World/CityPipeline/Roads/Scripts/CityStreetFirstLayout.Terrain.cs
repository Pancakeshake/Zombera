using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    // WB-FIX 17: the curved-grid warp. An offset that depends only on the column along the contour
    // moves every shared vertex by the same amount, so rows bend while blocks stay joined.
    public static partial class CityStreetFirstLayout
    {
        private static void CurveLayout(Result result, Vector2 center, Vector2 u, Vector2 v, float spacing,
            Surface surface)
        {
            for (var r = 0; r < result.Roads.Count; r++)
            {
                var road = result.Roads[r];
                if (road.id >= 660000)
                    continue;
                if (road.isShoreAccess || road.roadClass == RoadClass.Highway ||
                    road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;
                for (var i = 0; i < road.pointsXZ.Count; i++)
                    road.pointsXZ[i] = Bend(road.pointsXZ[i], center, u, v, spacing, surface);
            }

            for (var b = 0; b < result.Blocks.Count; b++)
            {
                var block = result.Blocks[b];
                // A ring block's side is the chord of a curved loop; bending it would pull the
                // street off the lots it fronts.
                if (block.lotScaleExplicit)
                    continue;
                var outline = block.outlineXZ;
                if (outline == null || outline.Length < 4)
                    continue;
                var bent = new Vector2[outline.Length];
                for (var i = 0; i < outline.Length; i++)
                    bent[i] = Bend(outline[i], center, u, v, spacing, surface);
                block.outlineXZ = bent;
                block.boundsXZ = BoundsOf(bent);
                block.centerXZ = block.boundsXZ.center;
                block.areaSquareMeters = block.boundsXZ.width * block.boundsXZ.height;
                block.OpenFrontage = OpenFrontage(bent);
                var edges = new List<(Vector2 Start, Vector2 End)>(bent.Length);
                for (var i = 0; i < bent.Length; i++)
                    edges.Add((bent[i], bent[(i + 1) % bent.Length]));
                block.ExteriorStreetEdges = edges;
            }
        }

        /// <summary>Terrain orientation and the contour curve of the grid (WB-FIX 17).</summary>
        private sealed partial class Surface
        {
            public float ShearCosine { get; private set; } = 1f;
            public bool TerrainOriented { get; private set; }
            public void KeepShoreAngle()
            {
                Angle = _shoreAngle;
                TerrainOriented = false;
                ShearCosine = 1f;
            }
            public bool HasCurve => _curve.Length > 0 && TerrainOriented;
            /// <summary>
            ///     A sea, lake or broad river beside the town: its shore street owns that edge, so the
            ///     suburb loops stay inland rather than cutting across the shore band.
            /// </summary>
            public bool IsCoastal => LakeOrOceanNearRegion();
            /// <summary>A shore street was planned for this town: it owns the water edge.</summary>
            public bool ShoreStreet { get; set; }

            /// <summary>The cross axis: perpendicular on gentle ground, sheared toward the contour on a hill.</summary>
            public Vector2 Perpendicular(Vector2 u)
            {
                var normal = new Vector2(-u.y, u.x);
                var along = Mathf.Sqrt(Mathf.Max(0f, 1f - ShearCosine * ShearCosine));
                return (normal * ShearCosine + u * along).normalized;
            }

            public float CurveOffset(int ku)
            {
                var index = Mathf.Clamp(ku + _curveOrigin, 0, _curve.Length - 1);
                return _curve[index];
            }

            /// <summary>
            ///     True when the ground under the town is steeper than the street design grade. The grid
            ///     then turns to the contour and the cross axis shears until it climbs at that grade.
            ///     A lake or sea shore keeps the shore angle: those towns bend to the water by design.
            /// </summary>
            private bool OrientToTerrain(float shoreAngle, Vector2 half)
            {
                Angle = shoreAngle;
                ShearCosine = 1f;
                if (LakeOrOceanNearRegion() || _gradeField == null)
                    return false;
                // The mean gradient cancels across a hilltop or a saddle, so the dominant slope
                // comes from the structure tensor (the principal axis of gg^T), not the mean vector.
                double sxx = 0d;
                double szz = 0d;
                double sxz = 0d;
                var count = 0;
                for (var z = 0; z < Height; z++)
                for (var x = 0; x < Width; x++)
                {
                    if (!Region[Index(x, z)])
                        continue;
                    var point = CellCenter(x, z);
                    var step = Mathf.Max(4f, _gradeField.CellSize);
                    var gx = (NaturalAt(point + Vector2.right * step) - NaturalAt(point - Vector2.right * step)) / (2f * step);
                    var gz = (NaturalAt(point + Vector2.up * step) - NaturalAt(point - Vector2.up * step)) / (2f * step);
                    sxx += gx * gx;
                    szz += gz * gz;
                    sxz += gx * gz;
                    count++;
                }

                if (count == 0)
                    return false;
                var slope = Mathf.Sqrt((float)((sxx + szz) / count));
                if (slope <= _designGrade)
                    return false;
                var bearing = 0.5f * Mathf.Atan2(2f * (float)sxz, (float)(sxx - szz));
                var gradient = new Vector2(Mathf.Cos(bearing), Mathf.Sin(bearing));
                var contour = new Vector2(-gradient.y, gradient.x).normalized;
                var shore = new Vector2(Mathf.Cos(shoreAngle), Mathf.Sin(shoreAngle));
                if (Vector2.Dot(contour, shore) < 0f)
                    contour = -contour;
                Angle = Mathf.Atan2(contour.y, contour.x);
                // Rows follow the contour; the cross streets keep the square lattice (a shear would
                // thin every block by the shear cosine and lose more lots than it saves in cut).
                ShearCosine = 1f;
                TerrainOriented = true;
                return true;
            }

            /// <summary>
            ///     A sea, lake or broad river beside the town keeps the shore angle: those towns bend to
            ///     the water by design, and a terrain-rotated grid would leave the shore street clipped.
            /// </summary>
            private bool LakeOrOceanNearRegion()
            {
                // Any ocean or lake cell in the town raster keeps the shore angle. These towns bend
                // to the water by design, and a terrain-rotated grid leaves their shore street off
                // the water it exists for (the review still counts those shore points).
                for (var z = 0; z < Height; z++)
                for (var x = 0; x < Width; x++)
                {
                    var cls = WaterClass(CellCenter(x, z));
                    if (cls == WorldWaterClass.Ocean || cls == WorldWaterClass.Lake)
                        return true;
                }
                return false;
            }

            /// <summary>A Lake-class cell within two cells: the carved lake fringe, not a river bed.</summary>
            private bool NearLake(Vector2 point)
            {
                if (_plan?.WaterClass == null)
                    return false;
                var x = Mathf.FloorToInt((point.x - _plan.OriginXZ.x) / _plan.CellSizeMeters);
                var z = Mathf.FloorToInt((point.y - _plan.OriginXZ.y) / _plan.CellSizeMeters);
                for (var dz = -2; dz <= 2; dz++)
                for (var dx = -2; dx <= 2; dx++)
                {
                    var nx = x + dx;
                    var nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= _plan.Width || nz >= _plan.Height)
                        continue;
                    if (_plan.WaterClass[_plan.Index(nx, nz)] == WorldWaterClass.Lake)
                        return true;
                }
                return false;
            }

            private float[] BuildContourCurve(int reach)
            {
                var values = new float[reach * 2 + 1];
                var step = Mathf.Max(4f, _gradeField.CellSize);
                var u = new Vector2(Mathf.Cos(Angle), Mathf.Sin(Angle));
                var normal = new Vector2(-u.y, u.x);
                var limit = _spacing * 0.8f;
                for (var k = -reach + 1; k <= reach; k++)
                {
                    var point = Center + u * (k * _spacing);
                    var gx = (NaturalAt(point + Vector2.right * step) - NaturalAt(point - Vector2.right * step)) / (2f * step);
                    var gz = (NaturalAt(point + Vector2.up * step) - NaturalAt(point - Vector2.up * step)) / (2f * step);
                    var gradient = new Vector2(gx, gz);
                    var across = Vector2.Dot(gradient, normal);
                    var along = Vector2.Dot(gradient, u);
                    var drift = Mathf.Abs(across) < 1e-4f ? 0f : -along / across * _spacing;
                    drift = Mathf.Clamp(drift, -_spacing * 0.25f, _spacing * 0.25f);
                    values[k + reach] = Mathf.Clamp(values[k + reach - 1] + drift, -limit, limit);
                }

                // Remove the net drift so the far ends stay on the base lattice, then soften peaks.
                var net = values[^1];
                for (var i = 0; i < values.Length; i++)
                    values[i] -= net * (i / (float)(values.Length - 1));
                for (var pass = 0; pass < 2; pass++)
                {
                    var copy = (float[])values.Clone();
                    for (var i = 1; i < values.Length - 1; i++)
                        values[i] = (copy[i - 1] + copy[i] * 2f + copy[i + 1]) * 0.25f;
                }

                return values;
            }

            private float NaturalAt(Vector2 point) =>
                _gradeField == null ? 0f : LandformFieldSampling.SampleBilinear(_gradeField, point.x, point.y);

        }

        private static Vector2 Bend(Vector2 point, Vector2 center, Vector2 u, Vector2 v, float spacing,
            Surface surface)
        {
            var offset = point - center;
            var ku = Mathf.RoundToInt(Vector2.Dot(offset, u) / spacing);
            return point + v * surface.CurveOffset(ku);
        }
    }
}
