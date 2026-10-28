// Grid line of sight for one house storey: sub-cell visibility, wall/door/window blocking on plan edges,
// and the "ever seen" room reveal memory. Pure data + math; BeginCompute/AddEye/EndCompute/queries never allocate.

using UnityEngine;

namespace Zombera.Interiors
{
    public sealed partial class InteriorVisibilityGrid
    {
        private readonly HousePlanData _plan;
        private readonly int _storey;
        private readonly int _subdivisions;
        private readonly bool _windowsBlockSight;
        private readonly int _width;
        private readonly int _depth;
        private readonly int _roomCount;
        private readonly float _originX;
        private readonly float _originZ;
        private readonly float _subSize;

        private readonly bool[] _subVisible;
        private readonly bool[] _previousVisible;
        private readonly int[] _subCell;
        private readonly bool[] _cellOccupied;
        private readonly short[] _cellRoom;
        private readonly bool[] _roomVisible;
        private readonly bool[] _roomRevealed;
        private readonly bool[] _cellRevealed;
        private readonly bool[] _doorOpen;
        private readonly int[] _verticalDoor;
        private readonly int[] _horizontalDoor;

        private int _revealVersion;
        private int _visibleVersion;
        private bool _anythingRevealed;

        public InteriorVisibilityGrid(HousePlanData plan, int storey, int subdivisions = 4, bool windowsBlockSight = false)
        {
            _plan = plan ?? throw new System.ArgumentNullException(nameof(plan));
            if (!plan.InStorey(storey)) throw new System.ArgumentOutOfRangeException(nameof(storey));

            _storey = storey;
            _subdivisions = subdivisions < 1 ? 1 : subdivisions;
            _windowsBlockSight = windowsBlockSight;
            _width = plan.width;
            _depth = plan.depth;
            _roomCount = plan.rooms?.Length ?? 0;
            _originX = plan.originLocal.x;
            _originZ = plan.originLocal.z;
            _subSize = plan.cellSize / _subdivisions;

            SubWidth = _width * _subdivisions;
            SubDepth = _depth * _subdivisions;
            var subCount = SubWidth * SubDepth;
            var cellCount = _width * _depth;

            _subVisible = new bool[subCount];
            _previousVisible = new bool[subCount];
            _subCell = new int[subCount];
            _cellOccupied = new bool[cellCount];
            _cellRoom = new short[cellCount];
            _roomVisible = new bool[_roomCount];
            _roomRevealed = new bool[_roomCount];
            _cellRevealed = new bool[cellCount];
            _doorOpen = new bool[plan.doors?.Length ?? 0];
            _verticalDoor = new int[_depth * (_width + 1)];
            _horizontalDoor = new int[(_depth + 1) * _width];

            FillCells();
            FillDoorEdges();
        }

        /// <summary>Sub-cell columns; plan width multiplied by the subdivision factor.</summary>
        public int SubWidth { get; }

        /// <summary>Sub-cell rows; plan depth multiplied by the subdivision factor.</summary>
        public int SubDepth { get; }

        /// <summary>Bumped only when the revealed set grows or is cleared.</summary>
        public int RevealVersion => _revealVersion;

        /// <summary>Bumped only when a completed compute produces a different visible sub-cell set.</summary>
        public int VisibleVersion => _visibleVersion;

        /// <summary>Open/close a door; records on another storey are ignored. Doors default to closed.</summary>
        public void SetDoorOpen(int doorIndex, bool open)
        {
            if (_plan.doors == null || doorIndex < 0 || doorIndex >= _doorOpen.Length) return;
            if (_plan.doors[doorIndex].storey != _storey) return;
            _doorOpen[doorIndex] = open;
        }

        /// <summary>Clears the current sight set (reveal memory is kept).</summary>
        public void BeginCompute()
        {
            for (var i = 0; i < _subVisible.Length; i++) _subVisible[i] = false;
            for (var i = 0; i < _roomVisible.Length; i++) _roomVisible[i] = false;
        }

        /// <summary>Adds one eye in plan-local XZ. An eye outside an occupied cell contributes nothing.</summary>
        public void AddEye(Vector2 eyeLocalXZ, float maxRange)
        {
            var startX = SubX(eyeLocalXZ.x);
            var startZ = SubZ(eyeLocalXZ.y);
            if (!InSubGrid(startX, startZ)) return;

            var startCell = _subCell[startZ * SubWidth + startX];
            if (!_cellOccupied[startCell]) return;

            _subVisible[startZ * SubWidth + startX] = true;
            if (maxRange <= 0f) return;

            var maxSquared = maxRange * maxRange;
            for (var sz = 0; sz < SubDepth; sz++)
            {
                var centreZ = _originZ + (sz + 0.5f) * _subSize;
                var dz = centreZ - eyeLocalXZ.y;
                for (var sx = 0; sx < SubWidth; sx++)
                {
                    var centreX = _originX + (sx + 0.5f) * _subSize;
                    var dx = centreX - eyeLocalXZ.x;
                    if (dx * dx + dz * dz > maxSquared) continue;
                    if (_subVisible[sz * SubWidth + sx]) continue;
                    TraceTo(eyeLocalXZ.x, eyeLocalXZ.y, centreX, centreZ);
                }
            }
        }

