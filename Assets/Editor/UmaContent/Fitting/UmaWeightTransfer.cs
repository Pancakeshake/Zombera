#if UNITY_EDITOR
// UmaWeightTransfer.cs
// Gives a fitted garment the body's own skin weights, so it deforms with the character instead of with whatever the
// DCC happened to author.
//
// WHY THIS IS NOT OPTIONAL FOR AN IMPORTED GARMENT. Measured on Shirt_White: the garment's armpit vertices were 56%
// arm while the body skin 3.5 cm away was 67% spine, so the arms swung the shirt off the torso. Under a pose test the
// garment's worst edge-length ratio was 13.847x with 493 triangles over 2x and 56 over 5x; the body read 1.437x in
// the same frame. Re-weighting from the body took that to 2.480x with ZERO triangles over 5x - better than a working
// store-bought garment - and every structural suspect (bind poses, weight indices, seams, skeleton copy) had already
// been eliminated by measurement, so the weight blend was what was left.
//
// WEIGHTS COME FROM THE NEAREST SURFACE TRIANGLE OF THE BODY, NOT FROM ITS NEAREST VERTEX. The body reference carries
// only 6336 vertices, so blending the six nearest of them left 1311 of 4226 garment vertices with their nearest body
// vertex more than 9 cm away, worst 22.9 cm - and weights sampled from a body vertex on the other side of a joint pull
// the garment apart when that joint moves. A closest point on the surface is always ON the body.
//
// The result carries bone HASHES, not indices, because the garment has no bone list of its own until the slot is
// built - and the slot's list is derived from the race skeleton, which speaks hashes.
//
// THE MESH IS TRIANGLE SOUP, WHICH IS WHY WELDING LIVES IN THIS FILE. Measured on the fitted slot: 4226 vertices for
// 3000 triangles, 1480 unique positions, 4988 of 6994 edges reading as OPEN BOUNDARY, and 328 separate boundary loops
// where a shirt should have four (collar, two cuffs, hem). Neighbouring triangles do not share vertex indices, because
// the imported garment arrives split per UV/normal corner and the fit welds POSITIONS without merging INDICES.
// Consequence: smoothing on the triangle graph is a no-op - a vertex's only neighbours are the two other corners of
// its own triangle - and two copies of the same point can carry different weights and drift apart under skinning,
// which is the lattice of dark cracks a worn render shows. Both are fixed by welding the weight field to POSITIONS.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>A garment's skin weights, addressed by bone hash so no bone list is needed to hold them.</summary>
    public sealed class UmaWeightSet
    {
        /// <summary>Bone hash for each <c>boneIndex</c> used in <see cref="Weights" />.</summary>
        public int[] BoneHashes = Array.Empty<int>();

        public byte[] BonesPerVertex = Array.Empty<byte>();

        public BoneWeight1[] Weights = Array.Empty<BoneWeight1>();

        public int VertexCount => BonesPerVertex.Length;

        public string Describe()
        {
            var hist = new Dictionary<int, int>();
            for (var i = 0; i < BonesPerVertex.Length; i++)
            {
                var offset = OffsetOf(i);
                for (var k = 0; k < BonesPerVertex[i]; k++)
                {
                    if (k + offset >= Weights.Length) break;
                    var hash = BoneHashes[Weights[offset + k].boneIndex];
                    hist.TryGetValue(hash, out var existing);
                    hist[hash] = existing + 1;
                }
            }

            var sb = new StringBuilder();
            sb.AppendLine("weights: " + VertexCount + " vert(s), " + Weights.Length + " influence(s), " +
                          BoneHashes.Length + " bone(s)");
            sb.AppendLine("weights: " + hist.Count + " bone(s) carry weight");
            return sb.ToString().TrimEnd();
        }

        public int OffsetOf(int vertex)
        {
            var offset = 0;
            for (var v = 0; v < vertex && v < BonesPerVertex.Length; v++) offset += BonesPerVertex[v];
            return offset;
        }
    }

    /// <summary>Samples a garment's skin weights from the body surface it is fitted to.</summary>
    public static partial class UmaWeightTransfer
    {
        /// <summary>UMA and Unity both cap practical influence at four; more is dropped inconsistently.</summary>
        private const int MaxInfluences = 4;

        /// <summary>
        ///     Transfers weights and reports what happened. <paramref name="maxDistanceMetres" /> is the furthest a
        ///     garment vertex may sit from the body SURFACE and still be trusted.
        /// </summary>
        public static bool TryTransfer(
            Vector3[] garment,
            int[] triangles,
            UmaBodyReference body,
            UmaBodySurfaceQuery query,
            float maxDistanceMetres,
            out UmaWeightSet set,
            out string report,
            out string reason)
        {
            set = null;
            report = null;
            reason = null;

            if (garment == null || garment.Length == 0)
            {
                reason = "garment has no vertices.";
                return false;
            }

            if (body == null || body.Vertices.Length == 0 || query == null)
            {
                reason = "body reference or its surface query is empty.";
                return false;
            }

            if (body.InfluenceBoneHash.Length == 0)
            {
                reason = "body reference carries no skin weights, so there is nothing to transfer.";
                return false;
            }

            var accum = new Dictionary<int, float>(64);
            var ordered = new List<KeyValuePair<int, float>>(64);
            var boneIndex = new Dictionary<int, int>(256);

            var perVertex = new byte[garment.Length];
            var weights = new List<BoneWeight1>(garment.Length * MaxInfluences);

            var worstDistance = 0f;
            var totalDistance = 0f;
            var matched = 0;
            var outOfRange = 0;
            var unsupported = 0;

            for (var v = 0; v < garment.Length; v++)
            {
                if (!query.TryClosest(garment[v], out var hit))
                {
                    unsupported++;
                    continue;
                }

                var distance = Mathf.Sqrt(Mathf.Max(0f, hit.SignedDistance * hit.SignedDistance));
                totalDistance += distance;
                matched++;
                if (distance > worstDistance) worstDistance = distance;
                if (distance > maxDistanceMetres) outOfRange++;

                var triangle = hit.Triangle * 3;
                if (triangle < 0 || triangle + 2 >= body.Triangles.Length)
                {
                    unsupported++;
                    continue;
                }

                var ia = body.Triangles[triangle];
                var ib = body.Triangles[triangle + 1];
                var ic = body.Triangles[triangle + 2];

                var barycentric = Barycentric(
                    hit.Point, body.Vertices[ia], body.Vertices[ib], body.Vertices[ic]);

                accum.Clear();
                Accumulate(body, ia, barycentric.x, accum);
                Accumulate(body, ib, barycentric.y, accum);
                Accumulate(body, ic, barycentric.z, accum);

                if (accum.Count == 0)
                {
                    unsupported++;
                    continue;
                }

                ordered.Clear();
                ordered.AddRange(accum);
                ordered.Sort((a, b) => b.Value.CompareTo(a.Value));

                var sum = 0f;
                for (var k = 0; k < ordered.Count; k++) sum += ordered[k].Value;
                if (sum <= 0f)
                {
                    unsupported++;
                    continue;
                }

                var written = 0;
                var writtenMass = 0f;
                var firstWritten = weights.Count;

                for (var k = 0; k < ordered.Count && written < MaxInfluences; k++)
                {
                    var normalised = ordered[k].Value / sum;
                    if (normalised <= 0.0001f) continue;

                    if (!boneIndex.TryGetValue(ordered[k].Key, out var index))
                    {
                        index = boneIndex.Count;
                        boneIndex[ordered[k].Key] = index;
                    }

                    weights.Add(new BoneWeight1 { boneIndex = index, weight = normalised });
                    writtenMass += normalised;
                    written++;
                }

                if (written == 0)
                {
                    unsupported++;
                    continue;
                }

                // Renormalise what survived so the vertex stays on the surface instead of shrinking toward the origin.
                for (var k = firstWritten; k < weights.Count; k++)
                {
                    var adjusted = weights[k];
                    adjusted.weight /= writtenMass;
                    weights[k] = adjusted;
                }

                perVertex[v] = (byte)written;
            }

            var hashes = new int[boneIndex.Count];
            foreach (var pair in boneIndex) hashes[pair.Value] = pair.Key;

            set = new UmaWeightSet
            {
                BoneHashes = hashes,
                BonesPerVertex = perVertex,
                Weights = weights.ToArray()
            };

            var smoothingNote = WeldAndSmooth(set, garment, triangles);

            // Count the array that is SHIPPED, not perVertex: WeldAndSmooth replaces set.BonesPerVertex
            // (UmaWeightTransfer.Weld.cs:60) and that replacement is what the slot's mesh is built from.
            var covered = 0;
            for (var i = 0; i < set.BonesPerVertex.Length; i++)
                if (set.BonesPerVertex[i] > 0)
                    covered++;

            var sb = new StringBuilder();
            sb.AppendLine("weight transfer: " + covered + " of " + set.VertexCount + " vert(s) weighted, " +
                          set.Weights.Length + " influence(s) over " + set.BoneHashes.Length + " bone(s)");
            sb.AppendLine("weight transfer: mean distance to the body SURFACE = " +
                          (matched > 0 ? (totalDistance / matched).ToString("F4") : "?") +
                          " m, worst = " + worstDistance.ToString("F4") + " m (limit " +
                          maxDistanceMetres.ToString("F3") + " m)");
            sb.AppendLine("weight transfer: " + outOfRange + " vert(s) beyond the limit, " + unsupported +
                          " vert(s) with no usable weight");
            sb.AppendLine("weight transfer: " + smoothingNote);

            report = sb.ToString().TrimEnd();

            if (covered == 0)
            {
                reason = "no garment vertex could be weighted from the body.";
                return false;
            }

            // A vertex with zero influences is skinned to UMA's root at the feet and tears away from the body, so a
            // shortfall is a failure, not a number in the report.
            if (covered < set.VertexCount)
            {
                reason = (set.VertexCount - covered) + " of " + set.VertexCount +
                         " vert(s) carry no skin weight after the weld, so they would be skinned to the root at the feet.";
                return false;
            }

            // The trust limit is a verdict, not a statistic: a vertex past it samples its weights from whatever body
            // surface happened to be nearest, which across a gap is the far wall of the limb. The gate is TOTAL rather
            // than per-vertex because a hanging hem or a pack strap legitimately sits further from the body than three
            // slot clearances, so a per-vertex rule would reject loose garments by design. Trusting NO vertex is the
            // failure that cannot be legitimate: every weight came from the wrong surface, not just the edge's.
            if (outOfRange >= set.VertexCount)
            {
                reason = outOfRange + " of " + set.VertexCount + " vert(s) sit further than the " +
                         maxDistanceMetres.ToString("F3") + " m trust limit from the body surface (worst " +
                         worstDistance.ToString("F4") + " m), so not one vertex was sampled from the surface this garment covers.";
                return false;
            }

            return true;
        }

        private static void Add(Dictionary<int, float> map, int key, float value)
        {
            map.TryGetValue(key, out var existing);
            map[key] = existing + value;
        }

        private static Dictionary<int, float>[] Unpack(UmaWeightSet set)
        {
            var result = new Dictionary<int, float>[set.VertexCount];
            var offset = 0;

            for (var v = 0; v < set.VertexCount; v++)
            {
                var map = new Dictionary<int, float>(4);
                for (var k = 0; k < set.BonesPerVertex[v]; k++)
                {
                    if (offset >= set.Weights.Length) break;
                    Add(map, set.Weights[offset].boneIndex, set.Weights[offset].weight);
                    offset++;
                }

                result[v] = map;
            }

            return result;
        }

        private static UmaWeightSet Pack(Dictionary<int, float>[] perVertex, int[] boneHashes)
        {
            var bonesPerVertex = new byte[perVertex.Length];
            var weights = new List<BoneWeight1>(perVertex.Length * MaxInfluences);
            var ordered = new List<KeyValuePair<int, float>>(8);

            for (var v = 0; v < perVertex.Length; v++)
            {
                ordered.Clear();
                ordered.AddRange(perVertex[v]);
                ordered.Sort((a, b) => b.Value.CompareTo(a.Value));

                var sum = 0f;
                for (var k = 0; k < ordered.Count; k++) sum += ordered[k].Value;
                if (sum <= 0f) continue;

                var written = 0;
                var writtenMass = 0f;
                var first = weights.Count;

                for (var k = 0; k < ordered.Count && written < MaxInfluences; k++)
                {
                    var normalised = ordered[k].Value / sum;
                    if (normalised <= 0.0001f) continue;

                    weights.Add(new BoneWeight1 { boneIndex = ordered[k].Key, weight = normalised });
                    writtenMass += normalised;
                    written++;
                }

                if (written == 0) continue;

                for (var k = first; k < weights.Count; k++)
                {
                    var adjusted = weights[k];
                    adjusted.weight /= writtenMass;
                    weights[k] = adjusted;
                }

                bonesPerVertex[v] = (byte)written;
            }

            return new UmaWeightSet
            {
                BoneHashes = boneHashes,
                BonesPerVertex = bonesPerVertex,
                Weights = weights.ToArray()
            };
        }

        /// <summary>Adds one body vertex's influences, scaled by its barycentric share of the closest point.</summary>
        private static void Accumulate(
            UmaBodyReference body, int vertex, float share, Dictionary<int, float> accum)
        {
            if (share <= 0f) return;
            if (vertex < 0 || vertex >= body.InfluenceOffset.Length) return;

            var offset = body.InfluenceOffset[vertex];
            var count = body.InfluenceCount[vertex];

            for (var k = 0; k < count; k++)
            {
                var weight = body.InfluenceWeight[offset + k];
                if (weight <= 0f) continue;

                var hash = body.InfluenceBoneHash[offset + k];
                accum.TryGetValue(hash, out var existing);
                accum[hash] = existing + weight * share;
            }
        }

        /// <summary>Barycentric coordinates of <paramref name="point" /> in a triangle, with negatives removed.</summary>
        private static Vector3 Barycentric(Vector3 point, Vector3 a, Vector3 b, Vector3 c)
        {
            var v0 = b - a;
            var v1 = c - a;
            var v2 = point - a;

            var d00 = Vector3.Dot(v0, v0);
            var d01 = Vector3.Dot(v0, v1);
            var d11 = Vector3.Dot(v1, v1);
            var d20 = Vector3.Dot(v2, v0);
            var d21 = Vector3.Dot(v2, v1);

            var denominator = d00 * d11 - d01 * d01;
            if (Mathf.Abs(denominator) < 1e-12f) return new Vector3(1f, 0f, 0f);

            var v = (d11 * d20 - d01 * d21) / denominator;
            var w = (d00 * d21 - d01 * d20) / denominator;
            var u = 1f - v - w;

            // Clamp, because the closest point is on the triangle but rounding can put a hair outside it.
            u = Mathf.Max(0f, u);
            v = Mathf.Max(0f, v);
            w = Mathf.Max(0f, w);

            var total = u + v + w;
            return total > 1e-6f ? new Vector3(u / total, v / total, w / total) : new Vector3(1f, 0f, 0f);
        }
    }
}
#endif
