// ZnmNavQuery.cs — Pure INavQuery implementation (A* over ZNM2 triangle adjacency + Simple Stupid Funnel
// string-pulling + triangle raycast) plus Gate G6 nav-parity evaluator inside Zombera.Sim.

using System;
using System.Collections.Generic;

namespace Zombera.Sim.Nav
{
    public sealed class ZnmNavQuery : INavQuery
    {
        private readonly ZnmNavMesh _mesh;
        private readonly int _maxExpandedNodes;

        public ZnmNavQuery(ZnmNavMesh mesh, int maxExpandedNodes = 4096)
        {
            _mesh = mesh;
            _maxExpandedNodes = maxExpandedNodes > 32 ? maxExpandedNodes : 4096;
        }

        public ZnmNavMesh Mesh => _mesh;

        public bool TrySample(SimVec3 pos, float radius, int areaMask, out SimVec3 sampled)
        {
            sampled = pos;
            if (_mesh == null || _mesh.TriangleCount == 0) return false;
            return _mesh.FindTriangleNear(pos, radius, areaMask, out sampled) >= 0;
        }

        public bool TryPath(SimVec3 from, SimVec3 to, int areaMask, List<SimVec3> corners)
        {
            if (corners == null) return false;
            corners.Clear();
            if (_mesh == null || _mesh.TriangleCount == 0) return false;

            var startTri = _mesh.FindTriangleNear(from, 8f, areaMask, out var startPt);
            var endTri = _mesh.FindTriangleNear(to, 8f, areaMask, out var endPt);
            if (startTri < 0 || endTri < 0) return false;

            if (startTri == endTri)
            {
                corners.Add(startPt);
                corners.Add(endPt);
                return true;
            }

            var corridor = RunAStar(startTri, endTri, endPt, areaMask);
            if (corridor == null || corridor.Count == 0) return false;

            FunnelCorridor(startPt, endPt, corridor, corners);
            return corners.Count >= 2;
        }

        public float PathLength(SimVec3 from, SimVec3 to, int areaMask)
        {
            var corners = new List<SimVec3>(16);
            if (!TryPath(from, to, areaMask, corners)) return -1f;
            var total = 0f;
            for (var i = 1; i < corners.Count; i++)
                total += SimVec3.DistanceXZ(corners[i - 1], corners[i]);
            return total;
        }

        public bool Raycast(SimVec3 from, SimVec3 to, int areaMask, out SimVec3 hitPos)
        {
            hitPos = to;
            if (_mesh == null || _mesh.TriangleCount == 0) return true;
            var dist = SimVec3.DistanceXZ(from, to);
            var steps = SimMath.Clamp(SimMath.CeilToInt(dist / 1.5f), 1, 128);
            for (var i = 1; i <= steps; i++)
            {
                var t = (float)i / steps;
                var p = SimVec3.Lerp(from, to, t);
                if (_mesh.FindTriangleNear(p, 0.35f, areaMask, out _) < 0)
                {
                    hitPos = SimVec3.Lerp(from, to, (float)(i - 1) / steps);
                    return true;
                }
            }
            return false;
        }

        private List<int> RunAStar(int startTri, int goalTri, SimVec3 goalPt, int areaMask)
        {
            var gScore = new Dictionary<int, float>(128) { [startTri] = 0f };
            var cameFrom = new Dictionary<int, int>(128);
            var closed = new HashSet<int>();
            var heap = new List<(int Tri, float F)>(128);
            HeapPush(heap, startTri, SimVec3.DistanceXZ(_mesh.GetTriangle(startTri).Centroid, goalPt));

            var expanded = 0;
            while (heap.Count > 0 && expanded < _maxExpandedNodes)
            {
                var current = HeapPop(heap).Tri;
                if (current == goalTri) return Reconstruct(cameFrom, goalTri);
                if (!closed.Add(current)) continue;
                expanded++;

                var curCenter = _mesh.GetTriangle(current).Centroid;
                var curG = gScore[current];
                for (var e = 0; e < 3; e++)
                {
                    var next = _mesh.GetNeighbor(current, e);
                    if (next < 0 || closed.Contains(next)) continue;
                    var nextTri = _mesh.GetTriangle(next);
                    if ((areaMask & (1 << nextTri.Area)) == 0) continue;

                    var tentativeG = curG + SimVec3.DistanceXZ(curCenter, nextTri.Centroid);
                    if (gScore.TryGetValue(next, out var prevG) && tentativeG >= prevG) continue;

                    cameFrom[next] = current;
                    gScore[next] = tentativeG;
                    var f = tentativeG + SimVec3.DistanceXZ(nextTri.Centroid, goalPt);
                    HeapPush(heap, next, f);
                }
            }
            return null;
        }

        private static List<int> Reconstruct(Dictionary<int, int> cameFrom, int current)
        {
            var path = new List<int>(32) { current };
            while (cameFrom.TryGetValue(current, out var prev))
            {
                current = prev;
                path.Add(current);
            }
            path.Reverse();
            return path;
        }

