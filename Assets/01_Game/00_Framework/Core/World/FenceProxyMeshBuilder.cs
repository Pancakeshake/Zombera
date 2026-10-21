using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Zombera.World
{
    /// <summary>
    ///     Builds the merged box proxy mesh for ONE fence container.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY BOXES AND NOT A COPY OF THE REAL GEOMETRY. The obvious proxy is the fence's
    ///         own mesh - but that is the operation docs/handoff-fences.md section 2 already
    ///         refuted, and it fails for a reason that does not go away at runtime: merging
    ///         duplicates geometry that is currently shared. 51,510 instances of a 250-vertex
    ///         panel copied into merged batches is 12.9M vertices, measured at +4.5 GB and
    ///         +7.8 s when it was tried at build time.
    ///     </para>
    ///     <para>
    ///         A box is 8 vertices and 12 triangles. The same 51,510 pieces become ~412k
    ///         vertices and ~618k triangles for the WHOLE WORLD - a 31x reduction - which is
    ///         the right fidelity for a panel that is a couple of pixels tall at the distance
    ///         this proxy is shown at.
    ///     </para>
    ///     <para>
    ///         Vertices are emitted in the CONTAINER's local space, so the proxy object can be
    ///         parented to the container and needs no per-frame transform work.
    ///     </para>
    ///     <para>
    ///         WHY THIS IS IN CORE, AND WHY IT IS PUBLIC. It has two callers on opposite sides of
    ///         an assembly boundary: the city pipeline, which now bakes the mesh at generation
    ///         time, and <c>FenceProxyManager</c>, which still builds one on demand for a
    ///         container that has no baked proxy. The pipeline lives in <c>Zombera.World.City</c>
    ///         and the manager in <c>Zombera.World</c>, and the reference between those two runs
    ///         World -> City, so City cannot reach the manager's assembly. Core is the only place
    ///         both can see. One implementation, so the baked proxy and the on-demand proxy are
    ///         the same geometry by construction rather than by inspection.
    ///     </para>
    /// </remarks>
    public static class FenceProxyMeshBuilder
    {
        private static readonly List<Vector3> Vertices = new(2048);
        private static readonly List<Vector3> Normals = new(2048);
        private static readonly List<Vector2> Uvs = new(2048);
        private static readonly List<int> Triangles = new(4096);

        /// <summary>
        ///     One merged mesh covering every renderer in <paramref name="pieces" />, or null
        ///     when there is nothing to merge. Buffers are static and reused - the registry is
        ///     built once, but it builds one group at a time without allocating per piece.
        /// </summary>
        public static Mesh Build(Transform group, IReadOnlyList<Renderer> pieces)
        {
            Vertices.Clear();
            Normals.Clear();
            Uvs.Clear();
            Triangles.Clear();

            var toLocal = group.worldToLocalMatrix;
            var emitted = 0;

            for (var i = 0; i < pieces.Count; i++)
            {
                var renderer = pieces[i];
                if (renderer == null) continue;

                // A renderer with no bounds contributes nothing but a degenerate box at the
                // origin, which would stretch the proxy's bounds over the whole map.
                var bounds = renderer.bounds;
                if (bounds.size.sqrMagnitude < 0.000001f) continue;

                AppendBox(toLocal, bounds, ref emitted);
            }

            if (emitted == 0) return null;

            var mesh = new Mesh { name = "FenceProxy_" + group.name };

            // A container is ~150 pieces, comfortably inside 16-bit, but the class is also
            // usable for a whole-area merge later, where it would not be.
            if (Vertices.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;

            mesh.SetVertices(Vertices);
            mesh.SetNormals(Normals);
            mesh.SetUVs(0, Uvs);
            mesh.SetTriangles(Triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AppendBox(Matrix4x4 toLocal, Bounds worldBounds, ref int emitted)
        {
            var c = worldBounds.center;
            var e = worldBounds.extents;
            var baseIndex = Vertices.Count;

            for (var corner = 0; corner < 8; corner++)
            {
                var sign = new Vector3(
                    (corner & 1) == 0 ? -1f : 1f,
                    (corner & 2) == 0 ? -1f : 1f,
                    (corner & 4) == 0 ? -1f : 1f);

                var local = toLocal.MultiplyPoint3x4(c + Vector3.Scale(e, sign));
                Vertices.Add(local);
                // Flat-shaded box: the normal is only used for the coarse lighting read at
                // distance, so a normalised corner direction is close enough and costs no
                // second pass over the faces.
                Normals.Add(sign.normalized);
                Uvs.Add(new Vector2(sign.x * 0.5f + 0.5f, sign.z * 0.5f + 0.5f));
            }

            // 6 faces, wound so the merged mesh is closed. Winding is not load-bearing for a
            // distance proxy - URP/Lit is single-sided by default, so a wrong face would show
            // as a hole, and the box is small on screen either way.
            AppendQuad(baseIndex, 0, 1, 3, 2);
            AppendQuad(baseIndex, 4, 6, 7, 5);
            AppendQuad(baseIndex, 0, 4, 5, 1);
            AppendQuad(baseIndex, 2, 3, 7, 6);
            AppendQuad(baseIndex, 0, 2, 6, 4);
            AppendQuad(baseIndex, 1, 5, 7, 3);

            emitted++;
        }

        private static void AppendQuad(int baseIndex, int a, int b, int c, int d)
        {
            var ia = baseIndex + a;
            var ib = baseIndex + b;
            var ic = baseIndex + c;
            var id = baseIndex + d;

            Triangles.Add(ia); Triangles.Add(ib); Triangles.Add(ic);
            Triangles.Add(ia); Triangles.Add(ic); Triangles.Add(id);
        }
    }
}
