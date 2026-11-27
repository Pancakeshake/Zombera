using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    // P16 R20: arterials, rings, coast stretches, links and majors are each routed as their own least-cost path, blind to
    // the streets already laid, so they converge on the same cheap corridors: ~14% of town street length lay on another
    // street (P16-R19). A lower street keeps only the stretches off the higher streets, each ending on the one it met.
    public sealed partial class CityZonePlan
    {
        private const float DoubledStreetMeters = 3f;
        private const float DoubledStreetCos = 0.9f;
        private const float MinStreetPieceMeters = 20f;
        private const float OverlapGridMeters = 16f;

        /// <summary>Streets are added majors first and arterials last; the later (higher) street keeps a shared stretch.</summary>
        public static List<OrganicStreet> DropDoubledRuns(List<OrganicStreet> streets)
        {
            var grid = new Dictionary<Vector2Int, List<(Vector2 A, Vector2 B)>>();
            var kept = new List<OrganicStreet>();
            for (var s = streets.Count - 1; s >= 0; s--)
            {
                var pieces = FreeRuns(streets[s].Points, grid);
                foreach (var piece in pieces)
                {
                    kept.Add(new OrganicStreet { Points = piece, Kind = streets[s].Kind, Bridge = streets[s].Bridge });
                    AddSegments(grid, piece);
                }
            }
            kept.Reverse();
            return kept;
        }

        // Runs of points not on a kept street; each run takes one doubled point at either side so it still meets it.
        private static List<Vector2[]> FreeRuns(Vector2[] points, Dictionary<Vector2Int, List<(Vector2 A, Vector2 B)>> grid)
        {
            var pieces = new List<Vector2[]>();
            var start = -1;
            for (var i = 0; i <= points.Length; i++)
            {
                var free = i < points.Length && !OnKeptStreet(points, i, grid);
                if (free && start < 0)
                    start = i;
                if (free || start < 0)
                    continue;
                AddPiece(pieces, points, start, i, grid);
                start = -1;
            }
            return pieces;
        }

        // The doubled end points are pinned onto the kept street, so the piece meets it exactly and SnapEnds leaves it.
        private static void AddPiece(List<Vector2[]> pieces, Vector2[] points, int start, int end,
            Dictionary<Vector2Int, List<(Vector2 A, Vector2 B)>> grid)
        {
            var from = Mathf.Max(0, start - 1);
            var to = Mathf.Min(points.Length - 1, end);
            var length = 0f;
            for (var i = from + 1; i <= to; i++)
                length += Vector2.Distance(points[i - 1], points[i]);
            if (to <= from || length < MinStreetPieceMeters)
                return;
            var piece = points[from..(to + 1)];
            if (from < start)
                piece[0] = Pin(piece[0], grid);
            if (to == end)
                piece[^1] = Pin(piece[^1], grid);
            pieces.Add(piece);
        }

        private static Vector2 Pin(Vector2 point, Dictionary<Vector2Int, List<(Vector2 A, Vector2 B)>> grid)
        {
            var best = point;
            var bestDistance = DoubledStreetMeters;
            var cell = GridCell(point);
            for (var dx = -1; dx <= 1; dx++)
            for (var dz = -1; dz <= 1; dz++)
                if (grid.TryGetValue(new Vector2Int(cell.x + dx, cell.y + dz), out var segments))
                    PinCloser(point, segments, ref best, ref bestDistance);
            return best;
        }

        private static void PinCloser(Vector2 point, List<(Vector2 A, Vector2 B)> segments, ref Vector2 best, ref float bestDistance)
        {
            foreach (var (a, b) in segments)
            {
                // A vertex within reach wins: pinned mid-segment by a street's last segment, SnapEnds and the other end chase each other.
                var closest = ClosestOnSegment(point, a, b);
                var distance = Vector2.Distance(point, closest);
                if (Vector2.Distance(closest, a) < DoubledStreetMeters)
                    closest = a;
                else if (Vector2.Distance(closest, b) < DoubledStreetMeters)
                    closest = b;
                if (distance < bestDistance)
                    (best, bestDistance) = (closest, distance);
            }
        }

        private static bool OnKeptStreet(Vector2[] points, int i, Dictionary<Vector2Int, List<(Vector2 A, Vector2 B)>> grid)
        {
            var dir = (points[Mathf.Min(i + 1, points.Length - 1)] - points[Mathf.Max(i - 1, 0)]).normalized;
            var cell = GridCell(points[i]);
            for (var dx = -1; dx <= 1; dx++)
            for (var dz = -1; dz <= 1; dz++)
                if (grid.TryGetValue(new Vector2Int(cell.x + dx, cell.y + dz), out var segments) && Doubles(points[i], dir, segments))
                    return true;
            return false;
        }

        private static bool Doubles(Vector2 point, Vector2 dir, List<(Vector2 A, Vector2 B)> segments)
        {
            foreach (var (a, b) in segments)
                if (Mathf.Abs(Vector2.Dot(dir, (b - a).normalized)) > DoubledStreetCos
                    && SegmentDistance(point, a, b) < DoubledStreetMeters)
                    return true;
            return false;
        }

        private static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b) => Vector2.Distance(p, ClosestOnSegment(p, a, b));

        private static Vector2 ClosestOnSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            return a + ab * Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-6f));
        }

        private static void AddSegments(Dictionary<Vector2Int, List<(Vector2 A, Vector2 B)>> grid, Vector2[] points)
        {
            for (var i = 1; i < points.Length; i++)
            {
                var lo = GridCell(Vector2.Min(points[i - 1], points[i]));
                var hi = GridCell(Vector2.Max(points[i - 1], points[i]));
                for (var x = lo.x; x <= hi.x; x++)
                for (var z = lo.y; z <= hi.y; z++)
                {
                    var key = new Vector2Int(x, z);
                    if (!grid.TryGetValue(key, out var list))
                        grid[key] = list = new List<(Vector2 A, Vector2 B)>();
                    list.Add((points[i - 1], points[i]));
                }
            }
        }

        private static Vector2Int GridCell(Vector2 p) =>
            new(Mathf.FloorToInt(p.x / OverlapGridMeters), Mathf.FloorToInt(p.y / OverlapGridMeters));
    }
}
