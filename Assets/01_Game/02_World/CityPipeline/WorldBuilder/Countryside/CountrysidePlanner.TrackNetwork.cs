using System.Collections.Generic;
using UnityEngine;
namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CountrysidePlanner
    {
        private const float TrackSlopeScaleDeg = 8f;
        private const float TrackInteriorCost = 3f;
        private const float TrackSimplifyCells = 1f;
        // Road cells sit outside every territory; a track may cross one, but running along it costs far more than a field edge.
        private const float TrackRoadCrossCost = 10f;
        private static readonly int[] TrackDx = { 1, -1, 0, 0, 1, 1, -1, -1 };
        private static readonly int[] TrackDz = { 0, 0, 1, -1, 1, -1, 1, -1 };

        private struct Gate { public int Field; public int Cell; public float Cost; }

        private sealed class TrackSearch
        {
            private readonly Context _context;
            private readonly float[] _cost;
            private readonly int[] _parent;
            private readonly bool[] _visited;
            private readonly bool[] _tracked;
            private readonly bool[] _gateSeen;
            private readonly List<int> _touched = new List<int>();
            private readonly List<int> _trackedCells = new List<int>();
            private readonly List<float> _heapCost = new List<float>();
            private readonly List<int> _heapCell = new List<int>();
            private readonly List<Gate> _gates = new List<Gate>();
            private readonly List<int> _path = new List<int>();
            private readonly List<Vector2> _raw = new List<Vector2>();
            private readonly BoundaryTrace _trace;
            public TrackSearch(Context context)
            {
                _context = context;
                var count = context.Cw * context.Ch;
                _cost = new float[count];
                for (var i = 0; i < count; i++)
                    _cost[i] = float.MaxValue;
                _parent = new int[count];
                _visited = new bool[count];
                _tracked = new bool[count];
                _gateSeen = new bool[count];
                _trace = new BoundaryTrace(context);
            }
            public void Build()
            {
                foreach (var farm in _context.Farms)
                {
                    var start = CellAt(_context, farm.Center);
                    if (start < 0)
                        continue;
                    Search(farm, start);
                    if (_gates.Count == 0)
                        start = SearchFromYardEdge(farm);
                    _gates.Sort(CompareGates);
                    BuildFarmTracks(farm, start);
                    Reset();
                }
            }
            private void Search(Farm farm, int start)
            {
                _heapCost.Clear();
                _heapCell.Clear();
                _gates.Clear();
                Seed(start);
                Drain(farm, start);
            }

            private void Seed(int cell)
            {
                _cost[cell] = 0f;
                _parent[cell] = -1;
                _touched.Add(cell);
                Push(0f, cell);
            }

            private void Drain(Farm farm, int start)
            {
                while (_heapCell.Count > 0)
                {
                    var cell = Pop(out var cost);
                    if (_visited[cell])
                        continue;
                    _visited[cell] = true;
                    AddGate(farm, cell, cost);
                    Expand(farm, start, cell, cost);
                }
            }
            private void AddGate(Farm farm, int cell, float cost)
            {
                var field = _context.FieldOf[cell];
                if (field < 0 || _context.FarmOf[cell] != farm.Id || _gateSeen[field])
                    return;
                _gateSeen[field] = true;
                _gates.Add(new Gate { Field = field, Cell = cell, Cost = cost });
            }
            private void Expand(Farm farm, int start, int cell, float cost)
            {
                var x = cell % _context.Cw;
                var z = cell / _context.Cw;
                for (var i = 0; i < TrackDx.Length; i++)
                    TryStep(farm, start, x, z, TrackDx[i], TrackDz[i], cost);
            }
            private void TryStep(Farm farm, int start, int x, int z, int dx, int dz, float cost)
            {
                var tx = x + dx;
                var tz = z + dz;
                if (tx < 0 || tz < 0 || tx >= _context.Cw || tz >= _context.Ch)
                    return;
                var target = tz * _context.Cw + tx;
                if (!TrackArea(farm.Id, start, target) || _visited[target])
                    return;
                if (dx != 0 && dz != 0 &&
                    (!TrackArea(farm.Id, start, z * _context.Cw + tx) ||
                     !TrackArea(farm.Id, start, tz * _context.Cw + x)))
                    return;
                var step = dx != 0 && dz != 0 ? _context.Cell * 1.4142f : _context.Cell;
                var next = cost + step * (1f + _context.Slope[target] / TrackSlopeScaleDeg) *
                    (_context.RoadCell[target] ? TrackRoadCrossCost :
                        OnFieldEdge(_context, target) ? 1f : TrackInteriorCost);
                if (next >= _cost[target])
                    return;
                if (_cost[target] == float.MaxValue)
                    _touched.Add(target);
                _cost[target] = next;
                _parent[target] = z * _context.Cw + x;
                Push(next, target);
            }
            private bool TrackArea(int farmId, int start, int cell) =>
                (cell == start || !_context.YardCell[cell]) &&
                (cell == start || _context.FarmOf[cell] == farmId || _context.RoadCell[cell]);
            // A yard its buildings box in: this farm's tracks leave from the field cells around the yard instead.
            private int SearchFromYardEdge(Farm farm)
            {
                Reset();
                _heapCost.Clear();
                _heapCell.Clear();
                _gates.Clear();
                foreach (var cell in farm.YardCells)
                    SeedYardNeighbours(farm, cell);
                Drain(farm, -1);
                return -1;
            }

            private void SeedYardNeighbours(Farm farm, int cell)
            {
                var x = cell % _context.Cw;
                var z = cell / _context.Cw;
                for (var i = 0; i < 4; i++)
                {
                    var tx = x + TrackDx[i];
                    var tz = z + TrackDz[i];
                    if (tx < 0 || tz < 0 || tx >= _context.Cw || tz >= _context.Ch)
                        continue;
                    var next = tz * _context.Cw + tx;
                    if (_cost[next] == 0f || _context.RoadCell[next] || !TrackArea(farm.Id, -1, next))
                        continue;
                    Seed(next);
                }
            }

            private void BuildFarmTracks(Farm farm, int start)
            {
                for (var i = 0; i < _gates.Count; i++)
                {
                    var gate = _gates[i];
                    if (gate.Cost < 1.5f * _context.Cell)
                        continue;
                    if (TraceToGate(gate.Cell, start) < 2)
                        continue;
                    SimplifyRange(_trace, _raw, 0, _raw.Count - 1, TrackSimplifyCells * _context.Cell,
                        _trace.Simplified);
                    if (_trace.Simplified.Count < 2)
                        continue;
                    _context.Plan.Tracks.Add(new CountrysideTrack
                    {
                        Farm = farm.Id,
                        Points = _trace.Simplified.ToArray()
                    });
                }
            }
            private int TraceToGate(int gate, int start)
            {
                _path.Clear();
                _raw.Clear();
                var cell = gate;
                while (true)
                {
                    _path.Add(cell);
                    if (cell == start || _tracked[cell])
                        break;
                    var parent = _parent[cell];
                    if (parent < 0)
                        break;
                    cell = parent;
                }
                for (var i = _path.Count - 1; i >= 0; i--)
                {
                    _raw.Add(CellCenter(_context, _path[i]));
                    if (_tracked[_path[i]])
                        continue;
                    _tracked[_path[i]] = true;
                    _trackedCells.Add(_path[i]);
                }
                return _path.Count;
            }
            private void Reset()
            {
                for (var i = 0; i < _touched.Count; i++)
                {
                    var cell = _touched[i];
                    _visited[cell] = false;
                    _cost[cell] = float.MaxValue;
                }
                _touched.Clear();
                for (var i = 0; i < _trackedCells.Count; i++)
                    _tracked[_trackedCells[i]] = false;
                _trackedCells.Clear();
                for (var i = 0; i < _gates.Count; i++)
                    _gateSeen[_gates[i].Field] = false;
            }
            private void Push(float cost, int cell)
            {
                _heapCost.Add(cost);
                _heapCell.Add(cell);
                var index = _heapCost.Count - 1;
                while (index > 0)
                {
                    var parent = (index - 1) >> 1;
                    if (_heapCost[parent] <= _heapCost[index])
                        break;
                    Swap(index, parent);
                    index = parent;
                }
            }
            private int Pop(out float cost)
            {
                var cell = _heapCell[0];
                cost = _heapCost[0];
                var last = _heapCost.Count - 1;
                _heapCost[0] = _heapCost[last];
                _heapCell[0] = _heapCell[last];
                _heapCost.RemoveAt(last);
                _heapCell.RemoveAt(last);
                var index = 0;
                while (true)
                {
                    var left = index * 2 + 1;
                    if (left >= _heapCost.Count)
                        break;
                    var right = left + 1;
                    var smallest = right < _heapCost.Count && _heapCost[right] < _heapCost[left] ? right : left;
                    if (_heapCost[index] <= _heapCost[smallest])
                        break;
                    Swap(index, smallest);
                    index = smallest;
                }
                return cell;
            }
            private void Swap(int a, int b)
            {
                var cost = _heapCost[a];
                _heapCost[a] = _heapCost[b];
                _heapCost[b] = cost;
                var cell = _heapCell[a];
                _heapCell[a] = _heapCell[b];
                _heapCell[b] = cell;
            }
            private static int CompareGates(Gate a, Gate b)
            {
                var byCost = b.Cost.CompareTo(a.Cost);
                return byCost != 0 ? byCost : a.Cell.CompareTo(b.Cell);
            }
        }
        private static bool OnFieldEdge(Context context, int cell)
        {
            var field = context.FieldOf[cell];
            var x = cell % context.Cw;
            var z = cell / context.Cw;
            return x == 0 || z == 0 || x == context.Cw - 1 || z == context.Ch - 1 ||
                   context.FieldOf[cell - 1] != field || context.FieldOf[cell + 1] != field ||
                   context.FieldOf[cell - context.Cw] != field || context.FieldOf[cell + context.Cw] != field;
        }
        private static void BuildTrackNetwork(Context context)
        {
            if (context.Farms.Count > 0)
                new TrackSearch(context).Build();
        }
    }
}