        /// <summary>Folds the sight set into room visibility and reveal memory.</summary>
        public void EndCompute()
        {
            var changed = false;
            for (var i = 0; i < _subVisible.Length; i++)
            {
                if (_subVisible[i] == _previousVisible[i]) continue;
                changed = true;
                break;
            }

            if (changed)
            {
                for (var i = 0; i < _subVisible.Length; i++) _previousVisible[i] = _subVisible[i];
                _visibleVersion++;
            }

            FoldReveal();
        }

        public bool IsSubcellVisible(int sx, int sz) =>
            InSubGrid(sx, sz) && _subVisible[sz * SubWidth + sx];

        /// <summary>Current sight only (no reveal memory), for hiding units in unseen rooms.</summary>
        public bool IsLocalPointVisible(Vector3 local)
        {
            var baseY = _plan.StoreyBaseLocalY(_storey);
            if (local.y < baseY || local.y >= baseY + _plan.storeyHeight) return false;
            var sx = SubX(local.x);
            var sz = SubZ(local.z);
            return InSubGrid(sx, sz) && _subVisible[sz * SubWidth + sx];
        }

        public bool IsRoomVisible(int room) => room >= 0 && room < _roomCount && _roomVisible[room];

        public bool IsRoomRevealed(int room) => room >= 0 && room < _roomCount && _roomRevealed[room];

        /// <summary>Cells with a room follow the room; room-less cells track their own reveal.</summary>
        public bool IsCellRevealed(int x, int z)
        {
            if (!_plan.InCell(x, z)) return false;
            var cell = z * _width + x;
            if (!_cellOccupied[cell]) return false;
            var room = _cellRoom[cell];
            if (room >= 0 && room < _roomCount) return _roomRevealed[room];
            return _cellRevealed[cell];
        }

        /// <summary>Forgets every revealed room/cell (call when leaving the house).</summary>
        public void ClearReveal()
        {
            if (!_anythingRevealed) return;
            for (var i = 0; i < _roomRevealed.Length; i++) _roomRevealed[i] = false;
            for (var i = 0; i < _cellRevealed.Length; i++) _cellRevealed[i] = false;
            _anythingRevealed = false;
            _revealVersion++;
        }

        private void FillCells()
        {
            for (var z = 0; z < _depth; z++)
            for (var x = 0; x < _width; x++)
            {
                var cell = z * _width + x;
                _cellOccupied[cell] = _plan.IsOccupied(_storey, x, z);
                _cellRoom[cell] = _plan.roomAt[_plan.CellIndex(_storey, x, z)];
                for (var subZ = 0; subZ < _subdivisions; subZ++)
                for (var subX = 0; subX < _subdivisions; subX++)
                    _subCell[(z * _subdivisions + subZ) * SubWidth + x * _subdivisions + subX] = cell;
            }
        }

        private void FillDoorEdges()
        {
            for (var i = 0; i < _verticalDoor.Length; i++) _verticalDoor[i] = -1;
            for (var i = 0; i < _horizontalDoor.Length; i++) _horizontalDoor[i] = -1;
            if (_plan.doors == null) return;

            for (var i = 0; i < _plan.doors.Length; i++)
            {
                var door = _plan.doors[i];
                if (door == null || door.storey != _storey) continue;
                if (door.vertical && door.line >= 0 && door.line <= _width && door.span >= 0 && door.span < _depth)
                    _verticalDoor[door.span * (_width + 1) + door.line] = i;
                else if (!door.vertical && door.line >= 0 && door.line <= _depth && door.span >= 0 && door.span < _width)
                    _horizontalDoor[door.line * _width + door.span] = i;
            }
        }

        private void FoldReveal()
        {
            for (var i = 0; i < _subVisible.Length; i++)
            {
                if (!_subVisible[i]) continue;
                var cell = _subCell[i];
                var room = _cellRoom[cell];
                if (room >= 0 && room < _roomCount) RevealRoom(room);
                else RevealCell(cell);
            }
        }

        private void RevealRoom(int room)
        {
            _roomVisible[room] = true;
            if (_roomRevealed[room]) return;
            _roomRevealed[room] = true;
            _anythingRevealed = true;
            _revealVersion++;
        }

        private void RevealCell(int cell)
        {
            if (_cellRevealed[cell]) return;
            _cellRevealed[cell] = true;
            _anythingRevealed = true;
            _revealVersion++;
        }

        private bool InSubGrid(int sx, int sz) => sx >= 0 && sx < SubWidth && sz >= 0 && sz < SubDepth;

        private int SubX(float localX) => Mathf.FloorToInt((localX - _originX) / _subSize);

        private int SubZ(float localZ) => Mathf.FloorToInt((localZ - _originZ) / _subSize);
    }
}
