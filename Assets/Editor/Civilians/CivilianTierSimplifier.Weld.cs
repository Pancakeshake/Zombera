#if UNITY_EDITOR
// CivilianTierSimplifier.Weld.cs
// The seam-relaxation half of the LOD simplifier: builds a copy of a mesh in which vertices that share
// a position AND identical bone weights share one index.
//
// WHY THIS IS THE FIX, MEASURED. The vendored package's RemoveVertexPass refuses a collapse whenever
// the two endpoints carry different border/seam/foldover flags (MeshSimplifier.cs:846-854). Those
// checks are UNCONDITIONAL - they run even when all three Preserve* options are false. EnableSmartLink
// turns every coincident UV-island border vertex into a seam/foldover FLAG, so each UV island keeps a
// rim of triangles that no option can remove. Offline, on the real 20261027 bake:
//     LOD0 atlas submesh 44,454 tris, 1,444 UV islands, 11,698 duplicate positions
//     all preservation off -> 6,189 total, 6,171 of them in that atlas submesh (~4.3 per island)
//     the five alpha-card submeshes (5,390 tris) -> 18 triangles
// Welding the 11,698 duplicates removes the flags, and the same bisection reaches ~960 triangles.
//
// WEIGHTS ARE PART OF THE KEY, NOT AN AFTERTHOUGHT. A UV split duplicates one vertex, so both copies
// carry the same weights and merge. Two vertices that merely touch (e.g. a garment resting on the body)
// can have different weights; refusing to merge them keeps skinning identical to LOD0. The key is
// exact: same position, same four bone indices, same four weight bits.
//
// BLEND SHAPES BLOCK THE WELD. A rebuilt Mesh cannot inherit blend shapes cheaply, and silently
// dropping them would change the character. When the source has any, this returns null and the caller
// falls back to the unwelded path (the far LODs then sit at the seam floor, which the bake report says).

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class CivilianTierSimplifier
    {
        /// <summary>Exact weld identity: position, four bone indices and four weight bits.</summary>
        private readonly struct WeldKey : IEquatable<WeldKey>
        {
            private readonly float _x;
            private readonly float _y;
            private readonly float _z;
            private readonly int _b0;
            private readonly int _b1;
            private readonly int _b2;
            private readonly int _b3;
            private readonly int _w0;
            private readonly int _w1;
            private readonly int _w2;
            private readonly int _w3;

            public WeldKey(Vector3 position, BoneWeight weight)
            {
                _x = position.x;
                _y = position.y;
                _z = position.z;
                _b0 = weight.boneIndex0;
                _b1 = weight.boneIndex1;
                _b2 = weight.boneIndex2;
                _b3 = weight.boneIndex3;
                _w0 = BitConverter.SingleToInt32Bits(weight.weight0);
                _w1 = BitConverter.SingleToInt32Bits(weight.weight1);
                _w2 = BitConverter.SingleToInt32Bits(weight.weight2);
                _w3 = BitConverter.SingleToInt32Bits(weight.weight3);
            }

            public bool Equals(WeldKey other)
            {
                return _x == other._x && _y == other._y && _z == other._z &&
                       _b0 == other._b0 && _b1 == other._b1 && _b2 == other._b2 && _b3 == other._b3 &&
                       _w0 == other._w0 && _w1 == other._w1 && _w2 == other._w2 && _w3 == other._w3;
            }

            public override bool Equals(object obj)
            {
                return obj is WeldKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    var hash = _x.GetHashCode();
                    hash = (hash * 397) ^ _y.GetHashCode();
                    hash = (hash * 397) ^ _z.GetHashCode();
                    hash = (hash * 397) ^ _b0;
                    hash = (hash * 397) ^ _b1;
                    hash = (hash * 397) ^ _b2;
                    hash = (hash * 397) ^ _b3;
                    hash = (hash * 397) ^ _w0;
                    hash = (hash * 397) ^ _w1;
                    hash = (hash * 397) ^ _w2;
                    hash = (hash * 397) ^ _w3;
                    return hash;
                }
            }
        }

        /// <summary>
        ///     Returns a welded copy of <paramref name="source" />, or null when welding cannot be done
        ///     safely (blend shapes) or would merge nothing. The caller owns the returned mesh.
        /// </summary>
        private static Mesh BuildWeldedMesh(Mesh source, StringBuilder log)
        {
            if (source.blendShapeCount > 0)
            {
                log?.AppendLine("  weld SKIPPED: " + source.blendShapeCount +
                                " blend shape(s); a rebuilt mesh would drop them");
                return null;
            }

            var vertices = source.vertices;
            var boneWeights = source.boneWeights;
            var map = new Dictionary<WeldKey, int>(vertices.Length);
            var remap = new int[vertices.Length];
            var welded = new List<Vector3>(vertices.Length);

            for (var v = 0; v < vertices.Length; v++)
            {
                var weight = boneWeights != null && v < boneWeights.Length ? boneWeights[v] : default;
                var key = new WeldKey(vertices[v], weight);
                if (!map.TryGetValue(key, out var target))
                {
                    target = welded.Count;
                    map[key] = target;
                    welded.Add(vertices[v]);
                }
                remap[v] = target;
            }

            var merged = vertices.Length - welded.Count;
            if (merged <= 0)
            {
                log?.AppendLine("  weld: no duplicate position+weight vertices; nothing merged");
                return null;
            }

            var mesh = BuildMesh(source, remap, welded, merged, log);
            return mesh;
        }

        private static Mesh BuildMesh(
            Mesh source, int[] remap, List<Vector3> welded, int merged, StringBuilder log)
        {
            var count = welded.Count;
            var mesh = new Mesh { name = source.name + "_lod_welded" };
            mesh.vertices = welded.ToArray();

            Assign(mesh, source.normals, remap, count, (m, values) => m.normals = values);
            Assign(mesh, source.tangents, remap, count, (m, values) => m.tangents = values);
            Assign(mesh, source.colors, remap, count, (m, values) => m.colors = values);
            Assign(mesh, source.boneWeights, remap, count, (m, values) => m.boneWeights = values);
            Assign(mesh, source.uv, remap, count, (m, values) => m.uv = values);
            Assign(mesh, source.uv2, remap, count, (m, values) => m.uv2 = values);

            if (source.bindposes != null && source.bindposes.Length > 0)
                mesh.bindposes = source.bindposes;
            mesh.subMeshCount = source.subMeshCount;
            for (var s = 0; s < source.subMeshCount; s++)
            {
                var triangles = source.GetTriangles(s);
                for (var i = 0; i < triangles.Length; i++) triangles[i] = remap[triangles[i]];
                mesh.SetTriangles(triangles, s, false);
            }

            mesh.RecalculateBounds();
            log?.AppendLine("  weld: verts " + source.vertexCount + " -> " + count +
                            " (merged " + merged + "), submeshes=" + source.subMeshCount);
            return mesh;
        }

        /// <summary>
        ///     Remaps a per-vertex channel, taking the FIRST representative of each welded vertex. A
        ///     null or length-mismatched channel is skipped rather than truncated, so a channel the
        ///     source does not carry cannot become an empty-but-present array.
        /// </summary>
        private static void Assign<T>(
            Mesh mesh, T[] values, int[] remap, int count, Action<Mesh, T[]> setter)
        {
            if (values == null || values.Length != remap.Length || count == 0) return;

            var remapped = new T[count];
            var filled = new bool[count];
            for (var v = 0; v < remap.Length; v++)
            {
                var target = remap[v];
                if (filled[target]) continue;
                filled[target] = true;
                remapped[target] = values[v];
            }

            setter(mesh, remapped);
        }
    }
}
#endif
