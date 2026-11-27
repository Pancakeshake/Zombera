using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // WorldRegionalSitePlanner partial: a coarse cost grid and shortest routes for transmission lines.
    public static partial class WorldRegionalSitePlanner
    {
        private const float RouteToleranceMeters = 60f;
        private const float RouteSampleStepMeters = 25f;
        private static readonly Vector2Int[] RouteSteps =
        {
            new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1),
            new Vector2Int(1, 1), new Vector2Int(1, -1), new Vector2Int(-1, 1), new Vector2Int(-1, -1)
        };

        private sealed class PowerRouteGrid
        {
            public const float CellSizeMeters = 100f;
            public readonly int Nx;
            public readonly int Nz;
            public readonly Vector2 Origin;
            public readonly float[] Cost;

            public PowerRouteGrid(in RegionalSiteContext context)
            {
                var hydrology = context.Hydrology;
                Origin = hydrology.OriginXZ;
                Nx = Mathf.Max(1, Mathf.CeilToInt(hydrology.Width * hydrology.CellSizeMeters / CellSizeMeters));
                Nz = Mathf.Max(1, Mathf.CeilToInt(hydrology.Height * hydrology.CellSizeMeters / CellSizeMeters));
                Cost = new float[Nx * Nz];
                for (var z = 0; z < Nz; z++)
                for (var x = 0; x < Nx; x++)
                    Cost[z * Nx + x] = RouteCellCost(in context, new Vector2(
                        Origin.x + (x + 0.5f) * CellSizeMeters,
                        Origin.y + (z + 0.5f) * CellSizeMeters));
            }

            public int CellOf(Vector2 point)
            {
                var x = Mathf.Clamp(Mathf.FloorToInt((point.x - Origin.x) / CellSizeMeters), 0, Nx - 1);
                var z = Mathf.Clamp(Mathf.FloorToInt((point.y - Origin.y) / CellSizeMeters), 0, Nz - 1);
                return z * Nx + x;
            }

            public Vector2 CenterOf(int cell)
            {
                var x = cell % Nx;
                var z = cell / Nx;
                return new Vector2(Origin.x + (x + 0.5f) * CellSizeMeters,
                    Origin.y + (z + 0.5f) * CellSizeMeters);
            }
        }

        private static float RouteCellCost(in RegionalSiteContext context, Vector2 center)
        {
            if (InsideCityFootprint(context.Sites, center, PylonCityClearance))
                return float.PositiveInfinity;
            if (!IsDry(in context, center, 0f))
                return 6f;
            var dx = Mathf.Abs(HeightAt(in context, center + new Vector2(50f, 0f)) -
                               HeightAt(in context, center - new Vector2(50f, 0f))) / 100f;
            var dz = Mathf.Abs(HeightAt(in context, center + new Vector2(0f, 50f)) -
                               HeightAt(in context, center - new Vector2(0f, 50f))) / 100f;
            var slope = (dx + dz) * 0.5f;
            var fringe = InsideCityFootprint(context.Sites, center, 0f, TownFringeScale) ? TownFringeCost : 0f;
            return 1f + Mathf.Min(4f, slope * 10f) + fringe;
        }

        private static void Dijkstra(PowerRouteGrid grid, int startCell, out float[] dist, out int[] prev)
        {
            var count = grid.Cost.Length;
            dist = new float[count];
            prev = new int[count];
            for (var i = 0; i < count; i++)
            {
                dist[i] = float.PositiveInfinity;
                prev[i] = -1;
            }
            if (startCell < 0 || startCell >= count)
                return;
            dist[startCell] = 0f;
            prev[startCell] = startCell;
            var open = new SortedSet<(float Distance, int Cell)>();
            open.Add((0f, startCell));
            while (open.Count > 0)
            {
                var current = open.Min;
                open.Remove(current);
                if (current.Distance > dist[current.Cell])
                    continue;
                RelaxRouteCell(grid, current.Cell, current.Distance, dist, prev, open);
            }
        }

        private static void RelaxRouteCell(PowerRouteGrid grid, int cell, float distance, float[] dist, int[] prev,
            SortedSet<(float Distance, int Cell)> open)
        {
            var x = cell % grid.Nx;
            var z = cell / grid.Nx;
            foreach (var step in RouteSteps)
            {
                var nx = x + step.x;
                var nz = z + step.y;
                if (nx < 0 || nz < 0 || nx >= grid.Nx || nz >= grid.Nz)
                    continue;
                var next = nz * grid.Nx + nx;
                if (float.IsPositiveInfinity(grid.Cost[next]))
                    continue;
                var length = step.x == 0 || step.y == 0
                    ? PowerRouteGrid.CellSizeMeters
                    : PowerRouteGrid.CellSizeMeters * 1.41421356f;
                var nextDistance = distance + (grid.Cost[cell] + grid.Cost[next]) * 0.5f * length;
                if (!(nextDistance < dist[next]))
                    continue;
                if (!float.IsPositiveInfinity(dist[next]))
                    open.Remove((dist[next], next));
                dist[next] = nextDistance;
                prev[next] = cell;
                open.Add((nextDistance, next));
            }
        }

        private static List<int> RoutePath(PowerRouteGrid grid, int[] prev, int targetCell)
        {
            var path = new List<int>();
            if (prev == null || targetCell < 0 || targetCell >= grid.Cost.Length || prev[targetCell] < 0)
                return path;
            var cell = targetCell;
            while (true)
            {
                path.Add(cell);
                var parent = prev[cell];
                if (parent == cell)
                    break;
                if (parent < 0 || path.Count > prev.Length)
                {
                    path.Clear();
                    return path;
                }
                cell = parent;
            }
            path.Reverse();
            return path;
        }

        private static List<Vector2> SimplifyRoute(PowerRouteGrid grid, Vector2 a, Vector2 b, List<int> cells)
        {
            var result = new List<Vector2>();
            if (cells == null || cells.Count == 0)
                return result;
            var points = new List<Vector2>(cells.Count + 2) { a };
            foreach (var cell in cells)
                points.Add(grid.CenterOf(cell));
            points.Add(b);
            AddSimplifiedRoute(grid, points, 0, points.Count - 1, result);
            result.Add(b);
            return result;
        }

        private static void AddSimplifiedRoute(PowerRouteGrid grid, List<Vector2> points, int first, int last,
            List<Vector2> result)
        {
            if (last - first <= 1)
            {
                result.Add(points[first]);
                return;
            }
            var farthest = first;
            var maxDeviation = 0f;
            for (var i = first + 1; i < last; i++)
            {
                var deviation = Mathf.Sqrt(CampDistanceToSegmentSq(points[i], points[first], points[last]));
                if (deviation <= maxDeviation)
                    continue;
                maxDeviation = deviation;
                farthest = i;
            }
            if (maxDeviation <= RouteToleranceMeters && RouteSegmentIsFinite(grid, points[first], points[last]))
            {
                result.Add(points[first]);
                return;
            }
            var split = maxDeviation <= RouteToleranceMeters ? (first + last) / 2 : farthest;
            AddSimplifiedRoute(grid, points, first, split, result);
            AddSimplifiedRoute(grid, points, split, last, result);
        }

        private static bool RouteSegmentIsFinite(PowerRouteGrid grid, Vector2 a, Vector2 b)
        {
            var length = Vector2.Distance(a, b);
            var steps = Mathf.Max(1, Mathf.CeilToInt(length / RouteSampleStepMeters));
            for (var i = 0; i <= steps; i++)
            {
                var point = Vector2.Lerp(a, b, i / (float)steps);
                if (float.IsPositiveInfinity(grid.Cost[grid.CellOf(point)]))
                    return false;
            }
            return true;
        }
    }
}
