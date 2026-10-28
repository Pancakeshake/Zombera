using System.Collections.Generic;

namespace Zombera.World.Traffic
{
    // Orphan-lane gate: derives "lanes outside the largest directed-reachability set" from the strongly
    // connected components in O(V+E) instead of running a DFS from every lane (O(V*(V+E))).
    public sealed partial class TrafficLaneGraph
    {
        /// <summary>
        ///     Lanes outside the largest directed-reachability set. This is the Phase 1 gate: a healthy
        ///     city network has 0 orphans and near-100% reachability from any seed.
        /// </summary>
        public int CountOrphanLanes()
        {
            if (_orphanCount >= 0) return _orphanCount;
            if (_lanes.Length == 0)
            {
                _orphanCount = 0;
                return 0;
            }

            _orphanCount = CountLanesOutsideLargestReach();
            return _orphanCount;
        }

        /// <summary>
        ///     Copies the ids of the orphan lanes (outside the largest directed-reachability set) into
        ///     <paramref name="buffer" /> and returns how many were written. Diagnostic use (offline report);
        ///     the per-frame path never calls it.
        /// </summary>
        public int CopyOrphanLanes(int[] buffer)
        {
            if (buffer == null || buffer.Length == 0 || _lanes.Length == 0) return 0;

            var componentOf = BuildStronglyConnectedComponents(out var componentSizes);
            var condensation = new Condensation(_lanes, componentOf, componentSizes);
            var reachCounts = condensation.Counts();
            var largest = 0;
            for (var i = 0; i < reachCounts.Length; i++)
            {
                if (reachCounts[i] > largest) largest = reachCounts[i];
            }

            var count = 0;
            for (var laneId = 0; laneId < _lanes.Length && count < buffer.Length; laneId++)
            {
                if (reachCounts[componentOf[laneId]] >= largest) continue;
                buffer[count++] = laneId;
            }

            return count;
        }

        /// <summary>
        ///     Number of strongly connected components in the whole lane graph, in O(V+E). A city whose
        ///     lane graph is closed has exactly one; more means some lanes cannot be reached from others.
        /// </summary>
        public int CountStronglyConnectedComponents()
        {
            if (_lanes.Length == 0) return 0;
            BuildStronglyConnectedComponents(out var componentSizes);
            return componentSizes.Count;
        }

        /// <summary>Lane count of the largest strongly connected component, in O(V+E).</summary>
        public int LargestStronglyConnectedComponentLaneCount()
        {
            if (_lanes.Length == 0) return 0;
            BuildStronglyConnectedComponents(out var componentSizes);
            var largest = 0;
            for (var i = 0; i < componentSizes.Count; i++)
            {
                if (componentSizes[i] > largest) largest = componentSizes[i];
            }

            return largest;
        }

        /// <summary>True when every lane can reach every other lane (vacuously true for an empty graph).</summary>
        public bool IsStronglyConnected => _lanes.Length == 0 || CountStronglyConnectedComponents() == 1;

        /// <summary>
        ///     Strongly connected component id per lane, plus one entry per component for its lane count.
        ///     Diagnostic use (offline report and tests); the per-frame path never calls it.
        /// </summary>
        public int[] CopyStronglyConnectedComponents(out int[] componentSizes)
        {
            if (_lanes.Length == 0)
            {
                componentSizes = System.Array.Empty<int>();
                return System.Array.Empty<int>();
            }

            var componentOf = BuildStronglyConnectedComponents(out var sizes);
            componentSizes = sizes.ToArray();
            return componentOf;
        }

        /// <summary>
        ///     Same answer as a DFS from every seed: a seed reaches exactly its own strongly connected
        ///     component plus every component reachable from it in the condensation DAG, so the largest
        ///     set is found by one component pass instead of one traversal per lane.
        /// </summary>
        private int CountLanesOutsideLargestReach()
        {
            var componentOf = BuildStronglyConnectedComponents(out var componentSizes);
            var condensation = new Condensation(_lanes, componentOf, componentSizes);
            var reachCounts = condensation.Counts();
            var largest = 0;
            for (var i = 0; i < reachCounts.Length; i++)
            {
                if (reachCounts[i] > largest) largest = reachCounts[i];
            }

            return _lanes.Length - largest;
        }

