// GodotSimdHordeFlowField.cs — Zero-GC Structure-of-Arrays (SoA) .NET 10 SIMD crowd steering
// kernel: 64x64 (2m) Dijkstra flow field, organic 0.85-1.15m personal-space separation with
// soft wave-fanning envelope, wall repulsion + tangential corner slide, individualized shambling
// gait/lurch + smooth yaw-slew inertia, and staggered 4-state undead habits.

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
        public const float CellSize = 2.0f, ArenaSize = GridDim * CellSize, SeparationRadius = 0.95f;
        private const int CoarseDim = 16, CoarseCells = CoarseDim * CoarseDim; // 8m cells -> 3x3 covers ~10-14m cascade
        private const float InvCellSize = 1.0f / CellSize, SoftEnvelopeScale = 1.32f, MaxSepSearchRadius = 1.62f;
        private const float SeparationStrength = 11.2f, VelocityBlendRate = 9.5f, WallPushWeight = 1.35f;

        private static readonly int[] DirDx = { 1, -1, 0, 0, 1, -1, 1, -1 };
        private static readonly int[] DirDz = { 0, 0, 1, -1, 1, 1, -1, -1 };
        private static readonly ushort[] DirCost = { 10, 10, 10, 10, 14, 14, 14, 14 };

        private readonly byte[] _blocked = new byte[GridCells], _aggroCoarse = new byte[CoarseCells];
        private readonly ushort[] _cost = new ushort[GridCells];
        private readonly float[] _flowX = new float[GridCells], _flowZ = new float[GridCells];
        private readonly float[] _wallNormX = new float[GridCells], _wallNormZ = new float[GridCells];
        private readonly int[] _bfsQueue = new int[GridCells], _bucketHead = new int[GridCells];
        private readonly Action<int> _parallelChunkCallback;

        private float[] _posX, _posZ, _velX, _velZ, _speed, _effSpeed, _goalFlowX, _goalFlowZ, _sepX, _sepZ;
        private float[] _yaw, _gaitScale, _gaitFreq, _gaitPhase, _lurchAmp, _limpBias, _yawSlew, _personalRadius, _flankBias, _aggroDelay;
        private byte[] _habitState;
        private int[] _agentNext;
        private int _count, _paddedCount, _capacity, _parallelChunkSize;
        private float _originX, _originZ, _minX, _maxX, _minZ, _maxZ, _simTimeSec, _stepDt, _preyX, _preyZ, _preySightSq;
        private bool _preyActive;

        public int AgentCount => _count;
        public int ObstacleCellCount { get; private set; }
        public float GoalX { get; private set; }
        public float GoalZ { get; private set; }
        public float SimTimeSec => _simTimeSec;
        public float[] PosX => _posX; public float[] PosZ => _posZ;
        public float[] VelX => _velX; public float[] VelZ => _velZ;
        public float[] Speed => _speed; public float[] Yaw => _yaw;
        public float[] GaitScale => _gaitScale; public float[] GaitFreq => _gaitFreq;
        public float[] GaitPhase => _gaitPhase; public float[] LurchAmp => _lurchAmp;
        public float[] LimpBias => _limpBias; public float[] PersonalRadius => _personalRadius;
        public byte[] HabitState => _habitState;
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
            GodotRealisticMovementHabits.BuildWallNormalField(_blocked, _wallNormX, _wallNormZ, GridDim, DirDx, DirDz);
        }

        public void SeedAgents(int count, int seed = 1337)
        {
            PrepareAgentCount(count);
            var rng = new Random(seed);
            for (var i = 0; i < count; i++)
            {
                float x, z; var tries = 0;
                do { x = _minX + (float)rng.NextDouble() * (ArenaSize - 1f); z = _minZ + (float)rng.NextDouble() * (ArenaSize - 1f); }
                while (++tries < 8 && IsCellBlockedWorld(x, z));
                InitAgent(i, x, z, seed + i * 31, UndeadHabitState.CascadingAggro, GodotRealisticMovementHabits.ComputeImmediateHordeSpeed(seed + i * 31));
            }
            ZeroPaddingTail();
        }

        public void SeedCluster(int count, float centerX, float centerZ, float spreadRadiusM, int seed = 707, UndeadHabitState initialState = UndeadHabitState.CascadingAggro)
        {
            PrepareAgentCount(count);
            var rng = new Random(seed);
            for (var i = 0; i < count; i++)
            {
                float x, z; var tries = 0;
                do { var ang = (float)rng.NextDouble() * MathF.Tau; var rad = MathF.Sqrt((float)rng.NextDouble()) * MathF.Max(0.4f, spreadRadiusM); x = Math.Clamp(centerX + MathF.Cos(ang) * rad, _minX, _maxX); z = Math.Clamp(centerZ + MathF.Sin(ang) * rad, _minZ, _maxZ); }
                while (++tries < 8 && IsCellBlockedWorld(x, z));
                InitAgent(i, x, z, seed + i * 43, initialState, GodotRealisticMovementHabits.ComputeImmediateHordeSpeed(seed + i * 43));
            }
            ZeroPaddingTail();
        }

        public void SetAgentForTest(int index, float x, float z, UndeadHabitState state = UndeadHabitState.Loiter)
        {
            if ((uint)index >= (uint)_count) return;
            _posX[index] = Math.Clamp(x, _minX, _maxX); _posZ[index] = Math.Clamp(z, _minZ, _maxZ);
            _velX[index] = _velZ[index] = _aggroDelay[index] = 0f;
            _habitState[index] = (byte)state;
        }

        public void NotifyNoiseStimulus(float worldX, float worldZ, float radiusM = 58f)
        {
            RebuildFlowField(worldX, worldZ);
            var rSq = radiusM * radiusM;
            for (var i = 0; i < _count; i++)
            {
                if (_habitState[i] >= (byte)UndeadHabitState.CascadingAggro) continue;
                float dx = _posX[i] - worldX, dz = _posZ[i] - worldZ;
                if (dx * dx + dz * dz > rSq) continue;
                _habitState[i] = (byte)UndeadHabitState.InvestigateNoise;
                _aggroDelay[i] = 0.25f + GodotRealisticMovementHabits.Hash01(i * 41 + 9) * 1.15f;
            }
        }

        public void SetPreyAlertPosition(float preyX, float preyZ, float sightRangeM = 16f, bool immediateFrontRow = true)
        {
            _preyActive = true; _preyX = preyX; _preyZ = preyZ; _preySightSq = sightRangeM * sightRangeM;
            RebuildFlowField(preyX, preyZ);
            if (!immediateFrontRow) return;
            var lungeSq = GodotRealisticMovementHabits.LungeDistanceM * GodotRealisticMovementHabits.LungeDistanceM;
            for (var i = 0; i < _count; i++)
            {
                float dx = preyX - _posX[i], dz = preyZ - _posZ[i], d2 = dx * dx + dz * dz;
                if (d2 > _preySightSq) continue;
                _habitState[i] = (byte)(d2 <= lungeSq ? UndeadHabitState.LungePursuit : UndeadHabitState.CascadingAggro);
                _aggroDelay[i] = 0f;
            }
        }

        public bool IsPointBlocked(float x, float z) => IsCellBlockedWorld(x, z);

        public void RebuildFlowField(float goalX, float goalZ)
        {
            GoalX = goalX; GoalZ = goalZ;
            Array.Fill(_cost, ushort.MaxValue);
            var gx = Math.Clamp((int)((goalX - _originX) * InvCellSize), 0, GridDim - 1);
            var gz = Math.Clamp((int)((goalZ - _originZ) * InvCellSize), 0, GridDim - 1);
            var startCell = FindNearestOpenCell(gx, gz);
            int head = 0, tail = 0; _cost[startCell] = 0; _bfsQueue[tail++] = startCell;

            while (head != tail)
            {
                var cell = _bfsQueue[head]; head = (head + 1) & (GridCells - 1);
                int cx = cell & (GridDim - 1), cz = cell >> 6;
                var baseCost = _cost[cell];
                for (var d = 0; d < 8; d++)
                {
                    int nx = cx + DirDx[d], nz = cz + DirDz[d];
                    if ((uint)nx >= GridDim || (uint)nz >= GridDim) continue;
                    var nCell = (nz << 6) | nx;
                    if (_blocked[nCell] != 0) continue;
                    var nextCost = (ushort)(baseCost + DirCost[d]);
                    if (nextCost >= _cost[nCell]) continue;
                    _cost[nCell] = nextCost; _bfsQueue[tail] = nCell; tail = (tail + 1) & (GridCells - 1);
                }
            }
            BuildGradientField();
            PrimeImmediateAdvance();
        }

        private void PrimeImmediateAdvance()
        {
            for (var i = 0; i < _count; i++)
            {
                if (_habitState[i] < (byte)UndeadHabitState.CascadingAggro || _velX[i] * _velX[i] + _velZ[i] * _velZ[i] > 0.25f) continue;
                var cell = (Math.Clamp((int)((_posZ[i] - _originZ) * InvCellSize), 0, GridDim - 1) << 6) | Math.Clamp((int)((_posX[i] - _originX) * InvCellSize), 0, GridDim - 1);
                float fx = _flowX[cell], fz = _flowZ[cell];
                if (fx * fx + fz * fz < 0.01f) { float dx = GoalX - _posX[i], dz = GoalZ - _posZ[i], d = MathF.Sqrt(MathF.Max(1e-4f, dx * dx + dz * dz)); fx = dx / d; fz = dz / d; }
                var ang = _flankBias[i] * 0.16f; float ca = MathF.Cos(ang), sa = MathF.Sin(ang), spd = _speed[i] * 0.95f;
                _velX[i] = (fx * ca - fz * sa) * spd; _velZ[i] = (fx * sa + fz * ca) * spd; _yaw[i] = MathF.Atan2(_velX[i], _velZ[i]);
            }
        }

        public void Step(float dt, bool allowParallel = false)
        {
            if (_count <= 0) return;
            _stepDt = Math.Clamp(dt, 0.005f, 0.1f); _simTimeSec += _stepDt;
            BuildSpatialHashAndAggroGrid();
            if (allowParallel && _count >= ParallelThreshold)
            {
                var chunks = Math.Clamp(System.Environment.ProcessorCount, 2, 16);
                _parallelChunkSize = (_count + chunks - 1) / chunks;
                Parallel.For(0, chunks, _parallelChunkCallback);
            }
            else ComputeSteeringRange(0, _count);
            IntegrateSimd(_stepDt);
            EnforceOpenCells();
        }

        public float ComputePositionChecksum()
        {
            var sum = 0f;
            for (var i = 0; i < _count; i++) sum += _posX[i] * 0.001f + _posZ[i] * 0.001f;
            return sum;
        }

        private void PrepareAgentCount(int count) { if (count > _capacity) AllocateAgentBuffers(count); _count = count; var w = Vector<float>.Count; _paddedCount = ((count + w - 1) / w) * w; _preyActive = false; }

        private void InitAgent(int i, float x, float z, int seed, UndeadHabitState state, float baseSpeed)
        {
            var g = GodotRealisticMovementHabits.BuildZombieGait(seed);
            _posX[i] = x; _posZ[i] = z; _velX[i] = _velZ[i] = _aggroDelay[i] = 0f;
            _speed[i] = _effSpeed[i] = Math.Clamp(baseSpeed, GodotRealisticMovementHabits.MinStage3HordeSpeedMps, GodotRealisticMovementHabits.MaxStage3HordeSpeedMps);
            _yaw[i] = GodotRealisticMovementHabits.WrapAnglePi(g.PhaseOffset);
            _gaitScale[i] = g.SpeedScale; _gaitFreq[i] = g.GaitFreq; _gaitPhase[i] = g.PhaseOffset;
            _lurchAmp[i] = g.LurchAmp; _limpBias[i] = g.LimpBias; _yawSlew[i] = g.YawSlewRadPerSec;
            _personalRadius[i] = g.PersonalRadius; _flankBias[i] = g.FlankBias; _habitState[i] = (byte)state;
        }

        private void ZeroPaddingTail()
        {
            for (var i = _count; i < _paddedCount; i++)
            { _posX[i] = _minX; _posZ[i] = _minZ; _speed[i] = _effSpeed[i] = 1.75f; _velX[i] = _velZ[i] = _goalFlowX[i] = _goalFlowZ[i] = _sepX[i] = _sepZ[i] = 0f; }
        }

        private void AllocateAgentBuffers(int requested)
        {
            var w = Vector<float>.Count;
            _capacity = ((Math.Max(requested, 64) + w - 1) / w) * w;
            _posX = new float[_capacity]; _posZ = new float[_capacity]; _velX = new float[_capacity]; _velZ = new float[_capacity];
            _speed = new float[_capacity]; _effSpeed = new float[_capacity]; _goalFlowX = new float[_capacity]; _goalFlowZ = new float[_capacity];
            _sepX = new float[_capacity]; _sepZ = new float[_capacity]; _yaw = new float[_capacity]; _gaitScale = new float[_capacity];
            _gaitFreq = new float[_capacity]; _gaitPhase = new float[_capacity]; _lurchAmp = new float[_capacity]; _limpBias = new float[_capacity];
            _yawSlew = new float[_capacity]; _personalRadius = new float[_capacity]; _flankBias = new float[_capacity];
            _aggroDelay = new float[_capacity]; _habitState = new byte[_capacity]; _agentNext = new int[_capacity];
        }

        private void BuildSpatialHashAndAggroGrid()
        {
            Array.Fill(_bucketHead, -1); Array.Clear(_aggroCoarse, 0, CoarseCells);
            float[] posX = _posX, posZ = _posZ; int[] head = _bucketHead, next = _agentNext;
            byte[] states = _habitState, coarse = _aggroCoarse; float ox = _originX, oz = _originZ;
            for (var i = 0; i < _count; i++)
            {
                var gx = Math.Clamp((int)((posX[i] - ox) * InvCellSize), 0, GridDim - 1);
                var gz = Math.Clamp((int)((posZ[i] - oz) * InvCellSize), 0, GridDim - 1);
                var cell = (gz << 6) | gx; next[i] = head[cell]; head[cell] = i;
                if (states[i] >= (byte)UndeadHabitState.CascadingAggro) coarse[((gz >> 2) << 4) | (gx >> 2)] = 1;
            }
        }

        private void ProcessSteeringChunk(int chunkIdx)
        {
            var start = chunkIdx * _parallelChunkSize; var end = Math.Min(start + _parallelChunkSize, _count);
            if (start < end) ComputeSteeringRange(start, end);
        }

        private void ComputeSteeringRange(int start, int end)
        {
            float ox = _originX, oz = _originZ, dt = _stepDt, tSec = _simTimeSec;
            for (var i = start; i < end; i++)
            {
                float px = _posX[i], pz = _posZ[i];
                var gx = Math.Clamp((int)((px - ox) * InvCellSize), 0, GridDim - 1);
                var gz = Math.Clamp((int)((pz - oz) * InvCellSize), 0, GridDim - 1);
                var cell = (gz << 6) | gx;

                var state = StepUndeadHabit(i, gx, gz, px, pz, dt);
                GodotRealisticMovementHabits.ComputeUndeadHabitGoal(
                    state, _flowX[cell], _flowZ[cell], px, pz, GoalX, GoalZ,
                    _gaitFreq[i], _gaitPhase[i], _lurchAmp[i], _limpBias[i], _flankBias[i], _aggroDelay[i], tSec,
                    out var fx, out var fz, out var spdFactor);
                float wnx = _wallNormX[cell], wnz = _wallNormZ[cell];
                if (wnx * wnx + wnz * wnz > 0.01f)
                    GodotRealisticMovementHabits.ComputeWallRepulsionAndSlide(fx, fz, wnx, wnz, WallPushWeight, out fx, out fz);

                _goalFlowX[i] = fx; _goalFlowZ[i] = fz; _effSpeed[i] = _speed[i] * spdFactor;
                ComputeSeparation(i, px, pz, gx, gz, out _sepX[i], out _sepZ[i]);

                float aimX = _velX[i] * 0.65f + fx * 0.35f, aimZ = _velZ[i] * 0.65f + fz * 0.35f;
                var targetYaw = aimX * aimX + aimZ * aimZ > 0.02f ? MathF.Atan2(aimX, aimZ)
                    : _yaw[i] + MathF.Sin(tSec * 0.8f + _gaitPhase[i]) * 0.25f;
                _yaw[i] = GodotRealisticMovementHabits.StepSmoothYaw(_yaw[i], targetYaw, _yawSlew[i], dt);
            }
        }

        private UndeadHabitState StepUndeadHabit(int i, int gx, int gz, float px, float pz, float dt)
        {
            var state = (UndeadHabitState)_habitState[i];
            float dx = GoalX - px, dz = GoalZ - pz, goalDistSq = dx * dx + dz * dz;
            var lungeSq = GodotRealisticMovementHabits.LungeDistanceM * GodotRealisticMovementHabits.LungeDistanceM;

            if (state >= UndeadHabitState.CascadingAggro)
            {
                state = goalDistSq <= lungeSq ? UndeadHabitState.LungePursuit : UndeadHabitState.CascadingAggro;
                _habitState[i] = (byte)state; return state;
            }
            if (_aggroDelay[i] > 0f)
            {
                if ((_aggroDelay[i] -= dt) <= 0f)
                {
                    _aggroDelay[i] = 0f;
                    if (state == UndeadHabitState.Loiter || HasNearbyCoarseAggro(gx, gz))
                    { state = UndeadHabitState.CascadingAggro; _habitState[i] = (byte)state; }
                }
                return state;
            }
            if (_preyActive && ((_preyX - px) * (_preyX - px) + (_preyZ - pz) * (_preyZ - pz)) <= _preySightSq)
            {
                state = goalDistSq <= lungeSq ? UndeadHabitState.LungePursuit : UndeadHabitState.CascadingAggro;
                _habitState[i] = (byte)state; return state;
            }
            if (HasNearbyCoarseAggro(gx, gz))
                _aggroDelay[i] = GodotRealisticMovementHabits.MinCascadeDelaySec + GodotRealisticMovementHabits.Hash01(i * 53 + 17)
                    * (GodotRealisticMovementHabits.MaxCascadeDelaySec - GodotRealisticMovementHabits.MinCascadeDelaySec);
            return state;
        }

        private void ComputeSeparation(int i, float px, float pz, int gx, int gz, out float sx, out float sz)
        {
            var myR = _personalRadius[i];
            float lx = px - (_originX + gx * CellSize), lz = pz - (_originZ + gz * CellSize);
            int minGx = lx < MaxSepSearchRadius && gx > 0 ? gx - 1 : gx;
            int maxGx = lx > (CellSize - MaxSepSearchRadius) && gx < GridDim - 1 ? gx + 1 : gx;
            int minGz = lz < MaxSepSearchRadius && gz > 0 ? gz - 1 : gz;
            int maxGz = lz > (CellSize - MaxSepSearchRadius) && gz < GridDim - 1 ? gz + 1 : gz;

            sx = 0f; sz = 0f;
            float[] posX = _posX, posZ = _posZ, radii = _personalRadius;
            int[] head = _bucketHead, next = _agentNext;
            for (var nz = minGz; nz <= maxGz; nz++)
            {
                var row = nz << 6;
                for (var nx = minGx; nx <= maxGx; nx++)
                    for (var other = head[row | nx]; other >= 0; other = next[other])
                    {
                        if (other == i) continue;
                        var sepR = 0.5f * (myR + radii[other]);
                        var outerR = sepR * SoftEnvelopeScale;
                        float dx = px - posX[other], dz = pz - posZ[other], d2 = dx * dx + dz * dz;
                        if (d2 >= outerR * outerR) continue;
                        if (d2 <= 1e-5f)
                        {
                            var a = GodotRealisticMovementHabits.Hash01(i * 31 + other * 13) * MathF.Tau;
                            sx += MathF.Cos(a) * SeparationStrength; sz += MathF.Sin(a) * SeparationStrength; continue;
                        }
                        var dist = MathF.Sqrt(d2); var invDist = 1f / dist;
                        var push = (outerR * invDist - 1f) * SeparationStrength * (dist < sepR ? 1.85f : 1.0f);
                        sx += dx * invDist * push; sz += dz * invDist * push;
                    }
            }
            float fx = _goalFlowX[i], fz = _goalFlowZ[i], fLenSq = fx * fx + fz * fz;
            if (fLenSq <= 0.04f) return;
            var invF = 1f / MathF.Sqrt(fLenSq); float fnx = fx * invF, fnz = fz * invF;
            float sepFwd = sx * fnx + sz * fnz, minAllowed = -0.05f * _effSpeed[i];
            if (sepFwd < minAllowed)
            {
                var excess = minAllowed - sepFwd;
                var lat = MathF.Min(excess, 2.2f) * 0.65f * (_flankBias[i] >= 0f ? 1f : -1f);
                sx += fnx * excess - fnz * lat; sz += fnz * excess + fnx * lat;
            }
            var sepSq = sx * sx + sz * sz; var maxSep = _effSpeed[i] * 1.20f;
            if (sepSq > maxSep * maxSep) { var sc = maxSep / MathF.Sqrt(sepSq); sx *= sc; sz *= sc; }
        }

        private bool HasNearbyCoarseAggro(int gx, int gz)
        {
            int cx = gx >> 2, cz = gz >> 2;
            int minX = Math.Max(0, cx - 1), maxX = Math.Min(CoarseDim - 1, cx + 1), minZ = Math.Max(0, cz - 1), maxZ = Math.Min(CoarseDim - 1, cz + 1);
            for (var z = minZ; z <= maxZ; z++)
                for (var x = minX; x <= maxX; x++)
                    if (_aggroCoarse[(z << 4) | x] != 0) return true;
            return false;
        }

        private void IntegrateSimd(float dt)
        {
            var width = Vector<float>.Count;
            var vDt = new Vector<float>(dt);
            var vBlend = new Vector<float>(Math.Clamp(VelocityBlendRate * dt, 0.05f, 1.0f));
            var vMinX = new Vector<float>(_minX); var vMaxX = new Vector<float>(_maxX);
            var vMinZ = new Vector<float>(_minZ); var vMaxZ = new Vector<float>(_maxZ);
            var vEps = new Vector<float>(1e-5f); var vOne = Vector<float>.One; var vCapMul = new Vector<float>(1.45f);

            for (var i = 0; i < _paddedCount; i += width)
            {
                var px = new Vector<float>(_posX, i); var pz = new Vector<float>(_posZ, i);
                var vx = new Vector<float>(_velX, i); var vz = new Vector<float>(_velZ, i);
                var spd = new Vector<float>(_effSpeed, i);
                var cap = Vector.Max(spd, new Vector<float>(_speed, i) * vCapMul);
                var desX = new Vector<float>(_goalFlowX, i) * spd + new Vector<float>(_sepX, i);
                var desZ = new Vector<float>(_goalFlowZ, i) * spd + new Vector<float>(_sepZ, i);
                vx += (desX - vx) * vBlend; vz += (desZ - vz) * vBlend;
                var magSq = vx * vx + vz * vz;
                var scale = Vector.ConditionalSelect(Vector.GreaterThan(magSq, cap * cap), cap / Vector.SquareRoot(Vector.Max(magSq, vEps)), vOne);
                vx *= scale; vz *= scale;
                px = Vector.Min(Vector.Max(px + vx * vDt, vMinX), vMaxX);
                pz = Vector.Min(Vector.Max(pz + vz * vDt, vMinZ), vMaxZ);
                vx.CopyTo(_velX, i); vz.CopyTo(_velZ, i); px.CopyTo(_posX, i); pz.CopyTo(_posZ, i);
            }
        }

        private void EnforceOpenCells()
        {
            for (var i = 0; i < _count; i++)
            {
                var gx = Math.Clamp((int)((_posX[i] - _originX) * InvCellSize), 0, GridDim - 1);
                var gz = Math.Clamp((int)((_posZ[i] - _originZ) * InvCellSize), 0, GridDim - 1);
                if (_blocked[(gz << 6) | gx] == 0) continue;
                var open = FindNearestOpenCell(gx, gz);
                _posX[i] = _originX + ((open & (GridDim - 1)) + 0.5f) * CellSize;
                _posZ[i] = _originZ + ((open >> 6) + 0.5f) * CellSize;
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
                        int nx = cx + DirDx[d], nz = cz + DirDz[d];
                        if ((uint)nx >= GridDim || (uint)nz >= GridDim) continue;
                        var nc = _cost[(nz << 6) | nx];
                        if (nc < bestCost) { bestCost = nc; bestDx = DirDx[d]; bestDz = DirDz[d]; }
                    }
                    var len = MathF.Sqrt(bestDx * bestDx + bestDz * bestDz);
                    _flowX[cell] = len > 0.01f ? bestDx / len : 0f; _flowZ[cell] = len > 0.01f ? bestDz / len : 0f;
                }
        }

        private int FindNearestOpenCell(int gx, int gz)
        {
            var start = (gz << 6) | gx; if (_blocked[start] == 0) return start;
            for (var r = 1; r < 12; r++)
                for (var dz = -r; dz <= r; dz++)
                    for (var dx = -r; dx <= r; dx++)
                    {
                        int nx = gx + dx, nz = gz + dz;
                        if ((uint)nx >= GridDim || (uint)nz >= GridDim) continue;
                        var c = (nz << 6) | nx; if (_blocked[c] == 0) return c;
                    }
            return start;
        }

        private bool IsCellBlockedWorld(float x, float z) =>
            _blocked[(Math.Clamp((int)((z - _originZ) * InvCellSize), 0, GridDim - 1) << 6) | Math.Clamp((int)((x - _originX) * InvCellSize), 0, GridDim - 1)] != 0;

        private int StampSceneBuildings(IReadOnlyList<WorldSimBuildingMeta> buildings)
        {
            var count = 0;
            for (var i = 0; i < buildings.Count; i++)
            {
                var b = buildings[i];
                float hw = MathF.Max(2.2f, b.Width * 0.5f) + 1.0f, hd = MathF.Max(2.2f, b.Depth * 0.5f) + 1.0f, bound = MathF.Sqrt(hw * hw + hd * hd);
                if (b.X + bound < _originX || b.X - bound > _originX + ArenaSize || b.Z + bound < _originZ || b.Z - bound > _originZ + ArenaSize) continue;
                count += StampRotatedObb(b.X, b.Z, hw, hd, b.YawRad);
            }
            return count;
        }

        private int StampRotatedObb(float bx, float bz, float hw, float hd, float yawRad)
        {
            var bound = MathF.Sqrt(hw * hw + hd * hd);
            int gx0 = Math.Clamp((int)((bx - bound - _originX) * InvCellSize), 0, GridDim - 1), gx1 = Math.Clamp((int)((bx + bound - _originX) * InvCellSize), 0, GridDim - 1);
            int gz0 = Math.Clamp((int)((bz - bound - _originZ) * InvCellSize), 0, GridDim - 1), gz1 = Math.Clamp((int)((bz + bound - _originZ) * InvCellSize), 0, GridDim - 1);
            float c = MathF.Cos(yawRad), s = MathF.Sin(yawRad); var added = 0;
            for (var gz = gz0; gz <= gz1; gz++)
            {
                var cz = _originZ + (gz + 0.5f) * CellSize;
                for (var gx = gx0; gx <= gx1; gx++)
                {
                    float dx = (_originX + (gx + 0.5f) * CellSize) - bx, dz = cz - bz;
                    if (MathF.Abs(dx * c - dz * s) > hw || MathF.Abs(dx * s + dz * c) > hd) continue;
                    var cell = (gz << 6) | gx; if (_blocked[cell] == 0) { _blocked[cell] = 1; added++; }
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
                        for (var gz = bz; gz <= bz + 5; gz++)
                            for (var gx = bx; gx <= bx + 6; gx++)
                            { var cell = (gz << 6) | gx; if (_blocked[cell] == 0) { _blocked[cell] = 1; count++; } }
            return count;
        }
    }
}
