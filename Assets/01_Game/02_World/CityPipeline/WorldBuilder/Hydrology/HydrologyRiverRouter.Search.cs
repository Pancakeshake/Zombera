using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     The search half of the whole-course river router: a bounded 8-neighbour A* over the routable surface
    ///     whose goal is the SET of ocean-frontier cells, so one search finds the whole course from source to sea.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     DETERMINISM IS A CONTRACT, exactly as it is for the pad router: the result feeds a fingerprint that
    ///     decides whether a build mutates the scene. The neighbour order is a fixed table, the heap breaks ties
    ///     all the way down (f, then h, then g, then cell index), and nothing iterates a Dictionary or a HashSet.
    ///     </para>
    ///     <para>
    ///     MULTI-GOAL, not "a point". Any frontier cell ends the search, and the heuristic is a precomputed
    ///     king-move distance to the nearest of them, which stays admissible because every step costs at least one
    ///     and every penalty is additive and non-negative.
    ///     </para>
    /// </remarks>
    internal static class HydrologyRiverSearch
    {
        private const float StraightStep = 1f;
        private const float DiagonalStep = 1.4142136f;

        /// <summary>
        ///     Fixed neighbour order: E, NE, N, NW, W, SW, S, SE. Part of the contract - it is the first tie-break
        ///     the search applies, so changing the order changes every route.
        /// </summary>
        private static readonly int[] StepX = { 1, 1, 0, -1, -1, -1, 0, 1 };
        private static readonly int[] StepZ = { 0, 1, 1, 1, 0, -1, -1, -1 };

        /// <summary>The rectangular region the search may expand into, in cells.</summary>
        internal readonly struct SearchWindow
        {
            public readonly int MinX;
            public readonly int MinZ;
            public readonly int MaxX;
            public readonly int MaxZ;

            public SearchWindow(int minX, int minZ, int maxX, int maxZ)
            {
                MinX = minX;
                MinZ = minZ;
                MaxX = maxX;
                MaxZ = maxZ;
            }

            public bool Contains(int x, int z) =>
                x >= MinX && z >= MinZ && x <= MaxX && z <= MaxZ;
        }

        /// <summary>A search result: the cell path from the source to the first goal it reached.</summary>
        internal readonly struct SearchResult
        {
            public readonly List<Vector2Int> Path;
            public readonly int Expanded;
            public readonly int GoalIndex;

            public SearchResult(List<Vector2Int> path, int expanded, int goalIndex)
            {
                Path = path;
                Expanded = expanded;
                GoalIndex = goalIndex;
            }
        }

        internal static bool TryFindRoute(
            RiverRouteContext context,
            RiverRouteRequest request,
            float[] lateralMeters,
            Vector2Int sourceCell,
            in SearchWindow window,
            out SearchResult result,
            out string error)
        {
            result = default;
            error = null;
            var field = context.Field;
            if (!context.InField(sourceCell.x, sourceCell.y))
            {
                error = "route source falls outside the hydrology grid";
                return false;
            }

            var count = field.Width * field.Height;
            var state = new SearchState(context, request, lateralMeters, count, window);
            var sourceIndex = context.Index(sourceCell.x, sourceCell.y);
            if (context.IsHard(sourceIndex))
            {
                error = "route source sits inside a hard obstacle";
                return false;
            }

            state.Push(sourceIndex, sourceIndex, 0f, -1);
            var expanded = 0;
            var budget = Mathf.Max(1000, request.Profile.RouteSearchBudget);

            while (!state.IsEmpty)
            {
                var current = state.Pop();
                if (state.IsClosed(current.Cell))
                    continue;
                state.Close(current.Cell);

                if (context.IsGoal(current.Cell))
                {
                    result = new SearchResult(state.Reconstruct(current.Cell), expanded, current.Cell);
                    return true;
                }

                if (++expanded > budget)
                {
                    error = "route search exceeded its " + budget + " state budget";
                    return false;
                }

                state.Expand(current);
            }

            error = "no route reaches the ocean within the search window";
            return false;
        }

        private readonly struct HeapEntry
        {
            public readonly float F;
            public readonly float H;
            public readonly float G;
            public readonly int Cell;

            public HeapEntry(float f, float h, float g, int cell)
            {
                F = f;
                H = h;
                G = g;
                Cell = cell;
            }
        }

        /// <summary>Binary min-heap with a total order, so equal-cost paths never resolve by insertion timing.</summary>
        private sealed class MinHeap
        {
            private readonly List<HeapEntry> _items = new();

            public bool IsEmpty => _items.Count == 0;

            public void Push(in HeapEntry entry)
            {
                _items.Add(entry);
                var index = _items.Count - 1;
                while (index > 0)
                {
                    var parent = (index - 1) / 2;
                    if (!Precedes(_items[index], _items[parent]))
                        break;
                    (_items[index], _items[parent]) = (_items[parent], _items[index]);
                    index = parent;
                }
            }

            public HeapEntry Pop()
            {
                var root = _items[0];
                var last = _items.Count - 1;
                _items[0] = _items[last];
                _items.RemoveAt(last);

                var index = 0;
                while (true)
                {
                    var left = 2 * index + 1;
                    if (left >= _items.Count)
                        break;
                    var right = left + 1;
                    var best = right < _items.Count && Precedes(_items[right], _items[left]) ? right : left;
                    if (!Precedes(_items[best], _items[index]))
                        break;
                    (_items[index], _items[best]) = (_items[best], _items[index]);
                    index = best;
                }

                return root;
            }

            private static bool Precedes(in HeapEntry a, in HeapEntry b)
            {
                if (a.F != b.F)
                    return a.F < b.F;
                if (a.H != b.H)
                    return a.H < b.H;
                if (a.G != b.G)
                    return a.G < b.G;
                return a.Cell < b.Cell;
            }
        }

        /// <summary>All per-search state. One instance per route attempt; nothing is shared or cached across attempts.</summary>
        private sealed class SearchState
        {
            private readonly RiverRouteContext _context;
            private readonly RiverRouteRequest _request;
            private readonly float[] _lateralMeters;
            private readonly SearchWindow _window;
            private readonly float[] _g;
            private readonly int[] _cameFrom;
            private readonly sbyte[] _dirIn;
            private readonly bool[] _closed;
            private readonly MinHeap _heap = new();

            public SearchState(
                RiverRouteContext context,
                RiverRouteRequest request,
                float[] lateralMeters,
                int count,
                in SearchWindow window)
            {
                _context = context;
                _request = request;
                _lateralMeters = lateralMeters;
                _window = window;
                _g = new float[count];
                _cameFrom = new int[count];
                _dirIn = new sbyte[count];
                _closed = new bool[count];
                for (var i = 0; i < count; i++)
                {
                    _g[i] = float.MaxValue;
                    _cameFrom[i] = -1;
                    _dirIn[i] = -1;
                }
            }

            public bool IsEmpty => _heap.IsEmpty;

            public bool IsClosed(int cell) => _closed[cell];

            public void Close(int cell) => _closed[cell] = true;

            public void Push(int cell, int from, float g, int direction)
            {
                _g[cell] = g;
                _cameFrom[cell] = from;
                _dirIn[cell] = unchecked((sbyte)direction);
                var h = _context.Heuristic(cell);
                _heap.Push(new HeapEntry(g + h, h, g, cell));
            }

            public HeapEntry Pop() => _heap.Pop();

            /// <summary>
            ///     Relaxes every in-window neighbour. An ocean cell that is NOT a frontier goal is blocked, so the
            ///     only way into the sea is the shoreline crossing the mouth will be resolved on.
            /// </summary>
            public void Expand(in HeapEntry current)
            {
                var field = _context.Field;
                var fromX = current.Cell % field.Width;
                var fromZ = current.Cell / field.Width;

                for (var direction = 0; direction < 8; direction++)
                {
                    var nextX = fromX + StepX[direction];
                    var nextZ = fromZ + StepZ[direction];
                    if (!_window.Contains(nextX, nextZ) || !_context.InField(nextX, nextZ))
                        continue;

                    var next = _context.Index(nextX, nextZ);
                    if (_context.IsHard(next) || _closed[next] || IsBlockedOcean(next))
                        continue;

                    // THE CASCADE GUARD. A step that falls further than any river may fall in one cell is a cliff, and
                    // letting the route take it is what produces a chasm: the surface is solved non-increasing
                    // downstream, so the upper control is pinned to the level below and the carve has to reach it.
                    if (IsCascade(current.Cell, next))
                        continue;

                    var straight = direction % 2 == 0;
                    var step = straight ? StraightStep : DiagonalStep;
                    var candidate = current.G + StepCost(current.Cell, next, direction, step);
                    if (candidate >= _g[next])
                        continue;

                    Push(next, current.Cell, candidate, direction);
                }
            }

            private bool IsBlockedOcean(int cell) =>
                IsOcean(cell) && !_context.IsGoal(cell);

            /// <summary>True when entering <paramref name="to" /> from <paramref name="from" /> falls like a cliff.</summary>
            private bool IsCascade(int from, int to)
            {
                var limit = _request.Profile.RouteMaxStepDropMeters;
                if (limit <= 0f)
                    return false;
                return _context.GroundY(from) - _context.GroundY(to) > limit;
            }

            private bool IsOcean(int cell) =>
                _request.OceanMask != null &&
                cell < _request.OceanMask.Length &&
                _request.OceanMask[cell];

            /// <summary>
            ///     The full penalty model for one transition: apron avoidance, uphill resistance, lateral deviation
            ///     from the authored course, and heading change. Only the RATIOS matter; the base step keeps the
            ///     search admissible against the king-move heuristic.
            /// </summary>
            private float StepCost(int from, int to, int direction, float step)
            {
                var cost = step;
                var profile = _request.Profile;

                if (_context.Apron != null && to < _context.Apron.Length && _context.Apron[to])
                    cost += profile.RouteApronPenaltyPerMeter * step;

                var rise = _context.GroundY(to) - _context.GroundY(from);
                if (rise > 0f)
                    cost += (_request.UphillPenaltyOverride ?? profile.RouteUphillPenaltyPerMeter) * rise * step;

                // Local relief, so a route prefers gentle ground. Without it a cliff costs nothing at all: the route
                // simply follows the top of the wall downhill.
                cost += profile.RouteReliefPenaltyPerMeter * _context.Relief(to) * step;

                if (_lateralMeters != null)
                    cost += (_request.LateralPenaltyOverride ?? profile.RouteLateralPenaltyPerMeter) *
                        _lateralMeters[to] * step;

                var incoming = _dirIn[from];
                if (incoming >= 0)
                    cost += profile.RouteTurnPenaltyPer45Degrees * TurnSteps(incoming, direction);

                return cost;
            }

            private static int TurnSteps(int from, int to)
            {
                var difference = Mathf.Abs(to - from) % 8;
                return Mathf.Min(difference, 8 - difference);
            }

            public List<Vector2Int> Reconstruct(int goalCell)
            {
                var field = _context.Field;
                var path = new List<Vector2Int>();
                var cell = goalCell;
                var guard = field.Width * field.Height + 8;
                while (cell >= 0 && guard-- > 0)
                {
                    path.Add(new Vector2Int(cell % field.Width, cell / field.Width));
                    var previous = _cameFrom[cell];
                    if (previous == cell)
                        break;
                    cell = previous;
                }

                path.Reverse();
                return path;
            }
        }
    }
}
