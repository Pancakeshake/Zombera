using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    // One street along the scored shore (major ocean and lake banks), offset inland from the same
    // contour the review uses, with short connectors to the grid.
    public static partial class CityStreetFirstLayout
    {
        private const float ShoreRoadBandMeters = 240f;
        private const float OceanLakeClearMeters = 2f;
        private const float RiverClearMeters = 2f;

        private sealed class ShoreRun
        {
            public readonly List<Vector2> Points = new();
            public bool Wide;
        }

        private static List<ShoreRun> ChainSegments(Surface surface,
            List<(Vector2 A, Vector2 B)> segments)
        {
            var runs = new List<ShoreRun>();
            var used = new bool[segments.Count];
            var ends = new Dictionary<long, List<int>>(segments.Count * 2);
            for (var i = 0; i < segments.Count; i++)
            {
                AddEnd(ends, segments[i].A, i);
                AddEnd(ends, segments[i].B, i);
            }

            for (var i = 0; i < segments.Count; i++)
            {
                if (used[i])
                    continue;
                var points = new List<Vector2>();
                var current = segments[i];
                used[i] = true;
                points.Add(current.A);
                points.Add(current.B);
                var tail = current.B;
                while (true)
                {
                    if (!ends.TryGetValue(Key(tail), out var candidates))
                        break;
                    var next = -1;
                    for (var c = 0; c < candidates.Count; c++)
                        if (!used[candidates[c]])
                        {
                            next = candidates[c];
                            break;
                        }
                    if (next < 0)
                        break;
                    used[next] = true;
                    var segment = segments[next];
                    if (Vector2.Distance(segment.A, tail) < 1e-3f)
                    {
                        points.Add(segment.B);
                        tail = segment.B;
                    }
                    else
                    {
                        points.Add(segment.A);
                        tail = segment.A;
                    }
                }

                if (points.Count < 2)
                    continue;
                AppendRuns(surface, runs, points, WideAt(surface, (points[0] + points[^1]) * 0.5f));
            }

            return runs;
        }

        private static void AddEnd(Dictionary<long, List<int>> ends, Vector2 point, int index)
        {
            var key = Key(point);
            if (!ends.TryGetValue(key, out var list))
                ends[key] = list = new List<int>(2);
            list.Add(index);
        }

        private static long Key(Vector2 point) =>
            ((long)Mathf.RoundToInt(point.x * 100f) << 32) ^ (uint)Mathf.RoundToInt(point.y * 100f);

        private static float DistanceToRuns(Vector2 point, List<ShoreRun> runs)
        {
            var best = float.MaxValue;
            for (var r = 0; r < runs.Count; r++)
                best = Mathf.Min(best, DistanceToPolyline(point, runs[r].Points));
            return best;
        }

        private static bool WideAt(Surface surface, Vector2 point)
        {
            if (!surface.CellOf(point, out var x, out var z))
                return false;
            for (var dz = -2; dz <= 2; dz++)
            for (var dx = -2; dx <= 2; dx++)
            {
                if (!surface.InBounds(x + dx, z + dz))
                    continue;
                var cls = surface.ClassAt(x + dx, z + dz);
                if (cls == WorldWaterClass.Ocean || cls == WorldWaterClass.Lake)
                    return true;
            }

            return false;
        }

        private static void AppendRuns(Surface surface, List<ShoreRun> runs, List<Vector2> points, bool wide)
        {
            var run = new ShoreRun { Wide = wide };
            var skipped = 0;
            for (var i = 0; i < points.Count; i++)
            {
                if (i > 0)
                {
                    var previous = run.Points.Count > 0 ? run.Points[run.Points.Count - 1] : points[i - 1];
                    if (run.Points.Count >= 2)
                    {
                        var before = run.Points[run.Points.Count - 2];
                        var first = (previous - before).normalized;
                        var second = (points[i] - previous).normalized;
                        if (Vector2.Dot(first, second) < 0.5f)
                        {
                            Flush();
                            run = new ShoreRun { Wide = wide };
                            run.Points.Add(previous);
                            skipped = 0;
                        }
                    }

                    if (Vector2.Distance(previous, points[i]) > CellMeters * 3f)
                    {
                        skipped++;
                        if (skipped > 4)
                        {
                            Flush();
                            run = new ShoreRun { Wide = wide };
                            skipped = 0;
                        }
                        continue;
                    }
                }

                run.Points.Add(points[i]);
                skipped = 0;
            }

            Flush();
            return;

            void Flush()
            {
                if (run.Points.Count >= 2 && Length(run.Points) >= 12f)
                    runs.Add(run);
            }
        }

        /// <summary>
        ///     When the plan contour produced no usable run, the outer block edge beside the water is
        ///     the shore street: it is already on the town's shore-aligned frame and its lots front it.
        /// </summary>
        private static void AddShoreEdgeRoads(List<RoadPolyline> roads, Surface surface,
            List<CityNamedArea> blocks, ref int id)
        {
            for (var b = 0; b < blocks.Count; b++)
            {
                if (blocks[b].templateLot)
                    continue;
                var outline = blocks[b].outlineXZ;
                if (outline == null || outline.Length < 3)
                    continue;
                for (var i = 0; i < outline.Length; i++)
                {
                    var a = outline[i];
                    var c = outline[(i + 1) % outline.Length];
                    if (Vector2.Distance(a, c) < 20f ||
                        !surface.NearOceanOrLake((a + c) * 0.5f, 150f))
                        continue;
                    if (SharedStreet(roads, new List<Vector2> { a, c }))
                        continue;
                    var road = new RoadPolyline
                    {
                        id = 500000 + id++, roadClass = RoadClass.Local, widthMeters = 8f,
                        isShoreAccess = true
                    };
                    road.pointsXZ.Add(a);
                    road.pointsXZ.Add(c);
                    roads.Add(road);
                }
            }
        }

        private static void AddShoreRoads(List<RoadPolyline> roads, Surface surface, List<ShoreRun> runs,
            List<CityNamedArea> blocks, bool keepTownRuns = false)
        {
            var id = 500000;
            for (var r = 0; r < runs.Count; r++)
            {
                var run = runs[r];
                // A small ring around a lake or pond with no town inside is a decorative loop,
                // not a street; drop both arcs before either one gets connectors. A town's lake
                // frontage is not decorative: its blocks front that water.
                if (!keepTownRuns && IsSmallRingWithoutBlock(surface, run, runs, blocks))
                    continue;

                // Both ends still try to reach a street, but a short stub near the water reads as a
                // street turning across the shore; only a real connector is worth laying.
                AddConnector(roads, surface, blocks, run.Points[0], ref id, 120f);
                AddConnector(roads, surface, blocks, run.Points[run.Points.Count - 1], ref id, 120f);
                var road = new RoadPolyline
                {
                    id = id++,
                    roadClass = RoadClass.Local,
                    widthMeters = 8f,
                    isShoreAccess = true
                };
                road.pointsXZ.AddRange(run.Points);
                roads.Add(road);
            }
        }

        /// <summary>
        ///     Two arcs that share both ends form a ring. A small ring enclosing no block is a
        ///     lake- or pond-rim loop, not a street; the ocean ring is far larger and is kept.
        /// </summary>
        private static bool IsSmallRingWithoutBlock(Surface surface, ShoreRun run, List<ShoreRun> runs,
            List<CityNamedArea> blocks)
        {
            // A lakeside settlement with only a handful of blocks is built around that water: its
            // rim street is the town frontage, not a decorative loop. Cities and full towns keep
            // the R58 rule (they have many blocks).
            if (blocks.Count < 8)
                return false;
            if (run.Points.Count < 3)
                return false;
            for (var o = 0; o < runs.Count; o++)
            {
                if (o == runs.IndexOf(run))
                    continue;
                var other = runs[o].Points;
                if (other.Count < 3)
                    continue;
                if (Vector2.Distance(run.Points[0], other[^1]) > 40f ||
                    Vector2.Distance(run.Points[^1], other[0]) > 40f)
                    continue;
                var ring = new List<Vector2>(run.Points);
                ring.AddRange(other);
                // Only a large freshwater lake rim is the decorative round loop; a small pond
                // ring or a coastal ring carries the town's frontage and stays.
                if (RingArea(ring) < 50000f)
                    continue;
                var centroid = Vector2.zero;
                for (var p = 0; p < ring.Count; p++)
                    centroid += ring[p];
                centroid /= ring.Count;
                if (surface.ClassAtPoint(centroid) != WorldWaterClass.Lake)
                    continue;
                var inside = false;
                for (var b = 0; b < blocks.Count && !inside; b++)
                {
                    if (InsidePolygon(ring, blocks[b].centerXZ))
                        inside = true;
                    var outline = blocks[b].outlineXZ;
                    for (var p = 0; p < outline.Length && !inside; p++)
                        inside = InsidePolygon(ring, outline[p]);
                }

                if (!inside)
                    return true;
            }

            return false;
        }

        private static float RingArea(List<Vector2> points)
        {
            var area = 0f;
            for (int i = 0, j = points.Count - 1; i < points.Count; j = i++)
                area += points[j].x * points[i].y - points[i].x * points[j].y;
            return Mathf.Abs(area) * 0.5f;
        }

        private static bool InsidePolygon(List<Vector2> points, Vector2 point)
        {
            var inside = false;
            for (int i = 0, j = points.Count - 1; i < points.Count; j = i++)
            {
                var a = points[i];
                var b = points[j];
                if ((a.y > point.y) != (b.y > point.y) &&
                    point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }

            return inside;
        }

        /// <summary>The run ends may both point away from town; snap its nearest point to a block edge.</summary>
        private static bool SnapRunToTown(List<RoadPolyline> roads, Surface surface, List<CityNamedArea> blocks,
            ShoreRun run, ref int id)
        {
            var best = float.MaxValue;
            var from = run.Points[0];
            var target = from;
            for (var p = 0; p < run.Points.Count; p++)
            for (var b = 0; b < blocks.Count; b++)
            {
                var outline = blocks[b].outlineXZ;
                for (var i = 0; i < outline.Length; i++)
                {
                    var closest = ClosestOnSegment(run.Points[p], outline[i], outline[(i + 1) % outline.Length]);
                    var distance = Vector2.Distance(run.Points[p], closest);
                    if (distance >= best)
                        continue;
                    best = distance;
                    from = run.Points[p];
                    target = closest;
                }
            }

            if (best > DanglingSnapMeters || best < 2f)
                return false;
            var road = new RoadPolyline
            {
                id = id++, roadClass = RoadClass.Local, widthMeters = 8f, isShoreAccess = true
            };
            road.pointsXZ.Add(from);
            road.pointsXZ.Add(target);
            roads.Add(road);
            return true;
        }

        /// <summary>A connector to a block outline is not a street; the run is dropped instead.</summary>
        private static bool AddConnector(List<RoadPolyline> roads, Surface surface, List<CityNamedArea> blocks,
            Vector2 end, ref int id, float minLength = 2f)
        {
            var best = float.MaxValue;
            var target = end;
            // A grid street node is the real connection; a block outline point can sit half a
            // street away from the road it fronts, leaving the shore run as its own component.
            for (var r = 0; r < roads.Count; r++)
            {
                var gridRoad = roads[r];
                if (gridRoad.isShoreAccess || gridRoad.pointsXZ.Count < 2)
                    continue;
                for (var i = 1; i < gridRoad.pointsXZ.Count; i++)
                {
                    var closest = ClosestOnSegment(end, gridRoad.pointsXZ[i - 1], gridRoad.pointsXZ[i]);
                    var distance = Vector2.Distance(end, closest);
                    if (distance >= best)
                        continue;
                    best = distance;
                    target = closest;
                }
            }

            // A block outline is the fallback: the network pass then joins the run to the grid.
            if (best > DanglingSnapMeters)
            {
                best = float.MaxValue;
                for (var b = 0; b < blocks.Count; b++)
                {
                    var outline = blocks[b].outlineXZ;
                    for (var i = 0; i < outline.Length; i++)
                    {
                        var closest = ClosestOnSegment(end, outline[i], outline[(i + 1) % outline.Length]);
                        var distance = Vector2.Distance(end, closest);
                        if (distance >= best)
                            continue;
                        best = distance;
                        target = closest;
                    }
                }
            }

            if (best > DanglingSnapMeters || best < minLength)
                return false;
            var road = new RoadPolyline
            {
                id = id++, roadClass = RoadClass.Local, widthMeters = 8f, isShoreAccess = true
            };
            road.pointsXZ.Add(end);
            road.pointsXZ.Add(target);
            roads.Add(road);
            return true;
        }
    }
}