// Flood-fill of the eye's room on one storey of a baked house plan. A neighbouring cell is reachable only through
// a None edge (no wall) or a Door edge whose door is currently open and not barricaded; Solid and Window edges stop
// the fill. The edge->door map is built once from the same record layout as HouseInstance.ResolveDoorLocal, and the
// bool[] region plus int[] BFS queue are sized width*depth up front, so a rebuild allocates nothing.
//
// The fill is a breadth-first search, not a stack, so every cell's door chain is a shortest-hop chain. Each cell
// stores the last door on its path from the eye's room in int[] cellDoor (-1 when no door was crossed), and each
// door stores the door that preceded it in int[] doorParent (per-plan door count). Walking doorParent from a
// cell's door therefore yields the whole chain back to the eye's room without allocating.
// Pure data only: no UnityEngine.Object and no registry call, which is what lets the offline tests and the live
// probe share it.

using System;
using UnityEngine;

namespace Zombera.Interiors
{
    /// <summary>The connected set of occupied cells reachable from the eye on one storey.</summary>
    public sealed class InteriorRoomRegion
    {
        private readonly HousePlanData _plan;
        private readonly bool[] _inside;
        private readonly int[] _queue;
        private readonly int[] _cellDoor;
        private readonly int[] _doorParent;
        private readonly int[] _vDoorOfEdge;
        private readonly int[] _hDoorOfEdge;

        private int _storey = -1;
        private int _eyeX;
        private int _eyeZ;
        private bool _hasRegion;

        public InteriorRoomRegion(HousePlanData plan)
        {
            _plan = plan ?? throw new ArgumentNullException(nameof(plan));
            var cells = plan.width * plan.depth;
            _inside = cells > 0 ? new bool[cells] : Array.Empty<bool>();
            _queue = cells > 0 ? new int[cells] : Array.Empty<int>();
            _cellDoor = cells > 0 ? new int[cells] : Array.Empty<int>();
            var doorCount = plan.doors != null ? plan.doors.Length : 0;
            _doorParent = doorCount > 0 ? new int[doorCount] : Array.Empty<int>();
            _vDoorOfEdge = plan.vEdges != null ? new int[plan.vEdges.Length] : Array.Empty<int>();
            _hDoorOfEdge = plan.hEdges != null ? new int[plan.hEdges.Length] : Array.Empty<int>();
            FillDoorMap();
        }

        /// <summary>Storey of the current region, -1 before the first build.</summary>
        public int Storey => _storey;

        /// <summary>True once a build has run, even when no occupied cell was found.</summary>
        public bool HasRegion => _hasRegion;

        /// <summary>True when the occupied cell is in the region built for <paramref name="storey" />.</summary>
        public bool Contains(int storey, int x, int z)
        {
            if (!_hasRegion || storey != _storey) return false;
            if (!_plan.InCell(x, z)) return false;
            return _inside[z * _plan.width + x];
        }

        /// <summary>Rebuilds the region for an eye at a plan-local point, crossing open un-barricaded doors only.</summary>
        public void Build(Vector3 localEye, bool[] doorActive)
        {
            var storey = _plan.StoreyAtLocalY(localEye.y);
            _plan.TryLocalToCell(localEye, out var x, out var z);
            Rebuild(storey, x, z, localEye, doorActive);
            _eyeX = x;
            _eyeZ = z;
        }

        /// <summary>Rebuilds only when the eye's grid cell changed or a door flag changed; true when it rebuilt.</summary>
        public bool Refresh(Vector3 localEye, bool[] doorActive, bool doorStateChanged)
        {
            var storey = _plan.StoreyAtLocalY(localEye.y);
            _plan.TryLocalToCell(localEye, out var x, out var z);
            if (_hasRegion && !doorStateChanged && storey == _storey && x == _eyeX && z == _eyeZ) return false;

            Rebuild(storey, x, z, localEye, doorActive);
            _eyeX = x;
            _eyeZ = z;
            return true;
        }

        /// <summary>
        /// Copies the interior-door chain of a region cell into <paramref name="destination" />, most recent door
        /// first, and returns its length. Empty for the eye's own room; never allocates.
        /// </summary>
        public int CopyDoorChain(int storey, int x, int z, int[] destination, int offset)
        {
            if (destination == null || offset < 0 || offset >= destination.Length) return 0;
            if (!Contains(storey, x, z)) return 0;

            var door = _cellDoor[z * _plan.width + x];
            var count = 0;
            var limit = destination.Length - offset;
            while (door >= 0 && count < limit)
            {
                destination[offset + count] = door;
                count++;
                door = door < _doorParent.Length ? _doorParent[door] : -1;
            }

            return count;
        }

        private void Rebuild(int storey, int startX, int startZ, Vector3 localEye, bool[] doorActive)
        {
            _storey = storey;
            _hasRegion = false;
            if (_inside.Length == 0)
            {
                _hasRegion = true;
                return;
            }

            Array.Clear(_inside, 0, _inside.Length);
            Array.Clear(_cellDoor, 0, _cellDoor.Length);
            FillParentTable();
            var start = FindStartCell(storey, startX, startZ, localEye);
            if (start < 0)
            {
                _hasRegion = true;
                return;
            }

            var head = 0;
            var tail = 0;
            _queue[tail++] = start;
            _inside[start] = true;
            _cellDoor[start] = -1;
            while (head < tail)
            {
                var cell = _queue[head++];
                var x = cell % _plan.width;
                var z = cell / _plan.width;
                if (x > 0) PushIfOpen(storey, x - 1, z, true, x, doorActive, cell, ref tail);
                if (x + 1 < _plan.width) PushIfOpen(storey, x + 1, z, true, x + 1, doorActive, cell, ref tail);
                if (z > 0) PushIfOpen(storey, x, z - 1, false, z, doorActive, cell, ref tail);
                if (z + 1 < _plan.depth) PushIfOpen(storey, x, z + 1, false, z + 1, doorActive, cell, ref tail);
            }

            _hasRegion = true;
        }

