using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>Town road segments on a coarse grid, for the street-edge kit's one question: is this point on the
    /// edge of a street that takes a kerb (within tolerance of a carriageway edge, not on any carriageway, not a highway)?</summary>
    public sealed class StreetEdgeRoadIndex
    {
        private const float CellMeters = 32f;
        public const float EdgeToleranceMeters = 1.5f;

        private readonly struct Segment
        {
            internal readonly Vector2 A;
            internal readonly Vector2 B;
            internal readonly float Half;
            internal readonly bool Highway;

            internal Segment(Vector2 a, Vector2 b, float half, bool highway)
            {
                A = a;
                B = b;
                Half = half;
                Highway = highway;
            }
        }

        private readonly List<Segment> _segments = new();
        private readonly Dictionary<long, List<int>> _cells = new();

        public StreetEdgeRoadIndex(IReadOnlyList<RoadPolyline> roads, RoadNetworkSettings settings)
        {
            foreach (var road in roads)
            {
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;
                var half = settings != null ? settings.ResolveCarriagewayHalfWidthMeters(road.roadClass) : Mathf.Max(0.5f, road.widthMeters) * 0.5f;
                for (var i = 1; i < road.pointsXZ.Count; i++)
                    Insert(new Segment(road.pointsXZ[i - 1], road.pointsXZ[i], half, road.roadClass == RoadClass.Highway));
            }
        }

        public bool IsStreetEdge(Vector2 point)
        {
            if (!_cells.TryGetValue(Key(Cell(point.x), Cell(point.y)), out var ids))
                return false;
            var street = false;
            foreach (var id in ids)
            {
                var segment = _segments[id];
                var distance = Distance(point, segment.A, segment.B);
                if (distance < segment.Half - EdgeToleranceMeters)
                    return false;
                if (distance > segment.Half + EdgeToleranceMeters)
                    continue;
                if (segment.Highway)
                    return false;
                street = true;
            }
            return street;
        }

        private void Insert(Segment segment)
        {
            var id = _segments.Count;
            _segments.Add(segment);
            var reach = segment.Half + EdgeToleranceMeters;
            for (var x = Cell(Mathf.Min(segment.A.x, segment.B.x) - reach); x <= Cell(Mathf.Max(segment.A.x, segment.B.x) + reach); x++)
            {
                for (var z = Cell(Mathf.Min(segment.A.y, segment.B.y) - reach); z <= Cell(Mathf.Max(segment.A.y, segment.B.y) + reach); z++)
                {
                    if (!_cells.TryGetValue(Key(x, z), out var ids))
                        _cells[Key(x, z)] = ids = new List<int>();
                    ids.Add(id);
                }
            }
        }

        private static int Cell(float value) => Mathf.FloorToInt(value / CellMeters);

        private static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

        private static float Distance(Vector2 point, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var lengthSq = ab.sqrMagnitude;
            var t = lengthSq <= 0f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSq);
            return Vector2.Distance(point, a + ab * t);
        }
    }
}
