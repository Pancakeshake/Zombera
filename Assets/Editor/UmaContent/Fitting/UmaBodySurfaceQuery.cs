#if UNITY_EDITOR
// UmaBodySurfaceQuery.cs
// Nearest-point-on-the-body queries against an assembled UmaBodyReference: distance, the surface point, the
// triangle hit, barycentric coordinates, and a SIGNED distance so "inside the body" is distinguishable from
// "outside" rather than merely "far from".
//
// WHY THIS IS THE FOUNDATION OF PHASE 2. Three separate things need it and all three are wrong without it:
//  * the similarity fit is scored by the distance from garment vertices to the body surface (p90, not mean -
//    a mean hides a garment that is right on average and wrong at the collar);
//  * clearance is a SIGNED projection, which needs to know which side of the surface a point is on;
//  * weighting needs the body surface point to read a weight from.
//
// THE SIGN COMES FROM AN ANGLE-WEIGHTED PSEUDONORMAL, NOT THE FACE NORMAL. The nearest triangle's own normal
// is discontinuous across the medial axis - exactly the armpit and between-the-legs cases - so it reports a
// coin-flip sign wherever it matters most. Barentzen & Aanaes' pseudonormal is continuous there: the face
// normal INSIDE a triangle, the sum of the two adjacent face normals on an edge, and the angle-weighted sum of
// all incident faces at a vertex. That is what this file builds.
//
// THE GRID IS UNIFORM RATHER THAN A BVH, deliberately: the body is a closed ~11k-triangle shell inside a known
// 1.6 x 0.4 x 2.0 m box, which is the case a uniform grid handles well and a tree does not pay for. Queries
// expand ring by ring and stop as soon as the ring cannot beat the best distance found - so the cost does not
// grow with triangle count the way a linear scan does.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Where a query point sits relative to the body surface.</summary>
    public readonly struct BodySurfaceHit
    {
        public BodySurfaceHit(Vector3 point, Vector3 normal, float distance, int triangle, float signedDistance)
        {
            Point = point;
            Normal = normal;
            Distance = distance;
            Triangle = triangle;
            SignedDistance = signedDistance;
        }

        /// <summary>Closest point ON the body surface.</summary>
        public Vector3 Point { get; }

        /// <summary>Pseudonormal of the body at <see cref="Point" />. Points OUT of the body.</summary>
        public Vector3 Normal { get; }

        /// <summary>Unsigned distance from the query point to <see cref="Point" />, in metres.</summary>
        public float Distance { get; }

        /// <summary>Index of the triangle that was hit, into the body's triangle array (x3).</summary>
        public int Triangle { get; }

        /// <summary>Negative when the query point is INSIDE the body.</summary>
        public float SignedDistance { get; }
    }

    public sealed class UmaBodySurfaceQuery
    {
        /// <summary>
        ///     Average triangles per cell the grid is sized for.
        ///     <para>
        ///     MEASURED, AND SMALLER IS MUCH FASTER. At 4 triangles per cell the cell edge was ~67 mm, so the ring walk's
        ///     answer came from roughly 550 point-to-triangle tests: 476,214 queries - 78% of them from the relax and chord
        ///     passes - cost 52 seconds, i.e. ~110 us each, and the tests were the cost rather than the dictionary. The
        ///     number of CELLS visited barely changes in this regime because the ring loop is bounded by the best distance
        ///     found, so shrinking the cell mostly removes triangles from each cell instead of adding visits.
        ///     </para>
        /// </summary>
        private const float TargetTrianglesPerCell = 0.15f;

        /// <summary>Cap on ring expansion, so a far-away point cannot turn into an unbounded scan.</summary>
        private const int MaxRing = 64;

        private readonly Vector3[] _vertices;
        private readonly int[] _triangles;
        private readonly Dictionary<long, int[]> _cells;
        private readonly float _cellSize;
        private readonly Vector3 _origin;
        private readonly int _dimX, _dimY, _dimZ;
        private readonly Vector3 _gridMin, _gridMax;

        /// <summary>How many cells outside the grid a point may sit before the ring walk is abandoned for a scan.</summary>
        private const int FallbackMarginCells = 3;

        // Per-triangle pseudonormal cache, filled lazily: most queries touch few triangles.
        private readonly Vector3[] _faceNormals;
        private readonly Vector3[] _vertexPseudoNormals;
        private readonly Dictionary<long, Vector3> _edgePseudoNormals = new();

        private UmaBodySurfaceQuery(Vector3[] vertices, int[] triangles, Bounds bounds)
        {
            _vertices = vertices;
            _triangles = triangles;

            var size = bounds.size;

            var triangleCount = Mathf.Max(1, _triangles.Length / 3);
            // Cell size from the volume needed for the target occupancy, clamped so a degenerate body cannot
            // produce thousands of empty cells.
            var volume = Mathf.Max(0.05f, size.x * size.y * size.z);
            var targetCellVolume = volume * TargetTrianglesPerCell / triangleCount;
            _cellSize = Mathf.Clamp(Mathf.Pow(targetCellVolume, 1f / 3f), 0.01f, 0.5f);

            _origin = bounds.min - Vector3.one * _cellSize;
            _dimX = Mathf.Max(1, Mathf.CeilToInt((size.x + 2f * _cellSize) / _cellSize));
            _dimY = Mathf.Max(1, Mathf.CeilToInt((size.y + 2f * _cellSize) / _cellSize));
            _dimZ = Mathf.Max(1, Mathf.CeilToInt((size.z + 2f * _cellSize) / _cellSize));

            _cells = new Dictionary<long, int[]>(triangleCount);
            _faceNormals = new Vector3[triangleCount];
            _vertexPseudoNormals = new Vector3[_vertices.Length];

            _gridMin = _origin;
            _gridMax = _origin + new Vector3(_dimX, _dimY, _dimZ) * _cellSize;

            BucketTriangles();
            BuildPseudonormals();
        }

        public static UmaBodySurfaceQuery Build(UmaBodyReference body) =>
            body == null ? null : new UmaBodySurfaceQuery(body.Vertices, body.Triangles, body.Bounds);

        /// <summary>
        ///     Query counters, off by default. Every pass in the fit answers its question through <see cref="TryClosest" />
        ///     a few thousand times, so "the fit takes 52 s" says nothing about whether the cost is the query or the
        ///     neighbour graphs and relax sweeps around it. Measuring the query layer directly is what separates those.
        /// </summary>
        public static bool ProfileQueries;

        public static long Queries;
        public static long QueryTicks;

        public static void ResetProfile()
        {
            Queries = 0;
            QueryTicks = 0;
        }

        /// <summary>Milliseconds spent inside <see cref="TryClosest" /> since <see cref="ResetProfile" />.</summary>
        public static double ProfileMilliseconds => QueryTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        /// <summary>
        ///     The same nearest-point query over ANY triangle set. Added for the acceptance gate, which needs to ask
        ///     "how far is the nearest cloth point, and which way does the cloth face there" - a question about
        ///     triangles, not about vertices, so it cannot be answered by comparing against a vertex list without
        ///     assuming the cloth's vertex spacing.
        /// </summary>
        public static UmaBodySurfaceQuery Build(Vector3[] vertices, int[] triangles, Bounds bounds) =>
            vertices == null || vertices.Length == 0 || triangles == null || triangles.Length < 3
                ? null
                : new UmaBodySurfaceQuery(vertices, triangles, bounds);

        public float CellSize => _cellSize;

        /// <summary>
        ///     Signed distance recorded for a point this query could not resolve at all. "The query found nothing"
        ///     means the point was never measured - a degenerate triangle set, or a ring walk that ran out before
        ///     touching the body - so it must not read as clearance. It is recorded as penetrating, one full metre
        ///     inside, which is past every tolerance in the acceptance gate.
        /// </summary>
        public const float UnresolvedSignedDistanceMetres = -1f;

        /// <summary>
        ///     The nearest-surface answer for a point whose distance MUST be measured. <see cref="TryClosest" /> can
        ///     fail, and an empty answer is an UNMEASURED point rather than a point clear of the body, so the failure
        ///     is substituted with a hit that records penetration at <see cref="UnresolvedSignedDistanceMetres" />.
        ///     Both consumers read the answer through here - the fit, which reports <c>InsideAfter</c> and
        ///     <c>ResidualRmsAfter</c>, and the acceptance gate's nearest pass - so the same empty result cannot be
        ///     "clear" to one and "penetrating" to the other.
        /// </summary>
        public BodySurfaceHit ClosestOrUnresolved(Vector3 point)
        {
            if (TryClosest(point, out var hit)) return hit;
            return new BodySurfaceHit(point, Vector3.zero, 0f, -1, UnresolvedSignedDistanceMetres);
        }

        /// <summary>
        ///     Finds the closest point on the body. Expands ring by ring and stops when the next ring cannot beat
        ///     the best hit, so a point far outside the body costs more than one inside it but stays bounded.
        /// </summary>
        public bool TryClosest(Vector3 point, out BodySurfaceHit hit)
        {
            hit = default;

            if (_vertices == null || _vertices.Length == 0 || _triangles.Length < 3)
                return false;

            if (ProfileQueries)
            {
                var started = System.Diagnostics.Stopwatch.GetTimestamp();
                var ok = Closest(point, out hit);
                QueryTicks += System.Diagnostics.Stopwatch.GetTimestamp() - started;
                Queries++;
                return ok;
            }

            return Closest(point, out hit);
        }

        /// <summary>
        ///     The ring walk itself. Split from <see cref="TryClosest" /> so the query counters do not put a branch in the
        ///     middle of the hot loop, and so the walk can be reached without them.
        /// </summary>
        private bool Closest(Vector3 point, out BodySurfaceHit hit)
        {
            hit = default;

            // Far outside the grid the ring walk is the wrong tool: it clamps the start cell to the boundary and then
            // walks outwards at O(r^3) per ring. Scan the triangles once instead.
            if (OutsideGrid(point, FallbackMarginCells))
            {
                ClosestByScan(point, out var scanned, out var scannedPoint, out var scannedDistanceSq);
                if (scanned < 0) return false;

                var scannedNormal = PseudonormalAt(scanned, scannedPoint);
                var scannedDistance = Mathf.Sqrt(Mathf.Max(0f, scannedDistanceSq));
                var scannedSigned =
                    Vector3.Dot(point - scannedPoint, scannedNormal) < 0f ? -scannedDistance : scannedDistance;

                hit = new BodySurfaceHit(scannedPoint, scannedNormal, scannedDistance, scanned, scannedSigned);
                return true;
            }

            var cx = CellCoord(point.x - _origin.x, _dimX);
            var cy = CellCoord(point.y - _origin.y, _dimY);
            var cz = CellCoord(point.z - _origin.z, _dimZ);

            var bestDistanceSq = float.MaxValue;
            var bestTriangle = -1;
            var bestPoint = Vector3.zero;

            for (var ring = 0; ring <= MaxRing; ring++)
            {
                // A ring at radius r is at least (r-1)*cellSize away, so once that exceeds the best distance
                // found there is nothing left that can improve it.
                if (bestTriangle >= 0 &&
                    (ring - 1) * _cellSize > Mathf.Sqrt(bestDistanceSq) + _cellSize)
                    break;

                var touchedAny = false;
                for (var dx = -ring; dx <= ring; dx++)
                for (var dy = -ring; dy <= ring; dy++)
                for (var dz = -ring; dz <= ring; dz++)
                {
                    // Shell only: the interior was covered by smaller rings.
                    if (ring > 0 && Mathf.Abs(dx) != ring && Mathf.Abs(dy) != ring && Mathf.Abs(dz) != ring)
                        continue;

                    var x = cx + dx;
                    var y = cy + dy;
                    var z = cz + dz;
                    if (x < 0 || y < 0 || z < 0 || x >= _dimX || y >= _dimY || z >= _dimZ)
                        continue;

                    if (!_cells.TryGetValue(CellKey(x, y, z), out var bucket))
                        continue;

                    touchedAny = true;
                    for (var i = 0; i < bucket.Length; i++)
                    {
                        var triangle = bucket[i];
                        var a = _vertices[_triangles[triangle * 3]];
                        var b = _vertices[_triangles[triangle * 3 + 1]];
                        var c = _vertices[_triangles[triangle * 3 + 2]];

                        var candidate = ClosestPointOnTriangle(point, a, b, c);
                        var distanceSq = (candidate - point).sqrMagnitude;
                        if (distanceSq >= bestDistanceSq)
                            continue;

                        bestDistanceSq = distanceSq;
                        bestTriangle = triangle;
                        bestPoint = candidate;
                    }
                }

                // Nothing in this shell or any inner one: the point is outside the grid entirely, so keep going
                // a little even without contact until the ring budget or the early-out above ends it.
                if (!touchedAny && ring > MaxRing / 2 && bestTriangle >= 0)
                    break;
            }

            if (bestTriangle < 0)
                return false;

            var normal = PseudonormalAt(bestTriangle, bestPoint);
            var distance = Mathf.Sqrt(Mathf.Max(0f, bestDistanceSq));
            var signed = Vector3.Dot(point - bestPoint, normal) < 0f ? -distance : distance;

            hit = new BodySurfaceHit(bestPoint, normal, distance, bestTriangle, signed);
            return true;
        }

        /// <summary>
        ///     True when a query point sits far enough outside the grid that walking rings to it is the wrong tool.
        /// </summary>
        private bool OutsideGrid(Vector3 point, int marginCells)
        {
            var margin = marginCells * _cellSize;
            return point.x < _gridMin.x - margin || point.x > _gridMax.x + margin ||
                   point.y < _gridMin.y - margin || point.y > _gridMax.y + margin ||
                   point.z < _gridMin.z - margin || point.z > _gridMax.z + margin;
        }

        /// <summary>
        ///     Every triangle once, for query points the grid cannot help with. MEASURED: a ring costs O(r^3) cell visits, so
        ///     a point a metre outside the body walks ~16 rings - around 100,000 iterations, nearly all empty dictionary
        ///     misses - and the fit's diagnostic passes ask about thousands of such points before the garment is placed. A
        ///     linear scan is ~11,000 triangle tests, several times cheaper, and the query layer was the whole 52-second fit.
        /// </summary>
        private void ClosestByScan(Vector3 point, out int triangle, out Vector3 closest, out float distanceSq)
        {
            triangle = -1;
            closest = Vector3.zero;
            distanceSq = float.MaxValue;

            var count = _triangles.Length / 3;
            for (var t = 0; t < count; t++)
            {
                var a = _vertices[_triangles[t * 3]];
                var b = _vertices[_triangles[t * 3 + 1]];
                var c = _vertices[_triangles[t * 3 + 2]];

                var candidate = ClosestPointOnTriangle(point, a, b, c);
                var squared = (candidate - point).sqrMagnitude;
                if (squared >= distanceSq) continue;

                distanceSq = squared;
                triangle = t;
                closest = candidate;
            }
        }

        /// <summary>
        ///     The pseudonormal at a point ON triangle <paramref name="triangle" />. Face normal in the interior,
        ///     the adjacent-face sum on an edge, the incident-face sum at a vertex - which is continuous across
        ///     the medial axis where the face normal is not.
        /// </summary>
        public Vector3 PseudonormalAt(int triangle, Vector3 surfacePoint)
        {
            var ia = _triangles[triangle * 3];
            var ib = _triangles[triangle * 3 + 1];
            var ic = _triangles[triangle * 3 + 2];

            var a = _vertices[ia];
            var b = _vertices[ib];
            var c = _vertices[ic];

            // Which Voronoi region of the triangle is the point in? Barycentric coordinates decide it exactly.
            var bary = Barycentric(surfacePoint, a, b, c);
            const float epsilon = 1e-4f;

            if (bary.x > 1f - epsilon) return _vertexPseudoNormals[ia];
            if (bary.y > 1f - epsilon) return _vertexPseudoNormals[ib];
            if (bary.z > 1f - epsilon) return _vertexPseudoNormals[ic];

            if (bary.z <= epsilon) return EdgePseudonormal(ia, ib, _faceNormals[triangle]);
            if (bary.x <= epsilon) return EdgePseudonormal(ib, ic, _faceNormals[triangle]);
            if (bary.y <= epsilon) return EdgePseudonormal(ic, ia, _faceNormals[triangle]);

            return _faceNormals[triangle];
        }

        // ------------------------------------------------------------------ construction

        private void BucketTriangles()
        {
            var triangleCount = _triangles.Length / 3;
            var buckets = new Dictionary<long, List<int>>(triangleCount);

            for (var triangle = 0; triangle < triangleCount; triangle++)
            {
                var a = _vertices[_triangles[triangle * 3]];
                var b = _vertices[_triangles[triangle * 3 + 1]];
                var c = _vertices[_triangles[triangle * 3 + 2]];

                var min = Vector3.Min(a, Vector3.Min(b, c));
                var max = Vector3.Max(a, Vector3.Max(b, c));

                var x0 = CellCoord(min.x - _origin.x, _dimX);
                var y0 = CellCoord(min.y - _origin.y, _dimY);
                var z0 = CellCoord(min.z - _origin.z, _dimZ);
                var x1 = CellCoord(max.x - _origin.x, _dimX);
                var y1 = CellCoord(max.y - _origin.y, _dimY);
                var z1 = CellCoord(max.z - _origin.z, _dimZ);

                for (var x = x0; x <= x1; x++)
                for (var y = y0; y <= y1; y++)
                for (var z = z0; z <= z1; z++)
                {
                    var key = CellKey(x, y, z);
                    if (!buckets.TryGetValue(key, out var list))
                    {
                        list = new List<int>(4);
                        buckets[key] = list;
                    }

                    list.Add(triangle);
                }
            }

            foreach (var pair in buckets)
                _cells[pair.Key] = pair.Value.ToArray();
        }

        private void BuildPseudonormals()
        {
            var triangleCount = _triangles.Length / 3;

            for (var triangle = 0; triangle < triangleCount; triangle++)
            {
                var ia = _triangles[triangle * 3];
                var ib = _triangles[triangle * 3 + 1];
                var ic = _triangles[triangle * 3 + 2];

                var normal = Vector3.Cross(_vertices[ib] - _vertices[ia], _vertices[ic] - _vertices[ia]);
                _faceNormals[triangle] = normal.normalized;

                // Angle-weighted accumulation: weighting by the angle the triangle subtends at the vertex is
                // what makes the vertex pseudonormal continuous, rather than biased toward densely
                // tessellated regions.
                AccumulateVertex(ia, _vertices[ia], _vertices[ib], _vertices[ic], _faceNormals[triangle]);
                AccumulateVertex(ib, _vertices[ib], _vertices[ic], _vertices[ia], _faceNormals[triangle]);
                AccumulateVertex(ic, _vertices[ic], _vertices[ia], _vertices[ib], _faceNormals[triangle]);
            }

            for (var i = 0; i < _vertexPseudoNormals.Length; i++)
            {
                if (_vertexPseudoNormals[i].sqrMagnitude > 1e-12f)
                    _vertexPseudoNormals[i] = _vertexPseudoNormals[i].normalized;
            }
        }

        private void AccumulateVertex(int index, Vector3 self, Vector3 next, Vector3 previous, Vector3 faceNormal)
        {
            var toNext = (next - self).normalized;
            var toPrevious = (previous - self).normalized;
            var angle = Mathf.Acos(Mathf.Clamp(Vector3.Dot(toNext, toPrevious), -1f, 1f));

            if (float.IsNaN(angle))
                angle = 0f;

            _vertexPseudoNormals[index] += faceNormal * angle;
        }

        /// <summary>
        ///     Sum of the faces adjacent to one edge. Lazily cached because most queries never land on an edge.
        /// </summary>
        private Vector3 EdgePseudonormal(int a, int b, Vector3 fallback)
        {
            var lo = Mathf.Min(a, b);
            var hi = Mathf.Max(a, b);
            var key = ((long)lo << 32) | (uint)hi;

            if (_edgePseudoNormals.TryGetValue(key, out var cached))
                return cached;

            var sum = Vector3.zero;
            var triangleCount = _triangles.Length / 3;
            for (var triangle = 0; triangle < triangleCount; triangle++)
            {
                var ia = _triangles[triangle * 3];
                var ib = _triangles[triangle * 3 + 1];
                var ic = _triangles[triangle * 3 + 2];

                var hasA = ia == a || ib == a || ic == a;
                var hasB = ia == b || ib == b || ic == b;
                if (hasA && hasB)
                    sum += _faceNormals[triangle];
            }

            var result = sum.sqrMagnitude > 1e-12f ? sum.normalized : fallback;
            _edgePseudoNormals[key] = result;
            return result;
        }

        // ------------------------------------------------------------------ geometry

        /// <summary>
        ///     Closest point on a triangle, with the vertex, edge and interior Voronoi regions all handled
        ///     (Ericson, Real-Time Collision Detection, 5.1.5). Nearest-VERTEX would be simpler and is measurably
        ///     worse - the project already recorded a 2.7x difference against nearest-surface.
        /// </summary>
        public static Vector3 ClosestPointOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            var ab = b - a;
            var ac = c - a;
            var ap = p - a;

            var d1 = Vector3.Dot(ab, ap);
            var d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) return a;

            var bp = p - b;
            var d3 = Vector3.Dot(ab, bp);
            var d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return b;

            var vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f)
            {
                var v = d1 / (d1 - d3);
                return a + ab * v;
            }

            var cp = p - c;
            var d5 = Vector3.Dot(ab, cp);
            var d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return c;

            var vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f)
            {
                var w = d2 / (d2 - d6);
                return a + ac * w;
            }

            var va = d3 * d6 - d5 * d4;
            if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f)
            {
                var w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
                return b + (c - b) * w;
            }

            var denominator = 1f / (va + vb + vc);
            var vOut = vb * denominator;
            var wOut = vc * denominator;
            return a + ab * vOut + ac * wOut;
        }

        /// <summary>Barycentric weights of <paramref name="p" /> with respect to the triangle, summing to 1.</summary>
        public static Vector3 Barycentric(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            var v0 = b - a;
            var v1 = c - a;
            var v2 = p - a;

            var d00 = Vector3.Dot(v0, v0);
            var d01 = Vector3.Dot(v0, v1);
            var d11 = Vector3.Dot(v1, v1);
            var d20 = Vector3.Dot(v2, v0);
            var d21 = Vector3.Dot(v2, v1);

            var denominator = d00 * d11 - d01 * d01;
            if (Mathf.Abs(denominator) < 1e-12f)
                return new Vector3(1f, 0f, 0f);

            var v = (d11 * d20 - d01 * d21) / denominator;
            var w = (d00 * d21 - d01 * d20) / denominator;
            return new Vector3(1f - v - w, v, w);
        }

        // ------------------------------------------------------------------ grid helpers

        private int CellCoord(float offset, int dimension)
        {
            var index = Mathf.FloorToInt(offset / _cellSize);
            return Mathf.Clamp(index, 0, dimension - 1);
        }

        private static long CellKey(int x, int y, int z) =>
            ((long)x << 42) | ((long)y << 21) | (uint)z;
    }
}
#endif
