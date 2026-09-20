using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// CPU-side mesh geometry produced by a body builder, before it becomes a <see cref="Mesh"/>.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     A plain container rather than a <see cref="Mesh"/> so the builders stay testable in EditMode: a test can
    ///     assert topology, radius and degenerate-input rejection without an <c>Assets/</c> write or a graphics
    ///     device, both of which a test that allocated a real <see cref="Mesh"/> would need.
    ///     </para>
    ///     <para>
    ///     <see cref="BaseSurfaceY"/> and <see cref="FlowVelocity"/> are parallel to <see cref="Vertices"/> and carry
    ///     the per-vertex data a query needs at rest - the still-water height and the flow. The WAVE displacement is
    ///     deliberately absent: it is applied at query time by the shared CPU wave sampler, so the whole body does not
    ///     have to be rebuilt when the wind changes.
    ///     </para>
    /// </remarks>
    public sealed class WaterMeshData
    {
        public readonly List<Vector3> Vertices = new();
        public readonly List<Vector3> Normals = new();
        public readonly List<Vector2> Uvs = new();
        public readonly List<int> Triangles = new();

        /// <summary>Still-water surface Y per vertex, parallel to <see cref="Vertices"/>.</summary>
        public readonly List<float> BaseSurfaceY = new();

        /// <summary>Water velocity per vertex in world space, parallel to <see cref="Vertices"/>.</summary>
        public readonly List<Vector3> FlowVelocity = new();

        /// <summary>Water depth (surface to bed) per vertex, parallel to <see cref="Vertices"/>. Never negative.</summary>
        public readonly List<float> Depth = new();

        public int VertexCount => Vertices.Count;

        public int TriangleIndexCount => Triangles.Count;

        public int TriangleCount => Triangles.Count / 3;

        public bool IsEmpty => Vertices.Count == 0 || Triangles.Count == 0;

        /// <summary>
        ///     Appends a vertex with all of its parallel data. The one place that guarantees the four parallel lists
        ///     stay the same length, so a builder cannot desynchronise them.
        /// </summary>
        public int AddVertex(Vector3 position, Vector3 normal, Vector2 uv, float baseSurfaceY, Vector3 flow, float depth)
        {
            Vertices.Add(position);
            Normals.Add(normal);
            Uvs.Add(uv);
            BaseSurfaceY.Add(baseSurfaceY);
            FlowVelocity.Add(flow);
            Depth.Add(Mathf.Max(0f, depth));
            return Vertices.Count - 1;
        }

        public void AddTriangle(int a, int b, int c)
        {
            Triangles.Add(a);
            Triangles.Add(b);
            Triangles.Add(c);
        }

        /// <summary>Appends a quad as two triangles, wound a-b-c / a-c-d.</summary>
        public void AddQuad(int a, int b, int c, int d)
        {
            AddTriangle(a, b, c);
            AddTriangle(a, c, d);
        }

        /// <summary>
        ///     Per-vertex data for a body that carries no flow (ocean, lakes): zero velocity, uniform depth.
        /// </summary>
        public static Vector3 NoFlow => Vector3.zero;

        /// <summary>Axis-aligned bounds of the accumulated vertices, or a zero-size rect when empty.</summary>
        public Rect BoundsXZ()
        {
            if (Vertices.Count == 0)
                return new Rect(0f, 0f, 0f, 0f);

            var minX = float.PositiveInfinity;
            var minZ = float.PositiveInfinity;
            var maxX = float.NegativeInfinity;
            var maxZ = float.NegativeInfinity;
            for (var i = 0; i < Vertices.Count; i++)
            {
                var v = Vertices[i];
                if (v.x < minX) minX = v.x;
                if (v.x > maxX) maxX = v.x;
                if (v.z < minZ) minZ = v.z;
                if (v.z > maxZ) maxZ = v.z;
            }

            return new Rect(minX, minZ, maxX - minX, maxZ - minZ);
        }

        /// <summary>
        ///     Turns the accumulated data into a real <see cref="Mesh"/>. Caller owns the result and must destroy it.
        /// </summary>
        /// <remarks>
        ///     <c>IndexFormat.UInt32</c> is set explicitly: a chunked ocean ring comfortably exceeds 65k vertices, and
        ///     the default 16-bit index buffer would silently wrap and draw garbage rather than fail.
        ///     </remarks>
        public Mesh ToMesh(string meshName)
        {
            if (IsEmpty)
                return null;

            var mesh = new Mesh { name = meshName };
            if (Vertices.Count > 65000)
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            mesh.SetVertices(Vertices);
            mesh.SetNormals(Normals);
            mesh.SetUVs(0, Uvs);
            mesh.SetTriangles(Triangles, 0, calculateBounds: true);
            return mesh;
        }

        public void Clear()
        {
            Vertices.Clear();
            Normals.Clear();
            Uvs.Clear();
            Triangles.Clear();
            BaseSurfaceY.Clear();
            FlowVelocity.Clear();
            Depth.Clear();
        }

        public override string ToString() =>
            $"{VertexCount} verts, {TriangleCount} tris, bounds {BoundsXZ()}";
    }
}
