using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    // Joins fence segments whose quantised (millimetre) endpoints touch into one polyline per run.
    public static class CityFenceRunJoiner
    {
        public const float StraightDot = -0.985f;

        public readonly struct FenceChainLink
        {
            public readonly int Segment;
            public readonly bool Reversed;

            public FenceChainLink(int segment, bool reversed)
            {
                Segment = segment;
                Reversed = reversed;
            }
        }

        public static List<List<FenceChainLink>> Join(
            IReadOnlyList<Vector2> starts, IReadOnlyList<Vector2> ends)
        {
            var count = starts.Count;
            if (ends.Count != count)
                throw new ArgumentException("starts and ends must have the same length", nameof(ends));

            var partner = BuildPartner(starts, ends, count);
            var visited = new bool[count];
            var chains = new List<List<FenceChainLink>>();

            for (var s = 0; s < count; s++)
            {
                if (visited[s])
                    continue;
                if (partner[s * 2] == -1)
                    chains.Add(Walk(s, false, partner, visited));
                else if (partner[s * 2 + 1] == -1)
                    chains.Add(Walk(s, true, partner, visited));
            }

            for (var s = 0; s < count; s++)
            {
                if (!visited[s])
                    chains.Add(Walk(s, false, partner, visited));
            }

            return chains;
        }

        private static List<FenceChainLink> Walk(int segment, bool reversed, int[] partner, bool[] visited)
        {
            var chain = new List<FenceChainLink>();
            while (segment >= 0 && !visited[segment])
            {
                visited[segment] = true;
                chain.Add(new FenceChainLink(segment, reversed));
                var exit = reversed ? 0 : 1;
                var next = partner[segment * 2 + exit];
                if (next < 0)
                    break;
                segment = next >> 1;
                reversed = (next & 1) != 0;
            }

            return chain;
        }

        // End ids are 2*i (start) and 2*i+1 (end); each node's ends stay in ascending id order.
        private static int[] BuildPartner(
            IReadOnlyList<Vector2> starts, IReadOnlyList<Vector2> ends, int count)
        {
            var nodes = new Dictionary<long, List<int>>();
            for (var i = 0; i < count; i++)
            {
                AddNodeEnd(nodes, starts[i], i * 2);
                AddNodeEnd(nodes, ends[i], i * 2 + 1);
            }

            var partner = new int[count * 2];
            for (var e = 0; e < partner.Length; e++)
                partner[e] = -1;

            // Nodes are disjoint, so pairing does not depend on dictionary order.
            foreach (var nodeEnds in nodes.Values)
                PairNodeEnds(starts, ends, nodeEnds, partner);
            return partner;
        }

        private static void AddNodeEnd(Dictionary<long, List<int>> nodes, Vector2 point, int end)
        {
            var key = NodeKey(point);
            if (!nodes.TryGetValue(key, out var list))
            {
                list = new List<int>();
                nodes.Add(key, list);
            }

            list.Add(end);
        }

        private static long NodeKey(Vector2 point) =>
            ((long)Mathf.RoundToInt(point.x * 1000f) << 32) ^ (uint)Mathf.RoundToInt(point.y * 1000f);

        private static void PairNodeEnds(
            IReadOnlyList<Vector2> starts, IReadOnlyList<Vector2> ends, List<int> nodeEnds, int[] partner)
        {
            if (nodeEnds.Count == 2)
            {
                partner[nodeEnds[0]] = nodeEnds[1];
                partner[nodeEnds[1]] = nodeEnds[0];
                return;
            }

            if (nodeEnds.Count < 3)
                return;

            var candidates = new List<(float Dot, int A, int B)>();
            for (var a = 0; a < nodeEnds.Count; a++)
            {
                for (var b = a + 1; b < nodeEnds.Count; b++)
                    AddStraightCandidate(starts, ends, nodeEnds[a], nodeEnds[b], candidates);
            }

            candidates.Sort(CompareStraightCandidate);
            for (var c = 0; c < candidates.Count; c++)
            {
                var candidate = candidates[c];
                if (partner[candidate.A] != -1 || partner[candidate.B] != -1)
                    continue;
                partner[candidate.A] = candidate.B;
                partner[candidate.B] = candidate.A;
            }
        }

        private static void AddStraightCandidate(
            IReadOnlyList<Vector2> starts, IReadOnlyList<Vector2> ends, int a, int b,
            List<(float Dot, int A, int B)> candidates)
        {
            if (!TryEndDirection(starts, ends, a, out var dirA) ||
                !TryEndDirection(starts, ends, b, out var dirB))
                return;

            var dot = Vector2.Dot(dirA, dirB);
            if (dot < StraightDot)
                candidates.Add((dot, a, b));
        }

        // Direction from the node end's point to the segment's other end; zero length has none.
        private static bool TryEndDirection(
            IReadOnlyList<Vector2> starts, IReadOnlyList<Vector2> ends, int end, out Vector2 direction)
        {
            var segment = end >> 1;
            var atStart = (end & 1) == 0;
            var from = atStart ? starts[segment] : ends[segment];
            var to = atStart ? ends[segment] : starts[segment];
            direction = to - from;
            var magnitude = direction.magnitude;
            if (magnitude <= Mathf.Epsilon)
                return false;

            direction /= magnitude;
            return true;
        }

        private static int CompareStraightCandidate((float Dot, int A, int B) a, (float Dot, int A, int B) b)
        {
            var compare = a.Dot.CompareTo(b.Dot);
            if (compare != 0)
                return compare;
            compare = a.A.CompareTo(b.A);
            return compare != 0 ? compare : a.B.CompareTo(b.B);
        }
    }
}
