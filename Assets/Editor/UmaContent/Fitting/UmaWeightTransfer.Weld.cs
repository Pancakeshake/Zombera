#if UNITY_EDITOR
// UmaWeightTransfer.Weld.cs
// Welds the weight field to vertex POSITIONS and smooths it on the POSITION graph.
//
// WHY NOT THE TRIANGLE GRAPH. The fitted garment is triangle soup: 4226 vertices for 3000 triangles at 1480 unique
// positions, with 4988 of 6994 edges reading as open boundary and 328 separate boundary loops. Its triangles do not
// share vertex indices, so every vertex's only neighbours are the two other corners of its own triangle, and a
// Laplacian pass over that graph just averages three corners of one triangle back into itself. That is why four passes
// of "smoothing" changed nothing that mattered.
//
// WHY IDENTICAL WEIGHTS PER POSITION ARE THE POINT. Two copies of the same point that carry different weights are
// driven to two different places by the same pose, which opens a crack exactly one triangle wide. Averaging the
// weights within a position makes every copy move identically, so the surface cannot split regardless of how the
// indices are arranged - this is the crack fix, and it needs no welding of the UV seams themselves, which must stay
// split to keep the texture atlas intact.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class UmaWeightTransfer
    {
        /// <summary>Two vertices closer than this are the same point (0.2 mm - the fit's own weld tolerance).</summary>
        private const float CoincidentMetres = 0.0002f;

        /// <summary>Enough passes to carry a border's weight a couple of edge-lengths inward without erasing joints.</summary>
        private const int SmoothingPasses = 4;

        /// <summary>
        ///     Averages each position group's weights, smooths the groups against each other, then writes the group's
        ///     weights back to every vertex in it. Returns a one-line note for the transfer report.
        /// </summary>
        internal static string WeldAndSmooth(UmaWeightSet set, Vector3[] garment, int[] triangles)
        {
            if (set == null || set.VertexCount == 0 || garment == null || garment.Length != set.VertexCount)
                return "welding skipped (no weights)";

            if (triangles == null || triangles.Length < 3)
                return "welding skipped (no triangle list)";

            var groups = UmaPositionGroups.Build(garment, CoincidentMetres, out var groupCount, out var widest);
            var duplicates = garment.Length - groupCount;

            var perVertex = Unpack(set);
            var groupWeights = AveragePerGroup(perVertex, groups, groupCount);
            var neighbours = BuildGroupNeighbours(triangles, groups, groupCount, out var linked);
            Smooth(groupWeights, neighbours);

            // Every copy of a position now reads the SAME dictionary instance, so they cannot disagree.
            var welded = new Dictionary<int, float>[garment.Length];
            for (var v = 0; v < welded.Length; v++)
                welded[v] = groupWeights[groups[v]];

            var packed = Pack(welded, set.BoneHashes);
            var changed = 0;
            for (var v = 0; v < packed.BonesPerVertex.Length && v < set.BonesPerVertex.Length; v++)
                if (packed.BonesPerVertex[v] != set.BonesPerVertex[v])
                    changed++;

            set.BonesPerVertex = packed.BonesPerVertex;
            set.Weights = packed.Weights;

            var note = "welded the weight field to " + groupCount + " position(s) (" + duplicates +
                       " coincident vert(s), widest group " + widest + "), smoothed " + SmoothingPasses +
                       " pass(es) over " + linked + " connected position(s) - " + changed +
                       " vert(s) changed influence count";

            if (duplicates == 0)
                note += " [WARNING: the mesh has no coincident vertices, so the weld did nothing]";

            return note;
        }

        /// <summary>Sums each group's member weights, then divides by the number that CONTRIBUTED, so an unweighted copy cannot dilute the rest.</summary>
        private static Dictionary<int, float>[] AveragePerGroup(
            Dictionary<int, float>[] perVertex, int[] groups, int groupCount)
        {
            var groupWeights = new Dictionary<int, float>[groupCount];
            var contributors = new int[groupCount];

            for (var g = 0; g < groupCount; g++) groupWeights[g] = new Dictionary<int, float>(8);

            for (var v = 0; v < perVertex.Length; v++)
            {
                if (perVertex[v].Count == 0) continue;

                var group = groups[v];
                contributors[group]++;

                foreach (var pair in perVertex[v])
                    Add(groupWeights[group], pair.Key, pair.Value);
            }

            for (var g = 0; g < groupCount; g++)
            {
                if (contributors[g] <= 1) continue;

                var scale = 1f / contributors[g];
                foreach (var key in new List<int>(groupWeights[g].Keys))
                    groupWeights[g][key] *= scale;
            }

            return groupWeights;
        }

        private static List<int>[] BuildGroupNeighbours(
            int[] triangles, int[] groups, int groupCount, out int linked)
        {
            var neighbours = new List<int>[groupCount];
            for (var g = 0; g < groupCount; g++) neighbours[g] = new List<int>(6);

            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                var ga = GroupOf(triangles[t], groups);
                var gb = GroupOf(triangles[t + 1], groups);
                var gc = GroupOf(triangles[t + 2], groups);

                Link(neighbours, ga, gb);
                Link(neighbours, gb, gc);
                Link(neighbours, gc, ga);
            }

            linked = 0;
            for (var g = 0; g < groupCount; g++)
                if (neighbours[g].Count > 0)
                    linked++;

            return neighbours;
        }

        private static int GroupOf(int vertex, int[] groups) =>
            vertex >= 0 && vertex < groups.Length ? groups[vertex] : -1;

        private static void Link(List<int>[] neighbours, int a, int b)
        {
            if (a < 0 || b < 0 || a == b) return;
            if (!neighbours[a].Contains(b)) neighbours[a].Add(b);
            if (!neighbours[b].Contains(a)) neighbours[b].Add(a);
        }

        /// <summary>Half the group's own weights and half the mean of its neighbours', repeated.</summary>
        private static void Smooth(Dictionary<int, float>[] weights, List<int>[] neighbours)
        {
            for (var pass = 0; pass < SmoothingPasses; pass++)
            {
                var next = new Dictionary<int, float>[weights.Length];

                for (var g = 0; g < weights.Length; g++)
                {
                    var blended = new Dictionary<int, float>(8);
                    foreach (var pair in weights[g]) Add(blended, pair.Key, pair.Value * 0.5f);

                    var list = neighbours[g];
                    if (list.Count > 0)
                    {
                        var share = 0.5f / list.Count;
                        for (var n = 0; n < list.Count; n++)
                            foreach (var pair in weights[list[n]])
                                Add(blended, pair.Key, pair.Value * share);
                    }

                    next[g] = blended;
                }

                for (var g = 0; g < weights.Length; g++) weights[g] = next[g];
            }
        }

    }
}
#endif
