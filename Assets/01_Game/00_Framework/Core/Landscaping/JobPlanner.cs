// Splits a target-delta rect into 8x8 m cells and <=0.5 m layers. Work units are
// emitted in PASS order: every cell's layer 0, then layer 1, and so on.
using System;

namespace Zombera.Landscaping
{
    public readonly struct WorkUnit
    {
        public readonly int CellIndex;
        public readonly int CellX;
        public readonly int CellZ;
        public readonly long CellKey;
        public readonly int Layer;
        public readonly float WorldX;
        public readonly float WorldZ;

        public WorkUnit(int cellIndex, int cellX, int cellZ, long cellKey, int layer,
                        float worldX, float worldZ)
        {
            CellIndex = cellIndex;
            CellX = cellX;
            CellZ = cellZ;
            CellKey = cellKey;
            Layer = layer;
            WorldX = worldX;
            WorldZ = worldZ;
        }
    }

    public sealed class JobPlan
    {
        private float[] _target;
        private int _originX;
        private int _originZ;
        private int _width;
        private int _height;
        private int _cellMinX;
        private int _cellMinZ;
        private int _cellCount;
        private int _maxLayers;
        private int[] _cellX;
        private int[] _cellZ;
        private int[] _cellLayers;
        private int[] _cellOffset;
        private long[] _cellKeys;
        private int[] _sampleIndices;
        private int[] _unitCell;
        private int[] _unitLayer;
        private bool[] _done;
        private int _doneCount;

        internal JobPlan(int originSampleX, int originSampleZ, int width, int height, float[] targetDelta)
        {
            _originX = originSampleX;
            _originZ = originSampleZ;
            _width = width;
            _height = height;
            int sampleCount = width * height;
            _target = new float[sampleCount];
            Array.Copy(targetDelta, _target, sampleCount);

            _cellMinX = CellAt(originSampleX);
            _cellMinZ = CellAt(originSampleZ);
            int cellsX = CellAt(originSampleX + width - 1) - _cellMinX + 1;
            int cellsZ = CellAt(originSampleZ + height - 1) - _cellMinZ + 1;
            int slots = cellsX * cellsZ;
            var counts = new int[slots];
            var maxAbs = new float[slots];
            CountSamples(cellsX, counts, maxAbs);

            var slotToCell = new int[slots];
            CreateCells(cellsX, counts, maxAbs, slotToCell);
            FillSampleIndices(cellsX, slotToCell);
            BuildUnits();
        }

        public int OriginX => _originX;

        public int OriginZ => _originZ;

        public int Width => _width;

        public int Height => _height;

        public int CellCount => _cellCount;

        /// <summary>Layers in the deepest cell.</summary>
        public int MaxLayers => _maxLayers;

        public int UnitCount => _unitCell.Length;

        public int MaxWorkers => _cellCount < 8 ? _cellCount : 8;

        public int DoneCount => _doneCount;

        public float Progress01 => UnitCount == 0 ? 1f : _doneCount / (float)UnitCount;

        public int CurrentPass
        {
            get
            {
                int best = int.MaxValue;
                for (int u = 0; u < _unitCell.Length; u++)
                {
                    if (!_done[u] && _unitLayer[u] < best)
                    {
                        best = _unitLayer[u];
                    }
                }

                return best == int.MaxValue ? -1 : best;
            }
        }

        public long GetCellKey(int cellIndex)
        {
            return _cellKeys[cellIndex];
        }

        public int GetCellLayers(int cellIndex)
        {
            return _cellLayers[cellIndex];
        }

        public int GetCellSampleCount(int cellIndex)
        {
            return _cellOffset[cellIndex + 1] - _cellOffset[cellIndex];
        }

        public WorkUnit GetUnit(int unitIndex)
        {
            if ((uint)unitIndex >= (uint)_unitCell.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(unitIndex));
            }