        /// <summary>
        ///     Iterative Kosaraju: a finish-order DFS over the forward graph, then a DFS over the reverse
        ///     graph in decreasing finish order. Components are discovered in topological order, so every
        ///     condensation edge points from a lower to a higher component id.
        /// </summary>
        private int[] BuildStronglyConnectedComponents(out List<int> componentSizes)
        {
            var laneCount = _lanes.Length;
            var finishOrder = ComputeFinishOrder();
            BuildReverseAdjacency(out var reverseStart, out var reverseTargets);

            var componentOf = new int[laneCount];
            for (var i = 0; i < laneCount; i++) componentOf[i] = -1;
            componentSizes = new List<int>();
            var stack = new int[laneCount];
            for (var i = laneCount - 1; i >= 0; i--)
            {
                var start = finishOrder[i];
                if (componentOf[start] >= 0) continue;
                var component = componentSizes.Count;
                var size = 0;
                var top = 0;
                stack[0] = start;
                componentOf[start] = component;
                while (top >= 0)
                {
                    var laneId = stack[top--];
                    size++;
                    for (var e = reverseStart[laneId]; e < reverseStart[laneId + 1]; e++)
                    {
                        var next = reverseTargets[e];
                        if (componentOf[next] >= 0) continue;
                        componentOf[next] = component;
                        stack[++top] = next;
                    }
                }

                componentSizes.Add(size);
            }

            return componentOf;
        }

        /// <summary>Post-order of a depth-first walk over every lane, using an explicit stack (no recursion).</summary>
        private int[] ComputeFinishOrder()
        {
            var laneCount = _lanes.Length;
            var visited = new bool[laneCount];
            var order = new int[laneCount];
            var stackNode = new int[laneCount];
            var stackEdge = new int[laneCount];
            var orderCount = 0;
            for (var start = 0; start < laneCount; start++)
            {
                if (visited[start]) continue;
                var top = 0;
                stackNode[0] = start;
                stackEdge[0] = 0;
                visited[start] = true;
                while (top >= 0)
                {
                    var laneId = stackNode[top];
                    var successors = _lanes[laneId].Successors;
                    var edge = stackEdge[top];
                    if (edge < successors.Count)
                    {
                        stackEdge[top] = edge + 1;
                        var next = successors[edge].LaneId;
                        if (!IsValidLane(next) || visited[next]) continue;
                        visited[next] = true;
                        stackNode[++top] = next;
                        stackEdge[top] = 0;
                        continue;
                    }

                    order[orderCount++] = laneId;
                    top--;
                }
            }

            return order;
        }

        /// <summary>Reverse graph in compressed adjacency form, so the second Kosaraju pass allocates nothing per lane.</summary>
        private void BuildReverseAdjacency(out int[] reverseStart, out int[] reverseTargets)
        {
            var laneCount = _lanes.Length;
            reverseStart = new int[laneCount + 1];
            for (var laneId = 0; laneId < laneCount; laneId++)
            {
                var successors = _lanes[laneId].Successors;
                for (var i = 0; i < successors.Count; i++)
                {
                    var next = successors[i].LaneId;
                    if (IsValidLane(next)) reverseStart[next + 1]++;
                }
            }

            for (var i = 0; i < laneCount; i++) reverseStart[i + 1] += reverseStart[i];

            reverseTargets = new int[reverseStart[laneCount]];
            var cursor = new int[laneCount];
            for (var laneId = 0; laneId < laneCount; laneId++)
            {
                var successors = _lanes[laneId].Successors;
                for (var i = 0; i < successors.Count; i++)
                {
                    var next = successors[i].LaneId;
                    if (!IsValidLane(next)) continue;
                    reverseTargets[reverseStart[next] + cursor[next]++] = laneId;
                }
            }
        }

