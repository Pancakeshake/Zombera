using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    public static partial class CityMathRoadLayoutGenerator
    {
        // Neighborhoods share the main street, but each side can use different cross streets.
        private sealed class OrganicNeighborhoodPlan
        {
            public OrganicNeighborhoodPlan(
                OrganicStreetLayout layout, OrganicRow[] rows, SortedSet<float>[] knots, float spacing,
                (int First, int Last)[] squares, float centerX)
            {
                Layout = layout;
                Rows = rows;
                Knots = knots;
                Spacing = spacing;
                Squares = squares;
                CenterX = centerX;
                WestRows = new bool[rows.Length];
                EastRows = new bool[rows.Length];
            }

            public OrganicStreetLayout Layout { get; }
            public OrganicRow[] Rows { get; }
            public SortedSet<float>[] Knots { get; }
            public float Spacing { get; }
            public (int First, int Last)[] Squares { get; }
            public float CenterX { get; }
            public bool[] WestRows { get; }
            public bool[] EastRows { get; }
            public bool[] SideRows(bool west) => west ? WestRows : EastRows;
        }

        private static (int First, int Last)[] PickSquareNeighborhoods(int seed, int halfRows)
        {
            if (halfRows < 4)
                return new[] { (-1, -1), (-1, -1) };

            var rng = CreateDerivedRng(seed, 1091);
            var first = rng.Next(1, halfRows - 1);
            var second = halfRows + rng.Next(0, halfRows - 2);
            return rng.Next(2) == 0
                ? new[] { (first, first + 2), (second, second + 2) }
                : new[] { (second, second + 2), (first, first + 2) };
        }

        private static bool IsSquareRow((int First, int Last) square, int row) =>
            row >= square.First && row <= square.Last;

        private static void AddOrganicNeighborhood(OrganicNeighborhoodPlan plan, bool west, System.Random rng, float centerX)
        {
            var active = plan.SideRows(west);
            var middle = active.Length / 2;
            var openHalf = rng.Next(2) == 0 ? 0 : middle;
            for (var i = 0; i < active.Length; i++)
                active[i] = true;

            OmitOrganicNeighborhoodCrossStreets(plan, west, openHalf, middle, rng);
            if (middle >= 6 && rng.Next(3) != 0)
                OmitOrganicNeighborhoodCrossStreets(plan, west, middle - openHalf, middle, rng);

            var southSpacing = Mathf.Lerp(0.68f, 1.42f, (float)rng.NextDouble());
            var northSpacing = Mathf.Lerp(0.68f, 1.42f, (float)rng.NextDouble());
            var denseHub = middle + rng.Next(-middle / 2, middle / 2 + 1);
            var previous = 0;
            for (var row = 1; row < active.Length; row++)
            {
                if (!active[row])
                    continue;

                var midRow = (row + previous) * 0.5f;
                var depth = Mathf.Clamp01(Mathf.Abs(midRow - denseHub) / middle);
                var spacing = plan.Spacing * (midRow < middle ? southSpacing : northSpacing) *
                              Mathf.Lerp(0.80f, 1.23f, depth);
                var drift = ((float)rng.NextDouble() - 0.5f) * spacing * 0.24f;
                var origin = centerX + Mathf.Lerp(0.15f, 0.85f, (float)rng.NextDouble()) * spacing;
                var square = plan.Squares[west ? 0 : 1];
                var squareBand = IsSquareRow(square, previous) && IsSquareRow(square, row);
                var cuts = squareBand
                    ? BuildSquareNeighborhoodCuts(plan, previous, row, west, centerX)
                    : BuildOrganicSideCuts(plan, previous, row, west, (spacing, origin, drift), rng);
                AddOrganicSideBand(plan, previous, row, west, cuts);
                previous = row;
            }
        }

        private static void OmitOrganicNeighborhoodCrossStreets(
            OrganicNeighborhoodPlan plan, bool west, int openHalf, int middle, System.Random rng)
        {
            var candidates = new List<int>();
            for (var row = openHalf + 1; row < openHalf + middle; row++)
                if (!IsSquareRow(plan.Squares[west ? 0 : 1], row) && (west || plan.WestRows[row]))
                    candidates.Add(row);

            var count = Mathf.Min(candidates.Count, rng.Next(1, Mathf.Max(3, middle / 2 + 1)));
            var active = plan.SideRows(west);
            for (var i = 0; i < count; i++)
            {
                var index = rng.Next(candidates.Count);
                active[candidates[index]] = false;
                candidates.RemoveAt(index);
            }
        }

        private static List<(float Bottom, float Top)> BuildSquareNeighborhoodCuts(
            OrganicNeighborhoodPlan plan, int first, int last, bool west, float origin)
        {
            var square = plan.Squares[west ? 0 : 1];
            var bottom = plan.Rows[first];
            var top = plan.Rows[last];
            var start = plan.Rows[square.First];
            var end = plan.Rows[square.Last];
            var middle = plan.Rows[square.First + 1];
            var spacing = (end.Z - start.Z) * 0.5f;
            var min = west ? Mathf.Max(start.West, end.West, middle.West) : Mathf.Max(start.Main, end.Main, middle.Main);
            var max = west ? Mathf.Min(start.Main, end.Main, middle.Main) : Mathf.Min(start.East, end.East, middle.East);
            var cuts = new List<(float Bottom, float Top)> { west ? (bottom.West, top.West) : (bottom.Main, top.Main) };
            var offset = Mathf.Ceil((min - origin) / spacing + 0.45f);
            for (var x = origin + offset * spacing; x <= max - spacing * 0.45f; x += spacing)
                cuts.Add((x, x));
            cuts.Add(west ? (bottom.Main, top.Main) : (bottom.East, top.East));
            return cuts;
        }

        private static List<(float Bottom, float Top)> BuildOrganicSideCuts(
            OrganicNeighborhoodPlan plan, int first, int last, bool west,
            (float Spacing, float Origin, float Drift) placement, System.Random rng)
        {
            var bottom = plan.Rows[first];
            var top = plan.Rows[last];
            var left = west ? (bottom.West, top.West) : (bottom.Main, top.Main);
            var right = west ? (bottom.Main, top.Main) : (bottom.East, top.East);
            var min = Mathf.Max(left.Item1, left.Item2);
            var max = Mathf.Min(right.Item1, right.Item2);
            for (var row = first + 1; row < last; row++)
            {
                var skipped = plan.Rows[row];
                min = Mathf.Max(min, west ? skipped.West : skipped.Main);
                max = Mathf.Min(max, west ? skipped.Main : skipped.East);
            }

            var cuts = new List<(float Bottom, float Top)> { left };
            AddOrganicLocalCuts(cuts, min, max, placement.Spacing, (placement.Origin, placement.Drift), rng);
            RemoveCrowdedNeighborhoodCuts(plan, first, last, west, cuts);
            cuts.Add(right);
            return cuts;
        }

        private static void RemoveCrowdedNeighborhoodCuts(OrganicNeighborhoodPlan plan, int first, int last,
            bool west, List<(float Bottom, float Top)> cuts)
        {
            var square = plan.Squares[west ? 0 : 1];
            var next = last == square.First
                ? BuildSquareNeighborhoodCuts(plan, last, last + 1, west, plan.CenterX)
                : null;
            var clearance = plan.Spacing * 0.16f;
            for (var i = cuts.Count - 1; i > 0; i--)
            {
                var cut = cuts[i];
                if (HasNearbyOrganicKnot(plan.Knots[first], cut.Bottom, clearance) ||
                    HasNearbyOrganicKnot(plan.Knots[last], cut.Top, clearance) ||
                    NearSquareNeighborhoodCut(next, cut.Top, clearance))
                    cuts.RemoveAt(i);
            }
        }

        private static bool NearSquareNeighborhoodCut(
            List<(float Bottom, float Top)> cuts, float x, float clearance)
        {
            if (cuts == null)
                return false;

            for (var i = 1; i < cuts.Count - 1; i++)
                if (Mathf.Abs(cuts[i].Bottom - x) < clearance)
                    return true;
            return false;
        }

        private static bool HasNearbyOrganicKnot(SortedSet<float> knots, float x, float clearance)
        {
            foreach (var knot in knots)
                if (Mathf.Abs(knot - x) < clearance)
                    return true;
            return false;
        }

        private static void AddOrganicSideBand(OrganicNeighborhoodPlan plan, int first, int last,
            bool west, List<(float Bottom, float Top)> cuts)
        {
            var bottom = plan.Rows[first];
            var top = plan.Rows[last];
            for (var col = 0; col < cuts.Count - 1; col++)
            {
                var left = cuts[col];
                var right = cuts[col + 1];
                var outline = new List<Vector2>
                {
                    bottom.Point(left.Bottom), top.Point(left.Top),
                    top.Point(right.Top), bottom.Point(right.Bottom)
                };
                var gridX = west ? col - (cuts.Count - 1) : col;
                var block = new OrganicStreetBlock(gridX, first, outline);
                plan.Layout.Blocks.Add(block);
                AddOrganicBlockEdges(plan, block, first, last, west, col, cuts.Count - 2);
            }
        }

        private static void AddOrganicBlockEdges(OrganicNeighborhoodPlan plan, OrganicStreetBlock block,
            int first, int last, bool west, int col, int lastCol)
        {
            var outline = block.Outline;
            if (west && col == 0)
                block.OpenEdges.Add((outline[0], outline[1]));
            if (!west && col == lastCol)
                block.OpenEdges.Add((outline[2], outline[3]));
            if (col > 0)
            {
                plan.Layout.Streets.Add((outline[0], outline[1]));
                plan.Knots[first].Add(outline[0].x);
                plan.Knots[last].Add(outline[1].x);
            }

            if (first == 0)
                block.ExteriorEdges.Add((outline[3], outline[0]));
            if (last == plan.Rows.Length - 1)
                block.ExteriorEdges.Add((outline[1], outline[2]));

            // The main street is emitted from its own continuous sequence of junctions.
            if (last - first > 1)
                ReserveMergedBlockSpineEdge(block, plan.Rows, first, last, west, col, lastCol);
        }

        private static void ReserveMergedBlockSpineEdge(OrganicStreetBlock block, OrganicRow[] rows,
            int first, int last, bool west, int col, int lastCol)
        {
            if (west ? col != lastCol : col != 0)
                return;

            var outline = block.Outline;
            var bottom = west ? 3 : 0;
            var top = west ? 2 : 1;
            var shift = 0f;
            for (var i = first + 1; i < last; i++)
            {
                var t = Mathf.InverseLerp(outline[bottom].y, outline[top].y, rows[i].Z);
                var chord = Mathf.Lerp(outline[bottom].x, outline[top].x, t);
                shift = west ? Mathf.Min(shift, rows[i].Main - chord) : Mathf.Max(shift, rows[i].Main - chord);
            }
            var bottomWidth = Mathf.Abs(outline[3].x - outline[0].x);
            var topWidth = Mathf.Abs(outline[2].x - outline[1].x);
            var available = Mathf.Min(bottomWidth, topWidth) - Mathf.Abs(shift);
            // Leave a frontage strip along the spine where a merged block has room to spare.
            if (available >= 70f)
                shift += west ? -34f : 34f;

            outline[bottom] = rows[first].Point(outline[bottom].x + shift);
            outline[top] = rows[last].Point(outline[top].x + shift);
            if (first == 0)
                block.ExteriorEdges[0] = (outline[3], outline[0]);
            if (last == rows.Length - 1)
                block.ExteriorEdges[^1] = (outline[1], outline[2]);
            block.OpenEdges.Add(west ? (outline[top], outline[bottom]) : (outline[bottom], outline[top]));
        }

        private static void AddOrganicRowStreets(OrganicNeighborhoodPlan plan)
        {
            for (var i = 0; i < plan.Rows.Length; i++)
            {
                var row = plan.Rows[i];
                var knots = plan.Knots[i];
                knots.Add(row.Main);
                knots.Add(row.East);
                var previous = row.West;
                foreach (var x in knots)
                {
                    var active = x <= row.Main ? plan.WestRows[i] : plan.EastRows[i];
                    if (active && x > previous)
                        plan.Layout.Streets.Add((row.Point(previous), row.Point(x)));
                    previous = x;
                }
            }
        }

        private static void AddOrganicCollectors(
            OrganicNeighborhoodPlan plan, CityMathRoadLayoutResolved resolved, float width)
        {
            var rng = CreateDerivedRng(resolved.Seed, 941);
            var firstSideWest = rng.Next(2) == 0;
            var firstSideNorth = rng.Next(2) == 0;
            var center = new Vector2(
                (plan.Rows[plan.Rows.Length / 2].West + plan.Rows[plan.Rows.Length / 2].East) * 0.5f,
                plan.Rows[plan.Rows.Length / 2].Z);
            var bounds = new Rect(center - new Vector2(resolved.HalfWidthMeters, resolved.HalfDepthMeters),
                new Vector2(resolved.HalfWidthMeters * 2f, resolved.HalfDepthMeters * 2f));
            TryAddOrganicCollector(plan, firstSideWest, firstSideNorth, width, bounds, rng);
            TryAddOrganicCollector(plan, !firstSideWest, !firstSideNorth, width, bounds, rng);
            if (plan.Rows.Length >= 11)
            {
                TryAddOrganicCollector(plan, firstSideWest, !firstSideNorth, width, bounds, rng);
                if (rng.Next(2) == 0)
                    TryAddOrganicCollector(plan, !firstSideWest, firstSideNorth, width, bounds, rng);
            }
        }

        private static void TryAddOrganicCollector(
            OrganicNeighborhoodPlan plan, bool west, bool north, float width, Rect bounds, System.Random rng)
        {
            var active = plan.SideRows(west);
            var middle = active.Length / 2;
            var first = north ? middle + 1 : 0;
            var last = north ? active.Length - 1 : middle - 1;
            var rows = new List<int>();
            for (var i = first; i <= last; i++)
                if (active[i])
                    rows.Add(i);
            if (rows.Count < 2)
                return;

            var offset = rng.Next(rows.Count - 1);
            for (var i = 0; i < rows.Count - 1; i++)
            {
                var index = (offset + i) % (rows.Count - 1);
                var points = BuildOrganicCollector(plan.Rows[rows[index]], plan.Rows[rows[index + 1]], west, width);
                if (!IsOrganicCollectorClear(plan.Layout, points, width, bounds))
                    continue;

                plan.Layout.DetailStreets.Add(new RoadPolyline
                {
                    roadClass = RoadClass.Local,
                    widthMeters = width,
                    pointsXZ = points
                });
                return;
            }
        }

        private static List<Vector2> BuildOrganicCollector(OrganicRow lower, OrganicRow upper, bool west, float width)
        {
            var sign = west ? -1f : 1f;
            var start = lower.Point(west ? lower.West : lower.East);
            var end = upper.Point(west ? upper.West : upper.East);
            var outwardStart = (lower.Point(start.x + sign) - start).normalized;
            var outwardEnd = (upper.Point(end.x + sign) - end).normalized;
            var lead = width * 2.2f;
            var a = start + outwardStart * lead;
            var d = end + outwardEnd * lead;
            var bow = Mathf.Clamp(Vector2.Distance(a, d) * 0.55f, width * 2f, 115f);
            var b = a + outwardStart * bow;
            var c = d + outwardEnd * bow;
            var points = new List<Vector2>(11) { start, a };
            for (var i = 1; i < 8; i++)
            {
                var t = i / 8f;
                var ab = Vector2.Lerp(a, b, t);
                var bc = Vector2.Lerp(b, c, t);
                var cd = Vector2.Lerp(c, d, t);
                points.Add(Vector2.Lerp(Vector2.Lerp(ab, bc, t), Vector2.Lerp(bc, cd, t), t));
            }
            points.Add(d);
            points.Add(end);
            return points;
        }

        private static bool IsOrganicCollectorClear(
            OrganicStreetLayout layout, List<Vector2> points, float width, Rect bounds)
        {
            if (Vector2.Distance(points[0], points[^1]) < width * 5f)
                return false;

            for (var i = 1; i < points.Count; i++)
                if (!bounds.Contains(points[i]) ||
                    !OrganicSegmentClearOfDevelopment(layout, points[i - 1], points[i], width,
                        points[0], points[^1]))
                    return false;
            return true;
        }
    }
}
