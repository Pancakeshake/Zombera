using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// The search half of <see cref="HydrologyPadRouting"/>: a bounded 8-neighbour A* whose heap breaks ties
    /// all the way down to the cell index, so an identical world always yields an identical detour.
    /// </summary>
    public static partial class HydrologyPadRouting
    {
        /// <summary>
        ///     Routes the obstructed span <paramref name="lo" />..<paramref name="hi" /> and appends the detour's
        ///     interior control points, interpolating width and depth across the bend.
        /// </summary>
        private static bool TryAppendDetour(
            List<Vector2> points,
            List<float> widths,
            List<float> depths,
            in RoutingRequest request,
            bool[] hard,
            bool[] apron,
            int lo,
            int hi,
            out string error)
        {
            error = null;
            var field = request.Field;
            var entryIndex = lo - 1;
            var exitIndex = hi + 1;
            var entryXZ = request.Course[entryIndex];
            var exitXZ = request.Course[exitIndex];

            if (!TrySearch(
                    request, hard, apron,
                    CellOf(field, entryXZ), CellOf(field, exitXZ),
                    out var path, out error))
                return false;

            // path[0] and path[^1] are the authored controls' own cells, so they are represented by the authored
            // positions and only the interior cells are inserted between them.
            var interior = path.Count - 2;
            if (interior <= 0)
            {
                error = "detour for span " + lo + ".." + hi + " produced no control points";
                return false;
            }

            var entryWidth = WidthAt(request.Widths, entryIndex);
            var exitWidth = WidthAt(request.Widths, exitIndex);
            var entryDepth = DepthAt(request.Depths, entryIndex);
            var exitDepth = DepthAt(request.Depths, exitIndex);

            var total = 0f;
            for (var i = 1; i < path.Count; i++)
                total += Vector2.Distance(
                    PathPosition(field, path, i - 1, entryXZ, exitXZ),
                    PathPosition(field, path, i, entryXZ, exitXZ));

            // Arc-length fraction, not index fraction: a bend with unequal leg lengths must not jump the width.
            var travelled = 0f;
            for (var i = 1; i < path.Count - 1; i++)
            {
                travelled += Vector2.Distance(
                    PathPosition(field, path, i - 1, entryXZ, exitXZ),
                    PathPosition(field, path, i, entryXZ, exitXZ));
                var t = total > 0.0001f ? Mathf.Clamp01(travelled / total) : 0f;
                points.Add(field.CellCenterXZ(path[i].x, path[i].y));
                widths.Add(Mathf.Lerp(entryWidth, exitWidth, t));
                depths.Add(Mathf.Lerp(entryDepth, exitDepth, t));
            }

            return true;
        }

        /// <summary>World position of a path index: the authored ends, cell centres in between.</summary>
        private static Vector2 PathPosition(
            LandformField field, List<Vector2Int> path, int index, Vector2 entryXZ, Vector2 exitXZ)
        {
            if (index <= 0)
                return entryXZ;
            if (index >= path.Count - 1)
                return exitXZ;
            return field.CellCenterXZ(path[index].x, path[index].y);
        }

        /// <summary>Same cell arithmetic as <c>HydrologyPadProtection.PositionBlocked</c>, deliberately.</summary>
        private static Vector2Int CellOf(LandformField field, Vector2 worldXZ) => new(
            Mathf.FloorToInt((worldXZ.x - field.OriginXZ.x) / field.CellSize),
            Mathf.FloorToInt((worldXZ.y - field.OriginXZ.y) / field.CellSize));

        private static float WidthAt(float[] widths, int index) =>
            widths != null && index >= 0 && index < widths.Length ? widths[index] : 0f;

        private static float DepthAt(float[] depths, int index) =>
            depths != null && index >= 0 && index < depths.Length ? depths[index] : 0f;

        private static bool TrySearch(
            in RoutingRequest request,
            bool[] hard,
            bool[] apron,
            Vector2Int entryCell,
            Vector2Int exitCell,
            out List<Vector2Int> path,
            out string error)
        {
            path = null;
            error = null;
            var field = request.Field;
            if (!InField(field, entryCell) || !InField(field, exitCell))
            {
                error = "detour endpoints fall outside the hydrology grid";
                return false;
            }

            var context = SearchContext.Create(field, hard, apron, entryCell, exitCell);
            var size = context.Width * context.Height;
            context.Allocate(size);

            var startLocal = context.Local(entryCell);
            var goalLocal = context.Local(exitCell);
            var startHeuristic = context.Heuristic(entryCell);
            context.G[startLocal] = 0f;
            context.Heap.Push(new HeapEntry
            {
                F = startHeuristic,
                H = startHeuristic,
                G = 0f,
                Cell = startLocal
            });

            var expanded = 0;
            while (!context.Heap.IsEmpty)
            {
                var current = context.Heap.Pop();
                if (context.Closed[current.Cell])
                    continue;

                context.Closed[current.Cell] = true;
                if (current.Cell == goalLocal)
                {
                    path = context.Reconstruct(startLocal, goalLocal);
                    return true;
                }

                if (++expanded > MaxSearchStates)
                {
                    error = "detour search exceeded its " + MaxSearchStates + " state budget";
                    return false;
                }

                Expand(context, current);
            }

            error = "no detour exists within " + MaxDetourMeters.ToString("F0") + "m of the obstructed span";
            return false;
        }

        private static void Expand(SearchContext context, in HeapEntry current)
        {
            var from = context.CellOfLocal(current.Cell);
            for (var direction = 0; direction < 8; direction++)
            {
                var next = new Vector2Int(from.x + StepX[direction], from.y + StepZ[direction]);
                if (!context.InWindow(next) || context.IsHard(next))
                    continue;

                var local = context.Local(next);
                if (context.Closed[local])
                    continue;

                var straight = direction % 2 == 0;
                var step = straight ? StraightStep : DiagonalStep;
                var candidate = current.G + context.StepCost(from, next, direction, step);
                if (candidate >= context.G[local])
                    continue;

                context.G[local] = candidate;
                context.CameFrom[local] = current.Cell;
                context.DirIn[local] = direction;
                var heuristic = context.Heuristic(next);
                context.Heap.Push(new HeapEntry
                {
                    F = candidate + heuristic,
                    H = heuristic,
                    G = candidate,
                    Cell = local
                });
            }
        }

        private static bool InField(LandformField field, Vector2Int cell) =>
            cell.x >= 0 && cell.y >= 0 && cell.x < field.Width && cell.y < field.Height;

        /// <summary>Minimal number of 45-degree steps between two of the eight headings.</summary>
        private static int TurnSteps(int from, int to)
        {
            var difference = Mathf.Abs(to - from) % 8;
            return Mathf.Min(difference, 8 - difference);
        }

        private struct HeapEntry
        {
            public float F;
            public float H;
            public float G;
            public int Cell;
        }

        /// <summary>
        ///     Binary min-heap with a total order. <see cref="Precedes"/> compares f, then h, then g, then the
        ///     cell index, so two paths of equal cost never resolve by insertion timing.
        /// </summary>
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

        /// <summary>Search state: the window, the arrays, and everything the cost model needs.</summary>
        private sealed class SearchContext
        {
            private LandformField _field;
            private bool[] _hard;
            private bool[] _apron;
            private Vector2Int _entryCell;
            private Vector2Int _exitCell;
            private Vector2 _entryXZ;
            private Vector2 _chord;
            private float _chordLengthSq;

            public int MinX;
            public int MinZ;
            public int Width;
            public int Height;

            public float[] G;
            public int[] CameFrom;
            public int[] DirIn;
            public bool[] Closed;
            public MinHeap Heap;

            public static SearchContext Create(
                LandformField field,
                bool[] hard,
                bool[] apron,
                Vector2Int entryCell,
                Vector2Int exitCell)
            {
                var margin = Mathf.CeilToInt(MaxDetourMeters / Mathf.Max(0.01f, field.CellSize));
                var minX = Mathf.Max(0, Mathf.Min(entryCell.x, exitCell.x) - margin);
                var minZ = Mathf.Max(0, Mathf.Min(entryCell.y, exitCell.y) - margin);
                var maxX = Mathf.Min(field.Width - 1, Mathf.Max(entryCell.x, exitCell.x) + margin);
                var maxZ = Mathf.Min(field.Height - 1, Mathf.Max(entryCell.y, exitCell.y) + margin);

                var entryXZ = field.CellCenterXZ(entryCell.x, entryCell.y);
                var exitXZ = field.CellCenterXZ(exitCell.x, exitCell.y);
                var chord = exitXZ - entryXZ;

                return new SearchContext
                {
                    _field = field,
                    _hard = hard,
                    _apron = apron,
                    _entryCell = entryCell,
                    _exitCell = exitCell,
                    _entryXZ = entryXZ,
                    _chord = chord,
                    _chordLengthSq = chord.sqrMagnitude,
                    MinX = minX,
                    MinZ = minZ,
                    Width = maxX - minX + 1,
                    Height = maxZ - minZ + 1,
                    Heap = new MinHeap()
                };
            }

            public void Allocate(int size)
            {
                G = new float[size];
                CameFrom = new int[size];
                DirIn = new int[size];
                Closed = new bool[size];
                for (var i = 0; i < size; i++)
                {
                    G[i] = float.MaxValue;
                    CameFrom[i] = -1;
                    DirIn[i] = -1;
                }
            }

            public int Local(Vector2Int cell) => (cell.y - MinZ) * Width + (cell.x - MinX);

            public Vector2Int CellOfLocal(int local) =>
                new(MinX + local % Width, MinZ + local / Width);

            public bool InWindow(Vector2Int cell) =>
                cell.x >= MinX && cell.y >= MinZ && cell.x < MinX + Width && cell.y < MinZ + Height;

            /// <summary>
            ///     The inflated pad wall. Every control the router replaces is outside it, so the whole detour -
            ///     not merely its middle - keeps the swept trench width clear of the pad.
            /// </summary>
            public bool IsHard(Vector2Int cell) =>
                cell != _entryCell && cell != _exitCell && _hard[_field.Index(cell.x, cell.y)];

            public float GroundHeight(Vector2Int cell) => _field.WorldHeights[_field.Index(cell.x, cell.y)];

            /// <summary>Straight-line cell distance to the exit. Admissible: every step costs at least 1.</summary>
            public float Heuristic(Vector2Int cell)
            {
                var dx = cell.x - _exitCell.x;
                var dz = cell.y - _exitCell.y;
                return Mathf.Sqrt(dx * dx + dz * dz) * StraightStep;
            }

            /// <summary>Perpendicular distance from a cell centre to the entry-to-exit chord, in metres.</summary>
            public float LateralMeters(Vector2Int cell)
            {
                var point = _field.CellCenterXZ(cell.x, cell.y);
                if (_chordLengthSq <= 0.0001f)
                    return Vector2.Distance(point, _entryXZ);
                var t = Mathf.Clamp01(Vector2.Dot(point - _entryXZ, _chord) / _chordLengthSq);
                return Vector2.Distance(point, _entryXZ + t * _chord);
            }

            /// <summary>
            ///     The full penalty model for one transition: apron avoidance, uphill resistance, lateral
            ///     deviation from the authored route, and heading change.
            /// </summary>
            public float StepCost(Vector2Int from, Vector2Int to, int direction, float step)
            {
                var cost = step;
                if (_apron != null && _apron[_field.Index(to.x, to.y)])
                    cost += ApronPenaltyPerMeter * step;

                var rise = GroundHeight(to) - GroundHeight(from);
                if (rise > 0f)
                    cost += UphillPenaltyPerMeter * rise * step;

                cost += LateralPenaltyPerMeter * LateralMeters(to) * step;

                var incoming = DirIn[Local(from)];
                if (incoming >= 0)
                    cost += TurnPenaltyPer45Degrees * TurnSteps(incoming, direction);
                return cost;
            }

            public List<Vector2Int> Reconstruct(int startLocal, int goalLocal)
            {
                var path = new List<Vector2Int>();
                var local = goalLocal;
                var guard = Width * Height + 8;
                while (local >= 0 && guard-- > 0)
                {
                    path.Add(CellOfLocal(local));
                    if (local == startLocal)
                        break;
                    local = CameFrom[local];
                }

                path.Reverse();
                return path;
            }
        }
    }
}
