// Sub-cell ray walk for InteriorVisibilityGrid: Amanatides-Woo / supercover traversal with exact-corner
// handling (a diagonal corner is blocked only when both orthogonal step orders are blocked).

using System.Runtime.CompilerServices;

namespace Zombera.Interiors
{
    public sealed partial class InteriorVisibilityGrid
    {
        private const float CornerEpsilon = 1e-6f;

        private void TraceTo(float eyeX, float eyeZ, float targetX, float targetZ)
        {
            var sx = SubX(eyeX);
            var sz = SubZ(eyeZ);
            if (!InSubGrid(sx, sz)) return;
            _subVisible[sz * SubWidth + sx] = true;

            var targetSx = SubX(targetX);
            var targetSz = SubZ(targetZ);
            if (AtTarget(sx, sz, targetSx, targetSz)) return;

            var dirX = targetX - eyeX;
            var dirZ = targetZ - eyeZ;
            var stepX = StepAxis(dirX);
            var stepZ = StepAxis(dirZ);
            if (stepX == 0 && stepZ == 0) return;

            var deltaX = AxisDelta(stepX, dirX);
            var deltaZ = AxisDelta(stepZ, dirZ);
            var maxX = AxisBoundary(stepX, sx, _originX, eyeX, dirX);
            var maxZ = AxisBoundary(stepZ, sz, _originZ, eyeZ, dirZ);

            var cell = _subCell[sz * SubWidth + sx];
            var budget = (SubWidth + SubDepth) * 2 + 4;
            while (budget-- > 0)
            {
                if (!StepTrace(ref sx, ref sz, ref maxX, ref maxZ, ref cell, stepX, stepZ, deltaX, deltaZ)) return;
                if (!InSubGrid(sx, sz)) return;
                _subVisible[sz * SubWidth + sx] = true;
                if (AtTarget(sx, sz, targetSx, targetSz)) return;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool AtTarget(int sx, int sz, int targetSx, int targetSz) =>
            sx == targetSx && sz == targetSz;

        /// <summary>Advances the walk by one sub-cell; false when the boundary step is blocked.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool StepTrace(ref int sx, ref int sz, ref float maxX, ref float maxZ, ref int cell,
                               int stepX, int stepZ, float deltaX, float deltaZ)
        {
            if (maxX - maxZ > CornerEpsilon)
            {
                if (!TryEnter(cell, sx, sz + stepZ, out var next)) return false;
                sz += stepZ;
                maxZ += deltaZ;
                cell = next;
                return true;
            }

            if (maxZ - maxX > CornerEpsilon)
            {
                if (!TryEnter(cell, sx + stepX, sz, out var next)) return false;
                sx += stepX;
                maxX += deltaX;
                cell = next;
                return true;
            }

            if (!TryEnterDiagonal(cell, sx, sz, stepX, stepZ, out var diagonal)) return false;
            sx += stepX;
            sz += stepZ;
            maxX += deltaX;
            maxZ += deltaZ;
            cell = diagonal;
            return true;
        }

        private static int StepAxis(float direction) => direction > 0f ? 1 : direction < 0f ? -1 : 0;

        private float AxisDelta(int step, float direction) =>
            step == 0 ? float.PositiveInfinity : _subSize / UnityEngine.Mathf.Abs(direction);

        private float AxisBoundary(int step, int index, float origin, float start, float direction) =>
            step == 0 ? float.PositiveInfinity : NextBoundaryT(index, step, origin, start, direction);

        private float NextBoundaryT(int index, int step, float origin, float start, float direction)
        {
            var boundary = origin + (step > 0 ? index + 1 : index) * _subSize;
            var t = (boundary - start) / direction;
            return t < 0f ? 0f : t;
        }

        private bool TryEnter(int fromCell, int sx, int sz, out int cell)
        {
            cell = fromCell;
            if (!InSubGrid(sx, sz)) return false;

            var entered = _subCell[sz * SubWidth + sx];
            if (!_cellOccupied[entered]) return false;
            if (entered != fromCell && BoundaryBlocks(fromCell, entered)) return false;
            cell = entered;
            return true;
        }

        private bool TryEnterDiagonal(int fromCell, int sx, int sz, int stepX, int stepZ, out int endCell)
        {
            endCell = fromCell;
            if (TryEnter(fromCell, sx + stepX, sz, out var afterX) &&
                TryEnter(afterX, sx + stepX, sz + stepZ, out var endX))
            {
                endCell = endX;
                return true;
            }

            if (TryEnter(fromCell, sx, sz + stepZ, out var afterZ) &&
                TryEnter(afterZ, sx + stepX, sz + stepZ, out var endZ))
            {
                endCell = endZ;
                return true;
            }

            return false;
        }

        /// <summary>True when the plan edge between two adjacent plan cells blocks sight.</summary>
        private bool BoundaryBlocks(int fromCell, int toCell)
        {
            var fromX = fromCell % _width;
            var fromZ = fromCell / _width;
            var toX = toCell % _width;
            var toZ = toCell / _width;

            if (toX != fromX && BlocksVertical(toX > fromX ? fromX + 1 : fromX, fromZ)) return true;
            if (toZ != fromZ && BlocksHorizontal(toZ > fromZ ? fromZ + 1 : fromZ, fromX)) return true;
            return false;
        }

        private bool BlocksVertical(int line, int z)
        {
            var kind = _plan.GetVEdge(_storey, line, z);
            if (kind == HouseEdgeKind.Door) return !IsDoorOpen(_verticalDoor[z * (_width + 1) + line]);
            if (kind == HouseEdgeKind.Solid) return true;
            if (kind == HouseEdgeKind.Window) return _windowsBlockSight;
            return false;
        }

        private bool BlocksHorizontal(int line, int x)
        {
            var kind = _plan.GetHEdge(_storey, line, x);
            if (kind == HouseEdgeKind.Door) return !IsDoorOpen(_horizontalDoor[line * _width + x]);
            if (kind == HouseEdgeKind.Solid) return true;
            if (kind == HouseEdgeKind.Window) return _windowsBlockSight;
            return false;
        }

        private bool IsDoorOpen(int doorIndex) => doorIndex >= 0 && _doorOpen[doorIndex];
    }
}
