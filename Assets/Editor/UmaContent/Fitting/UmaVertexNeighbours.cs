#if UNITY_EDITOR
// UmaVertexNeighbours.cs
// A garment's own edge graph, in a flat CSR layout so smoothing a per-vertex field costs no allocations.
//
// WHY THIS EXISTS. Twice in this pipeline a per-vertex displacement field has been applied and damaged the mesh:
// first when clearance pushed each vertex independently (88 triangles past 2x in bind pose, worst 17x, at the
// collar), and again when barycentric weights flipped bone set between adjacent vertices (>5x triangles jumped
// 7 -> 59). Both times the cure was to stop treating vertices as independent points and start treating the surface as
// a surface. This type is that cure, in one place, so the third time does not need a third fix.
//
// WHY IT NOW WALKS POSITIONS, NOT INDICES. The fitted garment carries 4226 vertices for 3000 triangles standing at
// 1480 positions: the import splits every UV/normal corner, so neighbouring triangles share no vertex indices and the
// INDEX graph is a triangle soup - a vertex's only neighbours are the other two corners of its own triangle. Smoothing
// over that graph averages three corners of one triangle back into itself, which is why the collar came out as spikes
// even though the code says it smooths. Building the graph over POSITIONS gives each point its real neighbours, so
// smoothing does what it claims and copies of a point are guaranteed to get the same value.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Undirected adjacency of a mesh's vertices, built from its triangles.</summary>
    public sealed class UmaVertexNeighbours
    {
        private readonly int[] _offsets;
        private readonly int[] _neighbours;

        // Populated only for a position-welded graph; when present, smoothing runs over GROUPS.
        private readonly int[] _groups;
        private readonly int[] _groupOffsets;
        private readonly int[] _groupNeighbours;
        private readonly int[] _memberOffsets;
        private readonly int[] _members;

        private UmaVertexNeighbours(int vertexCount, int[] offsets, int[] neighbours)
        {
            VertexCount = vertexCount;
            _offsets = offsets;
            _neighbours = neighbours;
        }

        private UmaVertexNeighbours(
            int vertexCount, int[] groups, int groupCount,
            int[] groupOffsets, int[] groupNeighbours,
            int[] memberOffsets, int[] members)
        {
            VertexCount = vertexCount;
            _groups = groups;
            _groupOffsets = groupOffsets;
            _groupNeighbours = groupNeighbours;
            _memberOffsets = memberOffsets;
            _members = members;
            GroupCount = groupCount;
        }

        public int VertexCount { get; }

        /// <summary>Number of distinct positions; equal to <see cref="VertexCount" /> for an unwelded graph.</summary>
        public int GroupCount { get; }

        /// <summary>
        ///     Builds the graph over vertex INDICES. Correct only for a mesh whose triangles share vertices; use the
        ///     position overload for anything imported or decimated.
        /// </summary>
        public static UmaVertexNeighbours Build(int vertexCount, int[] triangles)
        {
            if (vertexCount <= 0) return new UmaVertexNeighbours(0, new int[1], System.Array.Empty<int>());
            if (triangles == null || triangles.Length < 3)
                return new UmaVertexNeighbours(vertexCount, null, null);

            var sets = new HashSet<int>[vertexCount];
            for (var i = 0; i < vertexCount; i++) sets[i] = new HashSet<int>(6);

            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                var a = triangles[t];
                var b = triangles[t + 1];
                var c = triangles[t + 2];

                if (a >= vertexCount || b >= vertexCount || c >= vertexCount) continue;

                sets[a].Add(b);
                sets[a].Add(c);
                sets[b].Add(a);
                sets[b].Add(c);
                sets[c].Add(a);
                sets[c].Add(b);
            }

            var offsets = new int[vertexCount + 1];
            for (var i = 0; i < vertexCount; i++) offsets[i + 1] = offsets[i] + sets[i].Count;

            var neighbours = new int[offsets[vertexCount]];
            for (var i = 0; i < vertexCount; i++)
            {
                var write = offsets[i];
                foreach (var other in sets[i]) neighbours[write++] = other;
            }

            return new UmaVertexNeighbours(vertexCount, offsets, neighbours);
        }

        /// <summary>
        ///     Builds the graph over vertex POSITIONS: two vertices closer than <paramref name="toleranceMetres" /> are
        ///     one node. This is the graph a garment that arrives split per UV corner needs - see the file header.
        /// </summary>
        public static UmaVertexNeighbours Build(
            int vertexCount, int[] triangles, Vector3[] positions,
            float toleranceMetres = UmaPositionGroups.DefaultToleranceMetres)
        {
            if (vertexCount <= 0 || positions == null || positions.Length < vertexCount)
                return Build(vertexCount, triangles);

            if (triangles == null || triangles.Length < 3)
                return new UmaVertexNeighbours(vertexCount, null, null);

            var groups = UmaPositionGroups.Build(positions, toleranceMetres, out var groupCount, out _);
            if (groupCount == vertexCount)
                return Build(vertexCount, triangles);

            var groupSets = new HashSet<int>[groupCount];
            for (var g = 0; g < groupCount; g++) groupSets[g] = new HashSet<int>(6);

            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                var ga = GroupOf(triangles[t], groups);
                var gb = GroupOf(triangles[t + 1], groups);
                var gc = GroupOf(triangles[t + 2], groups);

                Link(groupSets, ga, gb);
                Link(groupSets, gb, gc);
                Link(groupSets, gc, ga);
            }

            var groupOffsets = new int[groupCount + 1];
            for (var g = 0; g < groupCount; g++) groupOffsets[g + 1] = groupOffsets[g] + groupSets[g].Count;

            var groupNeighbours = new int[groupOffsets[groupCount]];
            for (var g = 0; g < groupCount; g++)
            {
                var write = groupOffsets[g];
                foreach (var other in groupSets[g]) groupNeighbours[write++] = other;
            }

            var memberCount = new int[groupCount];
            for (var v = 0; v < vertexCount; v++) memberCount[groups[v]]++;

            var memberOffsets = new int[groupCount + 1];
            for (var g = 0; g < groupCount; g++) memberOffsets[g + 1] = memberOffsets[g] + memberCount[g];

            var members = new int[memberOffsets[groupCount]];
            var cursor = new int[groupCount];
            for (var v = 0; v < vertexCount; v++)
            {
                var group = groups[v];
                members[memberOffsets[group] + cursor[group]++] = v;
            }

            return new UmaVertexNeighbours(
                vertexCount, groups, groupCount, groupOffsets, groupNeighbours, memberOffsets, members);
        }

        private static int GroupOf(int vertex, int[] groups) =>
            vertex >= 0 && vertex < groups.Length ? groups[vertex] : -1;

        private static void Link(HashSet<int>[] sets, int a, int b)
        {
            if (a < 0 || b < 0 || a == b) return;
            sets[a].Add(b);
            sets[b].Add(a);
        }

        /// <summary>
        ///     How many neighbours this FIELD vertex has, i.e. how many of them <see cref="NeighbourAt" /> can return.
        ///     <para>
        ///     A position-welded graph answers in VERTEX indices, because that is the array its callers hold - the
        ///     neighbours of a vertex are the positions adjacent to its own, addressed through one member each. One
        ///     member per position rather than every copy of it: a position is one point of cloth and its copies carry
        ///     the same value, so counting them would only weight a seam against the interior.
        ///     </para>
        ///     Before this branch existed the group constructor answered 0 for every vertex (it leaves
        ///     <c>_offsets</c> null), so a pass reading this accessor saw no neighbours at all and zeroed its field
        ///     instead of averaging - the ring pass was inert on every welded garment.
        /// </summary>
        public int CountOf(int vertex)
        {
            if (vertex < 0 || vertex >= VertexCount) return 0;
            if (_groups == null) return _offsets == null ? 0 : _offsets[vertex + 1] - _offsets[vertex];

            var group = _groups[vertex];
            return _groupOffsets[group + 1] - _groupOffsets[group];
        }

        public int NeighbourAt(int vertex, int index)
        {
            if (_groups == null) return _neighbours[_offsets[vertex] + index];

            var group = _groups[vertex];
            var neighbour = _groupNeighbours[_groupOffsets[group] + index];
            return _members[_memberOffsets[neighbour]];
        }

        /// <summary>
        ///     Blends a per-vertex vector field with the mean of its neighbours, in place. A vertex with no neighbours
        ///     keeps its value, so a stray component cannot pull its own value toward zero.
        ///     <para>
        ///     For a position-welded graph the field is averaged per position first, smoothed in position space, then
        ///     written back to every copy - so duplicates cannot separate no matter how the passes are weighted.
        ///     </para>
        /// </summary>
        public void Smooth(Vector3[] field, int passes, float selfWeight)
        {
            if (field == null || passes <= 0) return;

            if (_groups != null)
            {
                SmoothWelded(field, passes, selfWeight);
                return;
            }

            if (_offsets == null) return;

            var count = Mathf.Min(field.Length, VertexCount);
            var scratch = new Vector3[count];

            for (var pass = 0; pass < passes; pass++)
            {
                for (var v = 0; v < count; v++)
                {
                    var neighbours = CountOf(v);
                    if (neighbours == 0)
                    {
                        scratch[v] = field[v];
                        continue;
                    }

                    var sum = Vector3.zero;
                    for (var k = 0; k < neighbours; k++) sum += field[NeighbourAt(v, k)];

                    scratch[v] = field[v] * selfWeight + sum / neighbours * (1f - selfWeight);
                }

                System.Array.Copy(scratch, field, count);
            }
        }

        private void SmoothWelded(Vector3[] field, int passes, float selfWeight)
        {
            var count = Mathf.Min(field.Length, VertexCount);
            var current = new Vector3[GroupCount];
            var scratch = new Vector3[GroupCount];
            var population = new int[GroupCount];

            // One position, one value: the mean of its copies.
            for (var v = 0; v < count; v++)
            {
                var group = _groups[v];
                current[group] += field[v];
                population[group]++;
            }

            for (var g = 0; g < GroupCount; g++)
                if (population[g] > 1)
                    current[g] /= population[g];

            for (var pass = 0; pass < passes; pass++)
            {
                for (var g = 0; g < GroupCount; g++)
                {
                    var neighbours = _groupOffsets[g + 1] - _groupOffsets[g];
                    if (neighbours <= 0)
                    {
                        scratch[g] = current[g];
                        continue;
                    }

                    var sum = Vector3.zero;
                    for (var k = 0; k < neighbours; k++) sum += current[_groupNeighbours[_groupOffsets[g] + k]];

                    scratch[g] = current[g] * selfWeight + sum / neighbours * (1f - selfWeight);
                }

                System.Array.Copy(scratch, current, GroupCount);
            }

            for (var v = 0; v < count; v++) field[v] = current[_groups[v]];
        }
    }
}
#endif