        private void FunnelCorridor(SimVec3 startPt, SimVec3 endPt, List<int> corridor, List<SimVec3> output)
        {
            var lefts = new List<SimVec3>(corridor.Count + 2) { startPt };
            var rights = new List<SimVec3>(corridor.Count + 2) { startPt };

            for (var i = 0; i < corridor.Count - 1; i++)
            {
                _mesh.FindSharedPortal(corridor[i], corridor[i + 1], out var a, out var b);
                var c0 = _mesh.GetTriangle(corridor[i]).Centroid;
                var c1 = _mesh.GetTriangle(corridor[i + 1]).Centroid;
                if (TriArea2(c0, a, c1) < 0f)
                {
                    lefts.Add(a);
                    rights.Add(b);
                }
                else
                {
                    lefts.Add(b);
                    rights.Add(a);
                }
            }
            lefts.Add(endPt);
            rights.Add(endPt);

            output.Add(startPt);
            var apex = startPt;
            var portalLeft = startPt;
            var portalRight = startPt;
            var apexIdx = 0;
            var leftIdx = 0;
            var rightIdx = 0;

            for (var i = 1; i < lefts.Count; i++)
            {
                var left = lefts[i];
                var right = rights[i];

                if (TriArea2(apex, portalRight, right) >= 0f)
                {
                    if (SameXZ(apex, portalRight) || TriArea2(apex, portalLeft, right) < 0f)
                    {
                        portalRight = right;
                        rightIdx = i;
                    }
                    else
                    {
                        output.Add(portalLeft);
                        apex = portalLeft;
                        apexIdx = leftIdx;
                        portalLeft = apex;
                        portalRight = apex;
                        leftIdx = apexIdx;
                        rightIdx = apexIdx;
                        i = apexIdx;
                        continue;
                    }
                }

                if (TriArea2(apex, portalLeft, left) <= 0f)
                {
                    if (SameXZ(apex, portalLeft) || TriArea2(apex, portalRight, left) > 0f)
                    {
                        portalLeft = left;
                        leftIdx = i;
                    }
                    else
                    {
                        output.Add(portalRight);
                        apex = portalRight;
                        apexIdx = rightIdx;
                        portalLeft = apex;
                        portalRight = apex;
                        leftIdx = apexIdx;
                        rightIdx = apexIdx;
                        i = apexIdx;
                    }
                }
            }

            if (output.Count == 0 || !SameXZ(output[output.Count - 1], endPt))
                output.Add(endPt);
        }

        private static float TriArea2(SimVec3 a, SimVec3 b, SimVec3 c) =>
            (b.x - a.x) * (c.z - a.z) - (b.z - a.z) * (c.x - a.x);

        private static bool SameXZ(SimVec3 a, SimVec3 b) =>
            SimVec3.SqrDistanceXZ(a, b) < 1e-6f;

        private static void HeapPush(List<(int Tri, float F)> heap, int tri, float f)
        {
            heap.Add((tri, f));
            var i = heap.Count - 1;
            while (i > 0)
            {
                var parent = (i - 1) >> 1;
                if (heap[parent].F <= heap[i].F) break;
                var tmp = heap[parent];
                heap[parent] = heap[i];
                heap[i] = tmp;
                i = parent;
            }
        }

        private static (int Tri, float F) HeapPop(List<(int Tri, float F)> heap)
        {
            var top = heap[0];
            var last = heap.Count - 1;
            heap[0] = heap[last];
            heap.RemoveAt(last);
            var i = 0;
            while (true)
            {
                var left = i * 2 + 1;
                var right = left + 1;
                var smallest = i;
                if (left < heap.Count && heap[left].F < heap[smallest].F) smallest = left;
                if (right < heap.Count && heap[right].F < heap[smallest].F) smallest = right;
                if (smallest == i) break;
                var tmp = heap[i];
                heap[i] = heap[smallest];
                heap[smallest] = tmp;
                i = smallest;
            }
            return top;
        }
    }

    /// <summary>Gate G6 agreement metrics between two INavQuery implementations (e.g., Unity NavMesh vs ZnmNavQuery).</summary>
    public readonly struct NavParityReport
    {
        public readonly int TotalPairs;
        public readonly int BothFound;
        public readonly int ReachabilityMatches;
        public readonly float MaxLengthErrorRatio;
        public readonly float MeanLengthErrorRatio;
        public readonly bool Passed;

        public NavParityReport(int totalPairs, int bothFound, int reachabilityMatches,
            float maxLengthErrorRatio, float meanLengthErrorRatio, bool passed)
        {
            TotalPairs = totalPairs;
            BothFound = bothFound;
            ReachabilityMatches = reachabilityMatches;
            MaxLengthErrorRatio = maxLengthErrorRatio;
            MeanLengthErrorRatio = meanLengthErrorRatio;
            Passed = passed;
        }
    }

    public static class NavParityEvaluator
    {
        public static NavParityReport Evaluate(
            INavQuery referenceNav,
            INavQuery candidateNav,
            IReadOnlyList<(SimVec3 From, SimVec3 To)> pairs,
            int areaMask = -1,
            float maxAllowedRatioError = 0.15f)
        {
            if (pairs == null || pairs.Count == 0)
                return new NavParityReport(0, 0, 0, 0f, 0f, true);

            var both = 0;
            var reachMatch = 0;
            var maxErr = 0f;
            var sumErr = 0f;

            for (var i = 0; i < pairs.Count; i++)
            {
                var p = pairs[i];
                var lenA = referenceNav.PathLength(p.From, p.To, areaMask);
                var lenB = candidateNav.PathLength(p.From, p.To, areaMask);
                var okA = lenA >= 0f;
                var okB = lenB >= 0f;
                if (okA == okB) reachMatch++;
                if (!okA || !okB) continue;

                both++;
                var denom = SimMath.Max(1f, lenA);
                var err = SimMath.Abs(lenA - lenB) / denom;
                sumErr += err;
                if (err > maxErr) maxErr = err;
            }

            var meanErr = both > 0 ? sumErr / both : 0f;
            var reachRate = (float)reachMatch / pairs.Count;
            var passed = reachRate >= 0.90f && meanErr <= maxAllowedRatioError;
            return new NavParityReport(pairs.Count, both, reachMatch, maxErr, meanErr, passed);
        }
    }
}