            int cell = _unitCell[unitIndex];
            float x = (_cellX[cell] + 0.5f) * LandscapeConstants.CellSizeMeters;
            float z = (_cellZ[cell] + 0.5f) * LandscapeConstants.CellSizeMeters;
            return new WorkUnit(cell, _cellX[cell], _cellZ[cell], _cellKeys[cell], _unitLayer[unitIndex], x, z);
        }

        public bool IsDone(int unitIndex)
        {
            return _done[unitIndex];
        }

        public void MarkDone(int unitIndex)
        {
            if (_done[unitIndex])
            {
                return;
            }

            _done[unitIndex] = true;
            _doneCount++;
        }

        /// <summary>Fills the whole rect with this unit's layer slice (0 outside the cell).</summary>
        public void FillUnitDelta(int unitIndex, float[] destination)
        {
            if (destination == null)
            {
                throw new ArgumentNullException(nameof(destination));
            }

            if (destination.Length < _target.Length)
            {
                throw new ArgumentException("Destination buffer is too small.", nameof(destination));
            }

            Array.Clear(destination, 0, _target.Length);
            int cell = _unitCell[unitIndex];
            int layer = _unitLayer[unitIndex];
            int start = _cellOffset[cell];
            int end = _cellOffset[cell + 1];
            for (int k = start; k < end; k++)
            {
                int index = _sampleIndices[k];
                destination[index] = SliceForLayer(_target[index], layer);
            }
        }

        public VolumeResult MeasureUnit(int unitIndex)
        {
            int cell = _unitCell[unitIndex];
            int layer = _unitLayer[unitIndex];
            int start = _cellOffset[cell];
            int end = _cellOffset[cell + 1];
            double cut = 0.0;
            double fill = 0.0;
            for (int k = start; k < end; k++)
            {
                float slice = SliceForLayer(_target[_sampleIndices[k]], layer);
                if (slice < 0f)
                {
                    cut -= slice;
                }
                else
                {
                    fill += slice;
                }
            }

            return new VolumeResult((float)(cut * LandscapeConstants.SampleArea),
                                    (float)(fill * LandscapeConstants.SampleArea));
        }

        /// <summary>Nearest unfinished unit of the current (lowest unfinished) pass, or -1.</summary>
        public int NearestUnfinishedInPass(float worldX, float worldZ)
        {
            int pass = CurrentPass;
            if (pass < 0)
            {
                return -1;
            }

            int best = -1;
            double bestDistance = double.MaxValue;
            for (int u = 0; u < _unitCell.Length; u++)
            {
                if (_done[u] || _unitLayer[u] != pass)
                {
                    continue;
                }

                int cell = _unitCell[u];
                double dx = (_cellX[cell] + 0.5f) * LandscapeConstants.CellSizeMeters - worldX;
                double dz = (_cellZ[cell] + 0.5f) * LandscapeConstants.CellSizeMeters - worldZ;
                double distance = dx * dx + dz * dz;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = u;
                }
            }

