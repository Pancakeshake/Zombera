#if UNITY_EDITOR
// UmaMeshWeld.cs
// Merges duplicated vertices that are identical in EVERY attribute, before decimation.
//
// WHY THIS MUST HAPPEN BEFORE DECIMATION AND NOT AFTER. An imported garment arrives split per UV/normal corner: measured
// on the Meshy T-shirt, 22,399 vertices for 11,300 triangles, and after decimation 12,773 vertices for 11,848 triangles -
// roughly two vertices per triangle, i.e. triangle soup. Two consequences, both of which were chased for a long time as
// if they were fitting bugs:
//
//   1. TOPOLOGY PRESERVATION IS IMPOSSIBLE. The simplifier decides "is this a border edge?" from the index graph, and on a
//      soup nearly every edge IS a border. Turning on PreserveBorderEdges therefore blocked almost every collapse and the
//      triangle budget stopped having any effect: requested 6,000 and 9,000, got 11,848 both times.
//   2. EVERYTHING DOWNSTREAM NEEDS A POSITION-SPACE WORKAROUND. Boundary loops, normals, weight smoothing and the
//      neighbour graph all have to group vertices by position because the index graph does not describe a surface.
//
// WELDING ON (position, uv, normal) KEEPS THE UV ATLAS INTACT. Only vertices that are genuinely the same point AND sample
// the same texel AND shade the same way are merged, so no UV island is lost and no hard edge is smoothed - the vertex
// count falls to the number of distinct corners the renderer actually needs.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Welds vertices that are identical in position, UV0 and normal, so the mesh becomes a real surface.</summary>
    public static class UmaMeshWeld
    {
        /// <summary>0.2 mm - the same tolerance every other position-welded pass in the fit uses.</summary>
        public const float DefaultPositionToleranceMetres = 0.0002f;

        /// <summary>UV agreement, in texels/65536. Two corners must sample the same texel to be merged.</summary>
        private const float UvTolerance = 1f / 65536f;

        /// <summary>
        ///     Normal agreement, in thousandths. 0.001 on a unit vector is ~0.06 degrees, so only numerically identical
        ///     normals merge: a real hard edge survives as two vertices, which is what keeps a crease sharp.
        /// </summary>
        private const float NormalTolerance = 0.001f;

        public struct Result
        {
            public Mesh Mesh;
            public int VerticesBefore;
            public int VerticesAfter;
            public int TrianglesBefore;
            public int TrianglesAfter;
            public int DegenerateDropped;

            public int Dropped => VerticesBefore - VerticesAfter;

            public string Describe() =>
                "weld: " + VerticesBefore + " -> " + VerticesAfter + " vert(s) (-" + Dropped + "), " +
                TrianglesBefore + " -> " + TrianglesAfter + " tri(s), " + DegenerateDropped +
                " degenerate dropped";
        }

        /// <summary>
        ///     Returns a NEW mesh with identical corners merged and the triangle lists remapped. The input is untouched.
        ///     Returns null if the mesh has no readable vertex data.
        /// </summary>
        public static Result Weld(
            Mesh source, float positionToleranceMetres = DefaultPositionToleranceMetres)
        {
            var result = new Result();
            if (source == null) return result;

            var vertices = source.vertices;
            if (vertices == null || vertices.Length == 0) return result;

            var normals = source.normals;
            var uvs = source.uv;
            var tangents = source.tangents;
            var colors = source.colors32;
            var uv2 = source.uv2;

            var hasNormals = normals != null && normals.Length == vertices.Length;
            var hasUvs = uvs != null && uvs.Length == vertices.Length;
            var hasTangents = tangents != null && tangents.Length == vertices.Length;
            var hasColors = colors != null && colors.Length == vertices.Length;
            var hasUv2 = uv2 != null && uv2.Length == vertices.Length;

            var tolerance = Mathf.Max(positionToleranceMetres, 1e-6f);

            // POSITION IS A DISTANCE TEST, NOT BIN EQUALITY. A quantised key hashes every coordinate, so it merges a
            // pair only when no coordinate rounds into a different cell - and for a pair separated by d the straddle
            // probability is about d/tolerance, roughly one in two at half the 0.2 mm tolerance. Each survivor keeps
            // blocking collapses at exactly the seam the weld was meant to free. UmaPositionGroups checks the 27
            // cells around each vertex and compares squared distance, which is the same test the rest of the fit's
            // position-welded passes use. UV and normal stay exact-bucket agreements: merging across a UV island or a
            // hard edge is the one thing this weld must not do.
            var positionGroups = UmaPositionGroups.Build(vertices, tolerance, out _, out _);
            var map = new Dictionary<Key, int>(vertices.Length);
            var remap = new int[vertices.Length];

            var newVertices = new List<Vector3>(vertices.Length);
            var newNormals = new List<Vector3>(vertices.Length);
            var newUvs = new List<Vector2>(vertices.Length);
            var newTangents = new List<Vector4>(vertices.Length);
            var newColors = new List<Color32>(vertices.Length);
            var newUv2 = new List<Vector2>(vertices.Length);

            for (var v = 0; v < vertices.Length; v++)
            {
                var key = new Key(
                    positionGroups[v],
                    hasUvs ? Quantise(uvs[v].x, UvTolerance) : 0,
                    hasUvs ? Quantise(uvs[v].y, UvTolerance) : 0,
                    hasNormals ? Quantise(normals[v].x, NormalTolerance) : 0,
                    hasNormals ? Quantise(normals[v].y, NormalTolerance) : 0,
                    hasNormals ? Quantise(normals[v].z, NormalTolerance) : 0);

                if (map.TryGetValue(key, out var existing))
                {
                    remap[v] = existing;
                    continue;
                }

                var index = newVertices.Count;
                map[key] = index;
                remap[v] = index;

                newVertices.Add(vertices[v]);
                if (hasNormals) newNormals.Add(normals[v]);
                if (hasUvs) newUvs.Add(uvs[v]);
                if (hasTangents) newTangents.Add(tangents[v]);
                if (hasColors) newColors.Add(colors[v]);
                if (hasUv2) newUv2.Add(uv2[v]);
            }

            var mesh = new Mesh { name = source.name + "_welded" };
            if (newVertices.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            mesh.SetVertices(newVertices);
            if (hasNormals) mesh.SetNormals(newNormals);
            if (hasUvs) mesh.SetUVs(0, newUvs);
            if (hasUv2) mesh.SetUVs(1, newUv2);
            if (hasTangents) mesh.SetTangents(newTangents);
            if (hasColors) mesh.SetColors(newColors);

            var trianglesBefore = 0;
            var trianglesAfter = 0;
            var dropped = 0;

            // Every submesh is remapped and kept in place: a garment may arrive with more than one, and silently
            // collapsing them into submesh 0 would break the overlay's material assignment.
            mesh.subMeshCount = source.subMeshCount;

            for (var sub = 0; sub < source.subMeshCount; sub++)
            {
                var triangles = source.GetTriangles(sub);
                trianglesBefore += triangles.Length / 3;

                var kept = new List<int>(triangles.Length);
                for (var t = 0; t + 2 < triangles.Length; t += 3)
                {
                    var a = remap[triangles[t]];
                    var b = remap[triangles[t + 1]];
                    var c = remap[triangles[t + 2]];

                    // A collapse can make a triangle degenerate. Those carry no surface, and left in they would divide by
                    // zero in every area or normal computation downstream.
                    if (a == b || b == c || a == c)
                    {
                        dropped++;
                        continue;
                    }

                    kept.Add(a);
                    kept.Add(b);
                    kept.Add(c);
                }

                mesh.SetTriangles(kept, sub, false);
                trianglesAfter += kept.Count / 3;
            }

            mesh.RecalculateBounds();

            result.Mesh = mesh;
            result.VerticesBefore = vertices.Length;
            result.VerticesAfter = newVertices.Count;
            result.TrianglesBefore = trianglesBefore;
            result.TrianglesAfter = trianglesAfter;
            result.DegenerateDropped = dropped;
            return result;
        }

        private static int Quantise(float value, float tolerance) =>
            Mathf.RoundToInt(value / tolerance);

        /// <summary>One distinct corner: position group, UV bucket and normal bucket.</summary>
        private readonly struct Key
        {
            private readonly int _positionGroup;
            private readonly int _u;
            private readonly int _v;
            private readonly Vector3Int _normal;

            public Key(int positionGroup, int u, int v, int nx, int ny, int nz)
            {
                _positionGroup = positionGroup;
                _u = u;
                _v = v;
                _normal = new Vector3Int(nx, ny, nz);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    var hash = _positionGroup.GetHashCode();
                    hash = (hash * 397) ^ _u;
                    hash = (hash * 397) ^ _v;
                    hash = (hash * 397) ^ _normal.GetHashCode();
                    return hash;
                }
            }

            public bool Equals(Key other) =>
                _positionGroup == other._positionGroup && _u == other._u && _v == other._v && _normal == other._normal;

            public override bool Equals(object obj) => obj is Key other && Equals(other);
        }
    }
}
#endif
