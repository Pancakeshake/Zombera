#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     A prop's TOP SURFACE as a height field over its own footprint, in the prefab root's local frame.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY A HEIGHT FIELD RATHER THAN BOUNDS OR VERTEX BINS. Three questions the living-room sockets need
    ///     answered — where is the middle of a table's top face, where is the centre of a television's foot, and
    ///     where does a sofa's backrest start — are all "where is the SURFACE", and neither of the cheaper
    ///     instruments can answer them:
    ///     <list type="bullet">
    ///     <item><description>The BOUNDS cannot. A table's top face and its legs share the same XZ rectangle, and
    ///     a sofa's back panel is inside its own outline. Bounds give the outermost geometry and nothing about
    ///     what is where within it.</description></item>
    ///     <item><description>VERTEX BINNING cannot either, and this is the trap that wasted a pass here. These
    ///     props are BOXES: a tabletop is four corner vertices and nothing else, so binning vertices by Z reports
    ///     a table whose top face exists at two Z values and is absent in between. An empty bin is not empty
    ///     space — it is a surface with no vertex on it.</description></item>
    ///     </list>
    ///     </para>
    ///     <para>
    ///     THE TRIANGLES ARE RASTERISED, WHICH IS WHAT MAKES IT AFFORDABLE. The obvious implementation tests every
    ///     cell against every triangle; <c>SinkSocketAuthoringTool</c> records that doing so at 52x52 over about
    ///     4000 triangles ran past a 30 s command timeout on fourteen prefabs, and this folder has 111. Rejecting
    ///     each triangle against the cells of its own plan bounding box first turns the cost into roughly
    ///     O(triangles) instead of O(cells x triangles) without changing the answer.
    ///     </para>
    /// </remarks>
    public sealed class PropSurfaceMap
    {
        /// <summary>Local-space bounds of every vertex, which is the grid's extent.</summary>
        public Bounds Bounds { get; private set; }

        /// <summary>Cells per axis.</summary>
        public int Cells { get; private set; }

        private float[] _height;

        /// <summary>Highest surface above a cell, or NaN where nothing covers it.</summary>
        public float Height(int col, int row) => _height[row * Cells + col];

        public bool Covered(int col, int row) => !float.IsNaN(_height[row * Cells + col]);

        /// <summary>Local X at the centre of a column.</summary>
        public float ColumnX(int col) => Bounds.min.x + Bounds.size.x * (col + 0.5f) / Cells;

        /// <summary>Local Z at the centre of a row. Row 0 is the MINIMUM Z end.</summary>
        public float RowZ(int row) => Bounds.min.z + Bounds.size.z * (row + 0.5f) / Cells;

        /// <summary>
        ///     Builds the map for a prefab, measured in the ROOT's frame so a model child carrying an import scale
        ///     cannot skew it.
        /// </summary>
        public static bool TryBuild(GameObject prefab, int cells, out PropSurfaceMap map)
        {
            map = null;
            if (prefab == null || cells < 4) return false;

            var triangles = Collect(prefab, out var bounds);
            if (triangles.Count == 0) return false;

            map = new PropSurfaceMap { Bounds = bounds, Cells = cells };
            map.Rasterise(triangles);
            return true;
        }

        private void Rasterise(List<Triangle> triangles)
        {
            _height = new float[Cells * Cells];
            for (var i = 0; i < _height.Length; i++) _height[i] = float.NaN;

            var sizeX = Mathf.Max(0.0001f, Bounds.size.x);
            var sizeZ = Mathf.Max(0.0001f, Bounds.size.z);

            for (var t = 0; t < triangles.Count; t++)
            {
                var triangle = triangles[t];
                var minCol = Mathf.Clamp((int)((triangle.MinX - Bounds.min.x) / sizeX * Cells), 0, Cells - 1);
                var maxCol = Mathf.Clamp((int)((triangle.MaxX - Bounds.min.x) / sizeX * Cells), 0, Cells - 1);
                var minRow = Mathf.Clamp((int)((triangle.MinZ - Bounds.min.z) / sizeZ * Cells), 0, Cells - 1);
                var maxRow = Mathf.Clamp((int)((triangle.MaxZ - Bounds.min.z) / sizeZ * Cells), 0, Cells - 1);

                for (var row = minRow; row <= maxRow; row++)
                for (var col = minCol; col <= maxCol; col++)
                {
                    if (!TryHeightAt(triangle, ColumnX(col), RowZ(row), out var y)) continue;

                    var index = row * Cells + col;
                    if (float.IsNaN(_height[index]) || y > _height[index]) _height[index] = y;
                }
            }
        }

        /// <summary>
        ///     Every triangle of the prefab in root-local space, plus the bounds of their vertices.
        /// </summary>
        /// <remarks>
        ///     THE BOUNDS ARE TAKEN FROM VERTICES, not from <c>Renderer.bounds</c>. A renderer's bounds are
        ///     axis-aligned in WORLD space and grow when the object is rotated; a prefab instantiated at identity
        ///     hides that, but the authoring tools here are called on prefab CONTENTS whose root rotation is not
        ///     promised to be identity, and a bounds that changes with rotation is not a measurement.
        /// </remarks>
        private static List<Triangle> Collect(GameObject prefab, out Bounds bounds)
        {
            var triangles = new List<Triangle>(4096);
            var toRoot = prefab.transform.worldToLocalMatrix;

            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (mesh == null) continue;

                var matrix = toRoot * filter.transform.localToWorldMatrix;
                var vertices = mesh.vertices;
                var indices = mesh.triangles;

                for (var i = 0; i + 2 < indices.Length; i += 3)
                {
                    var a = matrix.MultiplyPoint3x4(vertices[indices[i]]);
                    var b = matrix.MultiplyPoint3x4(vertices[indices[i + 1]]);
                    var c = matrix.MultiplyPoint3x4(vertices[indices[i + 2]]);

                    triangles.Add(new Triangle(a, b, c));
                    min = Vector3.Min(min, Vector3.Min(a, Vector3.Min(b, c)));
                    max = Vector3.Max(max, Vector3.Max(a, Vector3.Max(b, c)));
                }
            }

            bounds = triangles.Count == 0 ? new Bounds() : new Bounds((min + max) * 0.5f, max - min);
            return triangles;
        }

        private static bool TryHeightAt(in Triangle t, float x, float z, out float y)
        {
            y = 0f;

            var denom = (t.B.z - t.C.z) * (t.A.x - t.C.x) + (t.C.x - t.B.x) * (t.A.z - t.C.z);
            if (Mathf.Abs(denom) < 1e-9f) return false;

            var w1 = ((t.B.z - t.C.z) * (x - t.C.x) + (t.C.x - t.B.x) * (z - t.C.z)) / denom;
            var w2 = ((t.C.z - t.A.z) * (x - t.C.x) + (t.A.x - t.C.x) * (z - t.C.z)) / denom;
            var w3 = 1f - w1 - w2;

            if (w1 < -0.001f || w2 < -0.001f || w3 < -0.001f) return false;

            y = w1 * t.A.y + w2 * t.B.y + w3 * t.C.y;
            return true;
        }

        private readonly struct Triangle
        {
            public readonly Vector3 A, B, C;
            public readonly float MinX, MaxX, MinZ, MaxZ;

            public Triangle(Vector3 a, Vector3 b, Vector3 c)
            {
                A = a;
                B = b;
                C = c;
                MinX = Mathf.Min(a.x, Mathf.Min(b.x, c.x));
                MaxX = Mathf.Max(a.x, Mathf.Max(b.x, c.x));
                MinZ = Mathf.Min(a.z, Mathf.Min(b.z, c.z));
                MaxZ = Mathf.Max(a.z, Mathf.Max(b.z, c.z));
            }
        }

        /// <summary>
        ///     The centre and extent of everything within <paramref name="band" /> of the highest surface — a
        ///     table's top face, a television's foot.
        /// </summary>
        /// <remarks>
        ///     THE BAND IS WHAT MAKES A FACE A FACE. A tabletop and the apron below it are one connected surface;
        ///     taking everything at exactly the maximum height would find the lip of the table and nothing else,
        ///     while taking everything above half height would include the apron. A few centimetres down from the
        ///     top is the face and only the face.
        /// </remarks>
        public bool TryTopFace(float band, out Vector3 centre, out Vector2 size)
        {
            return TryFace(bounds => bounds.max.y, band, out centre, out size);
        }

        /// <summary>The same for the UNDERSIDE: a television's foot, where it stands on a table.</summary>
        public bool TryBottomFace(float band, out Vector3 centre, out Vector2 size)
        {
            return TryFace(bounds => bounds.min.y, band, out centre, out size);
        }

        private bool TryFace(System.Func<Bounds, float> datum, float band, out Vector3 centre, out Vector2 size)
        {
            centre = Vector3.zero;
            size = Vector2.zero;

            var target = datum(Bounds);
            var minX = float.MaxValue;
            var maxX = float.MinValue;
            var minZ = float.MaxValue;
            var maxZ = float.MinValue;
            var covered = 0;

            for (var row = 0; row < Cells; row++)
            for (var col = 0; col < Cells; col++)
            {
                var y = Height(col, row);
                if (float.IsNaN(y) || Mathf.Abs(y - target) > band) continue;

                var x = ColumnX(col);
                var z = RowZ(row);
                minX = Mathf.Min(minX, x);
                maxX = Mathf.Max(maxX, x);
                minZ = Mathf.Min(minZ, z);
                maxZ = Mathf.Max(maxZ, z);
                covered++;
            }

            if (covered == 0) return false;

            // THE HEIGHT IS THE DATUM, NOT THE BAND'S MEAN, and getting that wrong sank a television into a
            // table by 29 mm. The band exists to decide WHICH CELLS are the face; every one of those cells is
            // within `band` of the extreme, so averaging them answers "where is the middle of the slab" — which
            // for a 30 mm band is 15 mm inside the surface, and for a real tabletop is the top of the apron
            // rather than the top of the table.
            //
            // The XZ centre is the REGION'S own box rather than the mean of its cells, so a face with a hole in
            // it — a tabletop with a cable slot — is not pulled toward its solid side.
            centre = new Vector3((minX + maxX) * 0.5f, target, (minZ + maxZ) * 0.5f);
            size = new Vector2(maxX - minX, maxZ - minZ);
            return true;
        }
    }
}
#endif