            return best;
        }

        public static long PackCellKey(int cellX, int cellZ)
        {
            return ((long)cellX << 32) | (uint)cellZ;
        }

        private static int CellAt(int worldSampleIndex)
        {
            return (int)Math.Floor(WorldSampleGrid.MetresFromSample(worldSampleIndex) /
                                   (double)LandscapeConstants.CellSizeMeters);
        }

        private void CountSamples(int cellsX, int[] counts, float[] maxAbs)
        {
            for (int z = 0; z < _height; z++)
            {
                for (int x = 0; x < _width; x++)
                {
                    int index = z * _width + x;
                    int slot = CellSlot(cellsX, _originX + x, _originZ + z);
                    counts[slot]++;
                    float magnitude = Math.Abs(_target[index]);
                    if (magnitude > maxAbs[slot])
                    {
                        maxAbs[slot] = magnitude;
                    }
                }
            }
        }

        private void CreateCells(int cellsX, int[] counts, float[] maxAbs, int[] slotToCell)
        {
            _cellCount = 0;
            for (int slot = 0; slot < counts.Length; slot++)
            {
                if (counts[slot] > 0)
                {
                    _cellCount++;
                }
            }

            _cellX = new int[_cellCount];
            _cellZ = new int[_cellCount];
            _cellLayers = new int[_cellCount];
            _cellOffset = new int[_cellCount + 1];
            _cellKeys = new long[_cellCount];
            for (int slot = 0; slot < slotToCell.Length; slot++)
            {
                slotToCell[slot] = -1;
            }

            int cellIndex = 0;
            int runningOffset = 0;
            _maxLayers = 0;
            for (int slot = 0; slot < counts.Length; slot++)
            {
                if (counts[slot] == 0)
                {
                    continue;
                }

                int cellX = _cellMinX + slot % cellsX;
                int cellZ = _cellMinZ + slot / cellsX;
                int layers = LayerCount(maxAbs[slot]);
                _cellX[cellIndex] = cellX;
                _cellZ[cellIndex] = cellZ;
                _cellKeys[cellIndex] = PackCellKey(cellX, cellZ);
                _cellLayers[cellIndex] = layers;
                _cellOffset[cellIndex] = runningOffset;
                runningOffset += counts[slot];
                if (layers > _maxLayers)
                {
                    _maxLayers = layers;
                }

                slotToCell[slot] = cellIndex;
                cellIndex++;
            }

            _cellOffset[_cellCount] = runningOffset;
        }

        private void FillSampleIndices(int cellsX, int[] slotToCell)
        {
            _sampleIndices = new int[_width * _height];
            var cursor = new int[_cellCount];
            Array.Copy(_cellOffset, cursor, _cellCount);
            for (int z = 0; z < _height; z++)
            {
                for (int x = 0; x < _width; x++)
                {
                    int cell = slotToCell[CellSlot(cellsX, _originX + x, _originZ + z)];
                    _sampleIndices[cursor[cell]++] = z * _width + x;
                }
            }
        }

        private void BuildUnits()
        {
            int unitCount = 0;
            for (int c = 0; c < _cellCount; c++)
            {
                unitCount += _cellLayers[c];
            }

            _unitCell = new int[unitCount];
            _unitLayer = new int[unitCount];
            int unit = 0;
            for (int layer = 0; layer < _maxLayers; layer++)
            {
                for (int c = 0; c < _cellCount; c++)
                {
                    if (_cellLayers[c] <= layer)
                    {
                        continue;
                    }

                    _unitCell[unit] = c;
                    _unitLayer[unit] = layer;
                    unit++;
                }
            }

            _done = new bool[unitCount];
        }

        private int CellSlot(int cellsX, int worldSampleX, int worldSampleZ)
        {
            int cellX = CellAt(worldSampleX) - _cellMinX;
            int cellZ = CellAt(worldSampleZ) - _cellMinZ;
            return cellZ * cellsX + cellX;
        }

        private static int LayerCount(float maxAbs)
        {
            if (maxAbs <= 0f)
            {
                return 0;
            }

            double layers = Math.Ceiling(maxAbs / LandscapeConstants.LayerMeters - 1e-6);
            return layers < 1.0 ? 1 : (int)layers;
        }

        private static float SliceForLayer(float target, int layer)
        {
            float magnitude = Math.Abs(target);
            float hi = magnitude < LandscapeConstants.LayerMeters * (layer + 1)
                ? magnitude
                : LandscapeConstants.LayerMeters * (layer + 1);
            float lo = magnitude < LandscapeConstants.LayerMeters * layer
                ? magnitude
                : LandscapeConstants.LayerMeters * layer;
            float slice = hi - lo;
            return target < 0f ? -slice : slice;
        }
    }

    public static class JobPlanner
    {
        public static JobPlan Build(int originSampleX, int originSampleZ, int width, int height,
                                    float[] targetDelta)
        {
            if (targetDelta == null)
            {
                throw new ArgumentNullException(nameof(targetDelta));
            }

            if (width <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width));
            }

            if (height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(height));
            }

            if (targetDelta.Length < width * height)
            {
                throw new ArgumentException("Target delta buffer is too small.", nameof(targetDelta));
            }

            return new JobPlan(originSampleX, originSampleZ, width, height, targetDelta);
        }
    }
}