        /// <summary>Pushes an occupied neighbour only when the edge between it and the current cell is open.</summary>
        private void PushIfOpen(int storey, int x, int z, bool vertical, int line, bool[] doorActive,
            int sourceCell, ref int tail)
        {
            if (!_plan.IsOccupied(storey, x, z)) return;

            var target = z * _plan.width + x;
            if (_inside[target]) return;
            if (!TryCross(storey, vertical, line, vertical ? z : x, doorActive, out var door)) return;

            _inside[target] = true;
            _queue[tail++] = target;
            if (door < 0)
            {
                // None/Arch: no opening to test, so the shortest path keeps the parent's chain.
                _cellDoor[target] = _cellDoor[sourceCell];
                return;
            }

            _doorParent[door] = _cellDoor[sourceCell];
            _cellDoor[target] = door;
        }

        /// <summary>True when the edge is crossable; <paramref name="door" /> is its door index, or -1 for None/Arch.</summary>
        private bool TryCross(int storey, bool vertical, int line, int span, bool[] doorActive, out int door)
        {
            door = -1;
            var kind = vertical ? _plan.GetVEdge(storey, line, span) : _plan.GetHEdge(storey, line, span);
            // An arch is an open, doorless passage (HouseSpawnPicker.Rooms connects rooms through it too).
            if (kind == HouseEdgeKind.None || kind == HouseEdgeKind.Arch) return true;
            if (kind != HouseEdgeKind.Door) return false;

            door = vertical ? DoorOfVEdge(storey, line, span) : DoorOfHEdge(storey, line, span);
            if (door < 0 || doorActive == null || door >= doorActive.Length || !doorActive[door])
            {
                door = -1;
                return false;
            }

            return true;
        }

        /// <summary>Nearest occupied cell on the storey; an eye on an edge or in a hole snaps to it.</summary>
        private int FindStartCell(int storey, int startX, int startZ, Vector3 localEye)
        {
            if (_plan.IsOccupied(storey, startX, startZ)) return startZ * _plan.width + startX;

            var best = -1;
            var bestDistance = float.MaxValue;
            for (var z = 0; z < _plan.depth; z++)
            for (var x = 0; x < _plan.width; x++)
            {
                if (!_plan.IsOccupied(storey, x, z)) continue;

                var dx = localEye.x - (_plan.originLocal.x + (x + 0.5f) * _plan.cellSize);
                var dz = localEye.z - (_plan.originLocal.z + (z + 0.5f) * _plan.cellSize);
                var distance = dx * dx + dz * dz;
                if (distance >= bestDistance) continue;

                bestDistance = distance;
                best = z * _plan.width + x;
            }

            return best;
        }

        private int DoorOfVEdge(int storey, int line, int span)
        {
            var index = _plan.VEdgeIndex(storey, line, span);
            return index >= 0 && index < _vDoorOfEdge.Length ? _vDoorOfEdge[index] : -1;
        }

        private int DoorOfHEdge(int storey, int line, int span)
        {
            var index = _plan.HEdgeIndex(storey, line, span);
            return index >= 0 && index < _hDoorOfEdge.Length ? _hDoorOfEdge[index] : -1;
        }

        /// <summary>
        /// Mirrors <c>HouseInstance.ResolveDoorLocal</c>: a vertical door sits on the x-line <c>line</c> beside row
        /// <c>span</c>; a horizontal door sits on the z-line <c>line</c> beside column <c>span</c>.
        /// </summary>
        private void FillDoorMap()
        {
            Fill(_vDoorOfEdge);
            Fill(_hDoorOfEdge);

            var doors = _plan.doors;
            if (doors == null) return;
            for (var i = 0; i < doors.Length; i++)
            {
                var door = doors[i];
                if (door == null || !_plan.InStorey(door.storey)) continue;
                if (door.vertical) MapVerticalDoor(i, door);
                else MapHorizontalDoor(i, door);
            }
        }

        private void MapVerticalDoor(int doorIndex, HouseDoorRecord door)
        {
            if (door.line < 0 || door.line > _plan.width) return;
            if (door.span < 0 || door.span >= _plan.depth) return;
            _vDoorOfEdge[_plan.VEdgeIndex(door.storey, door.line, door.span)] = doorIndex;
        }

        private void MapHorizontalDoor(int doorIndex, HouseDoorRecord door)
        {
            if (door.line < 0 || door.line > _plan.depth) return;
            if (door.span < 0 || door.span >= _plan.width) return;
            _hDoorOfEdge[_plan.HEdgeIndex(door.storey, door.line, door.span)] = doorIndex;
        }

        private void FillParentTable()
        {
            for (var i = 0; i < _doorParent.Length; i++) _doorParent[i] = -1;
        }

        private static void Fill(int[] map)
        {
            for (var i = 0; i < map.Length; i++) map[i] = -1;
        }
    }
}