        /// <summary>
        ///     Weighted descendant closure of the condensation DAG. Each component owns a contiguous range
        ///     of lane bits, so a reachable set is a bitset and its count is one popcount; sinks need no
        ///     bitset because their set is their own range.
        /// </summary>
        private sealed class Condensation
        {
            private readonly TrafficLane[] _lanes;
            private readonly int[] _componentOf;
            private readonly List<int> _sizes;
            private readonly int[] _componentStart;
            private readonly int[] _outStart;
            private readonly int[] _outTargets;
            private readonly ulong[][] _reach;
            private readonly int _words;

            public Condensation(TrafficLane[] lanes, int[] componentOf, List<int> sizes)
            {
                _lanes = lanes;
                _componentOf = componentOf;
                _sizes = sizes;
                var componentCount = sizes.Count;
                _words = (lanes.Length + 63) >> 6;
                _componentStart = new int[componentCount];
                for (var i = 1; i < componentCount; i++)
                    _componentStart[i] = _componentStart[i - 1] + sizes[i - 1];

                _outStart = new int[componentCount + 1];
                CountCondensationEdges();
                for (var i = 0; i < componentCount; i++) _outStart[i + 1] += _outStart[i];
                _outTargets = new int[_outStart[componentCount]];
                FillCondensationEdges();
                _reach = new ulong[componentCount][];
            }

            public int[] Counts()
            {
                var counts = new int[_sizes.Count];
                for (var component = _sizes.Count - 1; component >= 0; component--)
                    counts[component] = CountReach(component);
                return counts;
            }

            private void CountCondensationEdges()
            {
                for (var laneId = 0; laneId < _lanes.Length; laneId++)
                {
                    var from = _componentOf[laneId];
                    var successors = _lanes[laneId].Successors;
                    for (var i = 0; i < successors.Count; i++)
                    {
                        if (!TryResolveComponent(successors[i].LaneId, from, out _)) continue;
                        _outStart[from + 1]++;
                    }
                }
            }

            private void FillCondensationEdges()
            {
                var cursor = new int[_sizes.Count];
                for (var laneId = 0; laneId < _lanes.Length; laneId++)
                {
                    var from = _componentOf[laneId];
                    var successors = _lanes[laneId].Successors;
                    for (var i = 0; i < successors.Count; i++)
                    {
                        if (!TryResolveComponent(successors[i].LaneId, from, out var to)) continue;
                        _outTargets[_outStart[from] + cursor[from]++] = to;
                    }
                }
            }

            private bool TryResolveComponent(int laneId, int from, out int to)
            {
                to = from;
                if (laneId < 0 || laneId >= _componentOf.Length) return false;
                to = _componentOf[laneId];
                return to != from;
            }

            private int CountReach(int component)
            {
                var start = _outStart[component];
                var end = _outStart[component + 1];
                if (start == end) return _sizes[component];

                var bits = new ulong[_words];
                SetRange(bits, _componentStart[component], _sizes[component]);
                for (var e = start; e < end; e++)
                {
                    var child = _outTargets[e];
                    var childBits = _reach[child];
                    if (childBits == null)
                    {
                        SetRange(bits, _componentStart[child], _sizes[child]);
                        continue;
                    }

                    for (var word = 0; word < _words; word++) bits[word] |= childBits[word];
                }

                _reach[component] = bits;
                return PopCount(bits);
            }

            private static void SetRange(ulong[] bits, int start, int count)
            {
                var end = start + count;
                for (var bit = start; bit < end; bit++) bits[bit >> 6] |= 1UL << (bit & 63);
            }

            private static int PopCount(ulong[] bits)
            {
                var total = 0;
                for (var i = 0; i < bits.Length; i++) total += PopCount(bits[i]);
                return total;
            }

            private static int PopCount(ulong value)
            {
                value -= (value >> 1) & 0x5555555555555555UL;
                value = (value & 0x3333333333333333UL) + ((value >> 2) & 0x3333333333333333UL);
                value = (value + (value >> 4)) & 0x0F0F0F0F0F0F0F0FUL;
                return (int)((value * 0x0101010101010101UL) >> 56);
            }
        }
    }
}
