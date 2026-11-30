// CityPowerLinePlacer roads: poles follow the street edge. Roads joined end to end (a degree-2 node) form one run; each
// run keeps one side (centre-line offset by half the width plus kerb and verge), poles every spacing metres between
// end insets, wired pole to pole. Sides switch only where a run ends, at a junction: each run takes the side that faces
// fewer poles already placed (none across the street from a neighbouring run's end), the north/east side on a tie.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    public static partial class CityPowerLinePlacer
    {
        // Keeps a run's end pole clear of the crossing street's carriageway and kerb.
        private const float RunEndInsetMeters = 6f;
        // A run shorter than this between its insets gets no pole (a lone unwired pole is worse than none).
        private const float MinRunMeters = 10f;
        private const float PoleMergeMeters = 3f;
        private static readonly float[] SlideMeters = { 0f, 2f, -2f, 4f, -4f, 6f, -6f };
        // Two poles this far apart with opposite facings stand across one street from each other.
        private const float FacingMinMeters = 4f;
        private const float FacingMaxMeters = 30f;

        private sealed class Run
        {
            public readonly List<Vector2> Points = new();
            public readonly List<float> HalfWidths = new();
            public readonly List<int> Roads = new();
        }

        /// <summary>Poles along every street run plus the wire spans between consecutive poles of a run. A pole whose
        /// base is on a road, kerb, driveway, building or door path, near a lamp or another pole, or where
        /// <paramref name="isBlocked"/> says so, slides along the run; with no clear slot it is dropped and the wire breaks
        /// there. Each pole carries the index of the road it stands beside.</summary>
        internal static List<PoleCandidate> PlanRoadPoles(IReadOnlyList<RoadPolyline> roads, float spacing, float verge,
            float kerbWidth, IReadOnlyList<Vector2> lamps, StreetPlacementGrid grid, Func<Vector2, bool> isBlocked,
            out List<(int A, int B)> spans)
        {
            var poles = new List<PoleCandidate>();
            spans = new List<(int A, int B)>();
            if (roads == null || roads.Count == 0)
                return poles;

            var index = RoadSegmentGridIndex.Build(roads, kerbWidth);
            var near = new PointBuckets(lamps, LampClearanceMeters);
            var placed = new PointBuckets(null, PoleMergeMeters);
            var facing = new FacingBuckets();
            bool Clear(Vector2 p) => !index.TooClose(p) && IsClearOfBlockedGround(grid, p) && !near.Near(p)
                                     && !placed.Near(p) && (isBlocked == null || !isBlocked(p));

            var edge = kerbWidth + verge;
            foreach (var run in BuildRuns(roads))
            {
                // A street whose points all coincide collapses to one point: no length, no poles.
                if (run.Points.Count < 2)
                    continue;
                var side = RunSide(run);
                var slots = RunSlots(run, spacing, edge, side, Clear);
                if (slots.Count == 0)
                    continue;
                var other = RunSlots(run, spacing, edge, -side, Clear);
                if (facing.Faced(other) < facing.Faced(slots))
                    slots = other;
                AddRunPoles(slots, spacing, poles, spans, placed, facing);
            }
            poles = DeduplicatePolesAndRemapSpans(poles, spans, CrossRunPoleMinSpacingMeters, out spans);
            return poles;
        }

        /// <summary>The run's pole slots on one side, null where no slot was clear; empty when the run is too short.</summary>
        private static List<PoleCandidate?> RunSlots(Run run, float spacing, float edge, float side,
            Func<Vector2, bool> clear)
        {
            var slots = new List<PoleCandidate?>();
            var length = 0f;
            for (var i = 1; i < run.Points.Count; i++)
                length += Vector2.Distance(run.Points[i - 1], run.Points[i]);
            var usable = length - 2f * RunEndInsetMeters;
            if (usable < MinRunMeters)
                return slots;
            var count = Mathf.CeilToInt(usable / spacing);
            for (var k = 0; k <= count; k++)
                slots.Add(FirstClearSlot(run, RunEndInsetMeters + usable * k / count, length, side, edge, clear));
            return slots;
        }

        private static void AddRunPoles(List<PoleCandidate?> slots, float spacing, List<PoleCandidate> poles,
            List<(int A, int B)> spans, PointBuckets placed, FacingBuckets facing)
        {
            var previous = -1;
            foreach (var slot in slots)
            {
                if (!slot.HasValue)
                {
                    previous = -1;
                    continue;
                }
                var pole = slot.Value;
                placed.Add(pole.PositionXZ);
                facing.Add(pole);
                poles.Add(pole);
                var current = poles.Count - 1;
                if (previous >= 0 && Vector2.Distance(poles[previous].PositionXZ, pole.PositionXZ) <= spacing * 1.75f)
                    spans.Add((previous, current));
                previous = current;
            }
        }

        private static PoleCandidate? FirstClearSlot(Run run, float at, float length, float side, float edge,
            Func<Vector2, bool> clear)
        {
            foreach (var slide in SlideMeters)
            {
                var s = Mathf.Clamp(at + slide, 0f, length);
                var (point, normal, segment) = PointAt(run, s);
                var outward = normal * side;
                var p = point + outward * (run.HalfWidths[segment] + edge);
                if (clear(p))
                    return new PoleCandidate(p, FacingOf(outward), run.Roads[segment]);
            }
            return null;
        }

        // The default side, like the lamp rule: the run's left normal (first to last point) pointing north/east.
        private static float RunSide(Run run)
        {
            var d = run.Points[run.Points.Count - 1] - run.Points[0];
            if (d.sqrMagnitude < 1e-4f)
                d = run.Points[1] - run.Points[0];
            return -d.y + d.x >= 0f ? 1f : -1f;
        }

        private static (Vector2 Point, Vector2 Normal, int Segment) PointAt(Run run, float s)
        {
            for (var i = 1; i < run.Points.Count; i++)
            {
                var a = run.Points[i - 1];
                var b = run.Points[i];
                var segment = Vector2.Distance(a, b);
                if (s > segment && i < run.Points.Count - 1)
                {
                    s -= segment;
                    continue;
                }
                var dir = segment > 1e-4f ? (b - a) / segment : Vector2.right;
                return (a + dir * Mathf.Min(s, segment), new Vector2(-dir.y, dir.x), i - 1);
            }
            return (run.Points[0], Vector2.up, 0);
        }

        // Yaw about +Y that turns +Z onto the outward direction, built by hand (Quaternion.Euler is an engine call).
        private static Quaternion FacingOf(Vector2 outward)
        {
            var half = Mathf.Atan2(outward.x, outward.y) * 0.5f;
            return new Quaternion(0f, Mathf.Sin(half), 0f, Mathf.Cos(half));
        }

        // Inverse of FacingOf: +Z turned by a yaw-only quaternion.
        private static Vector2 OutwardOf(Quaternion q) =>
            new(2f * (q.x * q.z + q.w * q.y), 1f - 2f * (q.x * q.x + q.y * q.y));

        private static bool CarriesPoles(RoadPolyline road) =>
            road?.pointsXZ != null && road.pointsXZ.Count >= 2 && road.roadClass != RoadClass.Highway
            && !road.isOrganicRiverBridge && !road.isServiceLane && !road.isDirtTrack;

        private static Vector2Int Node(Vector2 p) => new(Mathf.RoundToInt(p.x * 10f), Mathf.RoundToInt(p.y * 10f));

        /// <summary>Streets chained through nodes where exactly two street ends meet, in road order.</summary>
        private static List<Run> BuildRuns(IReadOnlyList<RoadPolyline> roads)
        {
            var ends = new Dictionary<Vector2Int, List<int>>();
            for (var r = 0; r < roads.Count; r++)
            {
                if (!CarriesPoles(roads[r]))
                    continue;
                AddEnd(ends, Node(roads[r].pointsXZ[0]), r);
                AddEnd(ends, Node(roads[r].pointsXZ[roads[r].pointsXZ.Count - 1]), r);
            }

            var used = new bool[roads.Count];
            var runs = new List<Run>();
            for (var r = 0; r < roads.Count; r++)
            {
                if (used[r] || !CarriesPoles(roads[r]))
                    continue;
                used[r] = true;
                var chain = new LinkedList<(int Road, bool Reversed)>();
                chain.AddFirst((r, false));
                Extend(chain, roads, ends, used, true);
                Extend(chain, roads, ends, used, false);
                runs.Add(ToRun(chain, roads));
            }
            return runs;
        }

        private static void AddEnd(Dictionary<Vector2Int, List<int>> ends, Vector2Int node, int road)
        {
            if (!ends.TryGetValue(node, out var list))
                ends[node] = list = new List<int>(2);
            list.Add(road);
        }

        private static void Extend(LinkedList<(int Road, bool Reversed)> chain, IReadOnlyList<RoadPolyline> roads,
            Dictionary<Vector2Int, List<int>> ends, bool[] used, bool forward)
        {
            while (true)
            {
                var tip = forward ? chain.Last.Value : chain.First.Value;
                var points = roads[tip.Road].pointsXZ;
                var tipAtEnd = forward != tip.Reversed;
                var node = Node(tipAtEnd ? points[points.Count - 1] : points[0]);
                var list = ends[node];
                if (list.Count != 2)
                    return;
                var next = list[0] == tip.Road ? list[1] : list[0];
                if (used[next])
                    return;
                used[next] = true;
                // The next road continues from the shared node: forward runs start there, backward runs end there.
                var startsAtNode = Node(roads[next].pointsXZ[0]) == node;
                if (forward)
                    chain.AddLast((next, !startsAtNode));
                else
                    chain.AddFirst((next, startsAtNode));
            }
        }

        private static Run ToRun(LinkedList<(int Road, bool Reversed)> chain, IReadOnlyList<RoadPolyline> roads)
        {
            var run = new Run();
            foreach (var (road, reversed) in chain)
            {
                var points = roads[road].pointsXZ;
                for (var j = 0; j < points.Count; j++)
                {
                    var p = points[reversed ? points.Count - 1 - j : j];
                    if (run.Points.Count > 0 && (run.Points[run.Points.Count - 1] - p).sqrMagnitude < 1e-4f)
                        continue;
                    if (run.Points.Count > 0)
                    {
                        run.HalfWidths.Add(roads[road].widthMeters * 0.5f);
                        run.Roads.Add(road);
                    }
                    run.Points.Add(p);
                }
            }
            if (run.HalfWidths.Count == 0)
            {
                run.HalfWidths.Add(roads[chain.First.Value.Road].widthMeters * 0.5f);
                run.Roads.Add(chain.First.Value.Road);
            }
            return run;
        }

        /// <summary>Points in square cells of the query radius, for "any point within radius" checks.</summary>
        private sealed class PointBuckets
        {
            private readonly Dictionary<Vector2Int, List<Vector2>> _cells = new();
            private readonly float _radius;

            public PointBuckets(IReadOnlyList<Vector2> points, float radius)
            {
                _radius = Mathf.Max(0.01f, radius);
                if (points == null)
                    return;
                foreach (var p in points)
                    Add(p);
            }

            public void Add(Vector2 p)
            {
                var cell = CellOf(p);
                if (!_cells.TryGetValue(cell, out var list))
                    _cells[cell] = list = new List<Vector2>(2);
                list.Add(p);
            }

            public bool Near(Vector2 p)
            {
                var c = CellOf(p);
                for (var dx = -1; dx <= 1; dx++)
                    for (var dz = -1; dz <= 1; dz++)
                        if (_cells.TryGetValue(new Vector2Int(c.x + dx, c.y + dz), out var list)
                            && list.Exists(q => (q - p).sqrMagnitude < _radius * _radius))
                            return true;
                return false;
            }

            private Vector2Int CellOf(Vector2 p) =>
                new(Mathf.FloorToInt(p.x / _radius), Mathf.FloorToInt(p.y / _radius));
        }

        /// <summary>Placed poles with their outward direction, to count the slots a run would put across a street from
        /// an already placed pole.</summary>
        private sealed class FacingBuckets
        {
            private readonly Dictionary<Vector2Int, List<(Vector2 P, Vector2 Out)>> _cells = new();

            public void Add(PoleCandidate pole)
            {
                var cell = CellOf(pole.PositionXZ);
                if (!_cells.TryGetValue(cell, out var list))
                    _cells[cell] = list = new List<(Vector2 P, Vector2 Out)>(2);
                list.Add((pole.PositionXZ, OutwardOf(pole.Facing)));
            }

            public int Faced(List<PoleCandidate?> slots)
            {
                var count = 0;
                foreach (var slot in slots)
                    if (slot.HasValue && FacedOne(slot.Value.PositionXZ, OutwardOf(slot.Value.Facing)))
                        count++;
                return count;
            }

            private bool FacedOne(Vector2 p, Vector2 outward)
            {
                var c = CellOf(p);
                for (var dx = -1; dx <= 1; dx++)
                    for (var dz = -1; dz <= 1; dz++)
                        if (_cells.TryGetValue(new Vector2Int(c.x + dx, c.y + dz), out var list)
                            && list.Exists(q => Opposed(p, outward, q.P, q.Out)))
                            return true;
                return false;
            }

            private static bool Opposed(Vector2 p, Vector2 outward, Vector2 q, Vector2 qOut)
            {
                var d = Vector2.Distance(p, q);
                return Vector2.Dot(outward, qOut) < -0.9f && d >= FacingMinMeters && d <= FacingMaxMeters;
            }

            private static Vector2Int CellOf(Vector2 p) =>
                new(Mathf.FloorToInt(p.x / FacingMaxMeters), Mathf.FloorToInt(p.y / FacingMaxMeters));
        }
    }
}
