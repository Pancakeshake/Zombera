// GodotSimdHordeFlowField.cs — Zero-GC Structure-of-Arrays (SoA) .NET 10 SIMD crowd steering
// kernel: 64x64 (2m) flat ring-buffer Dijkstra flow field, linked-array uniform spatial hash
// separation (radius 0.85m), System.Numerics.Vector<float> SIMD integration, and optional
// Parallel.For chunking for >= 2,000 agents.

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike.Crowd
{
    public sealed class GodotSimdHordeFlowField
    {
        public const int GridDim = 64, GridCells = GridDim * GridDim, ParallelThreshold = 2000;
        public const float CellSize = 2.0f, ArenaSize = GridDim * CellSize, SeparationRadius = 0.85f;
        private const float InvCellSize = 1.0f / CellSize, SepRadiusSq = SeparationRadius * SeparationRadius;
        private const float SeparationStrength = 6.5f, VelocityBlendRate = 7.5f;

        private static readonly int[] DirDx = { 1, -1, 0, 0, 1, -1, 1, -1 };
        private static readonly int[] DirDz = { 0, 0, 1, -1, 1, 1, -1, -1 };
        private static readonly ushort[] DirCost = { 10, 10, 10, 10, 14, 14, 14, 14 };

        private readonly byte[] _blocked = new byte[GridCells];
        private readonly ushort[] _cost = new ushort[GridCells];
        private readonly float[] _flowX = new float[GridCells], _flowZ = new float[GridCells];
        private readonly int[] _bfsQueue = new int[GridCells], _bucketHead = new int[GridCells];
        private readonly Action<int> _parallelChunkCallback;

        private float[] _posX, _posZ, _velX, _velZ, _speed, _goalFlowX, _goalFlowZ, _sepX, _sepZ;
        private int[] _agentNext;
        private int _count, _paddedCount, _capacity, _parallelChunkSize;
        private float _originX, _originZ, _minX, _maxX, _minZ, _maxZ;

        public int AgentCount => _count;
        public int ObstacleCellCount { get; private set; }
        public float GoalX { get; private set; }
        public float GoalZ { get; private set; }
        public float[] PosX => _posX;
        public float[] PosZ => _posZ;
        public float[] VelX => _velX;
        public float[] VelZ => _velZ;
        public float[] Speed => _speed;
        public static int SimdWidth => Vector<float>.Count;
        public static bool IsSimdHardwareAccelerated => Vector.IsHardwareAccelerated;

        public GodotSimdHordeFlowField(int maxCapacity = 5120)
        {
            AllocateAgentBuffers(maxCapacity);
            _parallelChunkCallback = ProcessSteeringChunk;
        }

        public void ConfigureArena(float centerX, float centerZ, LoadedWorldSimScene scene = null)
        {
            _originX = centerX - ArenaSize * 0.5f; _originZ = centerZ - ArenaSize * 0.5f;
            _minX = _originX + 0.5f; _maxX = _originX + ArenaSize - 0.5f;
            _minZ = _originZ + 0.5f; _maxZ = _originZ + ArenaSize - 0.5f;
            Array.Clear(_blocked, 0, GridCells);
            var blocked = scene?.Buildings != null ? StampSceneBuildings(scene.Buildings) : 0;
            ObstacleCellCount = blocked >= 16 ? blocked : StampSyntheticCityBlocks();
        }

        public void SeedAgents(int count, int seed = 1337)
        {
            if (count > _capacity) AllocateAgentBuffers(count);
            _count = count;
            var w = Vector<float>.Count;
            _paddedCount = ((count + w - 1) / w) * w;
            var rng = new Random(seed);
            for (var i = 0; i < count; i++)
            {
                float x, z;
                var tries = 0;
                do
                {
                    x = _minX + (float)rng.NextDouble() * (ArenaSize - 1f);
                    z = _minZ + (float)rng.NextDouble() * (ArenaSize - 1f);
                } while (++tries < 8 && IsCellBlockedWorld(x, z));

                _posX[i] = x; _posZ[i] = z; _velX[i] = _velZ[i] = 0f;
                _speed[i] = 2.6f + (float)rng.NextDouble() * 1.4f;
            }
            for (var i = count; i < _paddedCount; i++)
            {
                _posX[i] = _minX; _posZ[i] = _minZ; _speed[i] = 3.0f;
                _velX[i] = _velZ[i] = _goalFlowX[i] = _goalFlowZ[i] = _sepX[i] = _sepZ[i] = 0f;
            }
        }

        public void RebuildFlowField(float goalX, float goalZ)
        {
            GoalX = goalX;
            GoalZ = goalZ;
            Array.Fill(_cost, ushort.MaxValue);
            var gx = Math.Clamp((int)((goalX - _originX) * InvCellSize), 0, GridDim - 1);
            var gz = Math.Clamp((int)((goalZ - _originZ) * InvCellSize), 0, GridDim - 1);
            var startCell = FindNearestOpenCell(gx, gz);
            int head = 0, tail = 0;
            _cost[startCell] = 0;
            _bfsQueue[tail++] = startCell;

            while (head != tail)
            {
                var cell = _bfsQueue[head];
                head = (head + 1) & (GridCells - 1);
                var cx = cell & (GridDim - 1); var cz = cell >> 6;
                var baseCost = _cost[cell];
                for (var d = 0; d < 8; d++)
                {
                    var nx = cx + DirDx[d]; var nz = cz + DirDz[d];
                    if ((uint)nx >= GridDim || (uint)nz >= GridDim) continue;
                    var nCell = (nz << 6) | nx;
                    if (_blocked[nCell] != 0) continue;
                    var nextCost = (ushort)(baseCost + DirCost[d]);
                    if (nextCost >= _cost[nCell]) continue;
                    _cost[nCell] = nextCost;
                    _bfsQueue[tail] = nCell;
                    tail = (tail + 1) & (GridCells - 1);
                }
            }
            BuildGradientField();
        }

        public void Step(float dt, bool allowParallel = false)
        {
            if (_count <= 0) return;
            BuildSpatialHash();
            if (allowParallel && _count >= ParallelThreshold)
            {
                var chunks = Math.Clamp(System.Environment.ProcessorCount, 2, 16);
                _parallelChunkSize = (_count + chunks - 1) / chunks;
                Parallel.For(0, chunks, _parallelChunkCallback);
            }
            else ComputeSteeringRange(0, _count);
            IntegrateSimd(dt);
        }

        public float ComputePositionChecksum()
        {
            var sum = 0f;
            for (var i = 0; i < _count; i++) sum += _posX[i] * 0.001f + _posZ[i] * 0.001f;
            return sum;
        }

        private void AllocateAgentBuffers(int requested)
        {
            var w = Vector<float>.Count;
            _capacity = ((Math.Max(requested, 64) + w - 1) / w) * w;
            _posX = new float[_capacity]; _posZ = new float[_capacity];
            _velX = new float[_capacity]; _velZ = new float[_capacity];
            _speed = new float[_capacity]; _goalFlowX = new float[_capacity];
            _goalFlowZ = new float[_capacity]; _sepX = new float[_capacity];
            _sepZ = new float[_capacity]; _agentNext = new int[_capacity];
        }

        private void BuildSpatialHash()
        {
            Array.Fill(_bucketHead, -1);
            float[] posX = _posX, posZ = _posZ; int[] head = _bucketHead, next = _agentNext;
            float ox = _originX, oz = _originZ;
            for (var i = 0; i < _count; i++)
            {
                var gx = Math.Clamp((int)((posX[i] - ox) * InvCellSize), 0, GridDim - 1);
                var gz = Math.Clamp((int)((posZ[i] - oz) * InvCellSize), 0, GridDim - 1);
                var cell = (gz << 6) | gx;
                next[i] = head[cell]; head[cell] = i;
            }
        }

        private void ProcessSteeringChunk(int chunkIdx)
        {
            var start = chunkIdx * _parallelChunkSize;
            var end = Math.Min(start + _parallelChunkSize, _count);
            if (start < end) ComputeSteeringRange(start, end);
        }

        private void ComputeSteeringRange(int start, int end)
        {
            float[] posX = _posX, posZ = _posZ, flowX = _flowX, flowZ = _flowZ;
            float[] goalX = _goalFlowX, goalZ = _goalFlowZ, sepX = _sepX, sepZ = _sepZ;
            int[] head = _bucketHead, next = _agentNext;
            float ox = _originX, oz = _originZ;

            for (var i = start; i < end; i++)
            {
                var px = posX[i]; var pz = posZ[i];
                var gx = Math.Clamp((int)((px - ox) * InvCellSize), 0, GridDim - 1);
                var gz = Math.Clamp((int)((pz - oz) * InvCellSize), 0, GridDim - 1);
                var cell = (gz << 6) | gx;
                var fx = flowX[cell]; var fz = flowZ[cell];
                var toGoalX = GoalX - px; var toGoalZ = GoalZ - pz;
                var gDistSq = toGoalX * toGoalX + toGoalZ * toGoalZ;
                if (gDistSq < 12.25f) // Smooth 3.5m arrival surround around noise lure (prevents 1-cell pileup)
                {
                    var damp = MathF.Sqrt(gDistSq) / 3.5f;
                    fx *= damp * 0.45f; fz *= damp * 0.45f;
                }
                else
                {
                    var ang = ((i & 31) - 15.5f) * 0.011f;
                    var ca = MathF.Cos(ang); var sa = MathF.Sin(ang);
                    var rx = fx * ca - fz * sa; var rz = fx * sa + fz * ca;
                    fx = rx; fz = rz;
                }
                goalX[i] = fx; goalZ[i] = fz;

                var lx = px - (ox + gx * CellSize); var lz = pz - (oz + gz * CellSize);
                var minGx = lx < SeparationRadius && gx > 0 ? gx - 1 : gx;
                var maxGx = lx > (CellSize - SeparationRadius) && gx < GridDim - 1 ? gx + 1 : gx;
                var minGz = lz < SeparationRadius && gz > 0 ? gz - 1 : gz;
                var maxGz = lz > (CellSize - SeparationRadius) && gz < GridDim - 1 ? gz + 1 : gz;

                float sx = 0f, sz = 0f;
                for (var nz = minGz; nz <= maxGz; nz++)
                {
                    var row = nz << 6;
                    for (var nx = minGx; nx <= maxGx; nx++)
                        for (var other = head[row | nx]; other >= 0; other = next[other])
                        {
                            if (other == i) continue;
                            var dx = px - posX[other]; var dz = pz - posZ[other];
                            var d2 = dx * dx + dz * dz;
                            if (d2 <= 1e-5f || d2 >= SepRadiusSq) continue;
                            var invDist = 1f / MathF.Sqrt(d2);
                            var push = (SeparationRadius * invDist - 1f) * SeparationStrength;
                            sx += dx * invDist * push; sz += dz * invDist * push;
                        }
                }
                sepX[i] = sx; sepZ[i] = sz;
            }
        }

        private void IntegrateSimd(float dt)
        {
            var width = Vector<float>.Count;
            var vDt = new Vector<float>(dt);
            var vBlend = new Vector<float>(Math.Clamp(VelocityBlendRate * dt, 0.05f, 1.0f));
            var vMinX = new Vector<float>(_minX); var vMaxX = new Vector<float>(_maxX);
            var vMinZ = new Vector<float>(_minZ); var vMaxZ = new Vector<float>(_maxZ);
            var vEps = new Vector<float>(1e-5f); var vOne = Vector<float>.One;

            for (var i = 0; i < _paddedCount; i += width)
            {
                var px = new Vector<float>(_posX, i); var pz = new Vector<float>(_posZ, i);
                var vx = new Vector<float>(_velX, i); var vz = new Vector<float>(_velZ, i);
                var spd = new Vector<float>(_speed, i);
                var desX = new Vector<float>(_goalFlowX, i) * spd + new Vector<float>(_sepX, i);
                var desZ = new Vector<float>(_goalFlowZ, i) * spd + new Vector<float>(_sepZ, i);
                vx += (desX - vx) * vBlend; vz += (desZ - vz) * vBlend;
                var magSq = vx * vx + vz * vz;
                var scale = Vector.ConditionalSelect(Vector.GreaterThan(magSq, spd * spd), spd / Vector.SquareRoot(Vector.Max(magSq, vEps)), vOne);
                vx *= scale; vz *= scale;
                px = Vector.Min(Vector.Max(px + vx * vDt, vMinX), vMaxX);
                pz = Vector.Min(Vector.Max(pz + vz * vDt, vMinZ), vMaxZ);
                vx.CopyTo(_velX, i); vz.CopyTo(_velZ, i); px.CopyTo(_posX, i); pz.CopyTo(_posZ, i);
            }
        }

        private void BuildGradientField()
        {
            for (var cz = 0; cz < GridDim; cz++)
                for (var cx = 0; cx < GridDim; cx++)
                {
                    var cell = (cz << 6) | cx; var bestCost = _cost[cell];
                    if (bestCost == ushort.MaxValue || bestCost == 0) { _flowX[cell] = _flowZ[cell] = 0f; continue; }
                    int bestDx = 0, bestDz = 0;
                    for (var d = 0; d < 8; d++)
                    {
                        var nx = cx + DirDx[d]; var nz = cz + DirDz[d];
                        if ((uint)nx >= GridDim || (uint)nz >= GridDim) continue;
                        var nc = _cost[(nz << 6) | nx];
                        if (nc < bestCost) { bestCost = nc; bestDx = DirDx[d]; bestDz = DirDz[d]; }
                    }
                    var len = MathF.Sqrt(bestDx * bestDx + bestDz * bestDz);
                    _flowX[cell] = len > 0.01f ? bestDx / len : 0f;
                    _flowZ[cell] = len > 0.01f ? bestDz / len : 0f;
                }
        }

        private int FindNearestOpenCell(int gx, int gz)
        {
            var start = (gz << 6) | gx;
            if (_blocked[start] == 0) return start;
            for (var r = 1; r < 12; r++)
                for (var dz = -r; dz <= r; dz++)
                    for (var dx = -r; dx <= r; dx++)
                    {
                        var nx = gx + dx; var nz = gz + dz;
                        if ((uint)nx >= GridDim || (uint)nz >= GridDim) continue;
                        var c = (nz << 6) | nx;
                        if (_blocked[c] == 0) return c;
                    }
            return start;
        }

        private bool IsCellBlockedWorld(float x, float z) =>
            _blocked[(Math.Clamp((int)((z - _originZ) * InvCellSize), 0, GridDim - 1) << 6)
                | Math.Clamp((int)((x - _originX) * InvCellSize), 0, GridDim - 1)] != 0;

        private int StampSceneBuildings(IReadOnlyList<WorldSimBuildingMeta> buildings)
        {
            var count = 0;
            for (var i = 0; i < buildings.Count; i++)
            {
                var b = buildings[i];
                var hw = MathF.Max(2.2f, b.Width * 0.5f) + 1.0f;
                var hd = MathF.Max(2.2f, b.Depth * 0.5f) + 1.0f;
                var bound = MathF.Sqrt(hw * hw + hd * hd);
                if (b.X + bound < _originX || b.X - bound > _originX + ArenaSize) continue;
                if (b.Z + bound < _originZ || b.Z - bound > _originZ + ArenaSize) continue;
                count += StampRotatedObb(b.X, b.Z, hw, hd, b.YawRad);
            }
            return count;
        }

        private int StampRotatedObb(float bx, float bz, float hw, float hd, float yawRad)
        {
            var bound = MathF.Sqrt(hw * hw + hd * hd);
            var gx0 = Math.Clamp((int)((bx - bound - _originX) * InvCellSize), 0, GridDim - 1);
            var gx1 = Math.Clamp((int)((bx + bound - _originX) * InvCellSize), 0, GridDim - 1);
            var gz0 = Math.Clamp((int)((bz - bound - _originZ) * InvCellSize), 0, GridDim - 1);
            var gz1 = Math.Clamp((int)((bz + bound - _originZ) * InvCellSize), 0, GridDim - 1);
            float c = MathF.Cos(yawRad), s = MathF.Sin(yawRad);
            var added = 0;
            for (var gz = gz0; gz <= gz1; gz++)
            {
                var cz = _originZ + (gz + 0.5f) * CellSize;
                for (var gx = gx0; gx <= gx1; gx++)
                {
                    var cx = _originX + (gx + 0.5f) * CellSize;
                    float dx = cx - bx, dz = cz - bz;
                    if (MathF.Abs(dx * c - dz * s) > hw || MathF.Abs(dx * s + dz * c) > hd) continue;
                    var cell = (gz << 6) | gx;
                    if (_blocked[cell] == 0) { _blocked[cell] = 1; added++; }
                }
            }
            return added;
        }

        private int StampSyntheticCityBlocks()
        {
            var count = 0;
            for (var bx = 8; bx <= 48; bx += 16)
                for (var bz = 8; bz <= 48; bz += 16)
                    if (bx != 24 || bz != 24)
                        count += StampRect(_originX + bx * CellSize, _originZ + bz * CellSize,
                            _originX + (bx + 6) * CellSize, _originZ + (bz + 5) * CellSize);
            return count;
        }

        private int StampRect(float x0, float z0, float x1, float z1)
        {
            var gx0 = Math.Clamp((int)((x0 - _originX) * InvCellSize), 0, GridDim - 1);
            var gx1 = Math.Clamp((int)((x1 - _originX) * InvCellSize), 0, GridDim - 1);
            var gz0 = Math.Clamp((int)((z0 - _originZ) * InvCellSize), 0, GridDim - 1);
            var gz1 = Math.Clamp((int)((z1 - _originZ) * InvCellSize), 0, GridDim - 1);
            var added = 0;
            for (var gz = gz0; gz <= gz1; gz++)
                for (var gx = gx0; gx <= gx1; gx++)
                {
                    var cell = (gz << 6) | gx;
                    if (_blocked[cell] == 0) { _blocked[cell] = 1; added++; }
                }
            return added;
        }
    }
}
