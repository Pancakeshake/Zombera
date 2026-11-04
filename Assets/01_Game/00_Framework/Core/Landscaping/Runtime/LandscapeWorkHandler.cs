// The agreed board contract, minus any reference to Zombera.Jobs. One worker
// claim at a time; a unit is a (cell, layer) commit. All ports are interfaces so
// the whole behaviour runs offline against recording fakes.
using System;
using System.Collections.Generic;

namespace Zombera.Landscaping
{
    public sealed partial class LandscapeWorkHandler
    {
        public const float NoiseIntervalSeconds = 2.5f;
        public const int SpoilCap = 10000;

        private sealed class Claim
        {
            public long WorkerId;
            public int Unit = -1;
            public float ProgressGameMinutes;
            public float NoiseAccumulator;
            public float WearGameMinutes;
            public bool NoisePulsed;
        }

        private struct TileTouch
        {
            public bool Used;
            public int TileX;
            public int TileZ;
            public float MinX;
            public float MinZ;
            public float MaxX;
            public float MaxZ;
            public float MinOldY;
            public float MaxOldY;
            public float MinNewY;
            public float MaxNewY;
        }

        private readonly LandscapeHandlerContext _context;
        private readonly List<Claim> _claims = new();
        private readonly LandscapeXpLedger _fallbackLedger = new LandscapeXpLedger();
        private bool[] _unitDirtPaid = Array.Empty<bool>();
        private TileTouch[] _passTouch = new TileTouch[8];
        private TileTouch[] _jobTouch = new TileTouch[8];
        private int _passTouchCount;
        private int _jobTouchCount;
        private int[] _unitOwner = Array.Empty<int>();
        private LandscapeJob _job;
        private int _lastPass = -1;
        private int _treeRemovals;

        public LandscapeWorkHandler(LandscapeHandlerContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public LandscapeWorkHandler(LandscapeJob job, LandscapeHandlerContext context)
            : this(context)
        {
            Start(job);
        }

        public LandscapeJob Job => _job;

        public int DoneCount => _job?.Plan.DoneCount ?? 0;

        public int UnitCommitCount { get; private set; }

        public int TreeRemovals => _treeRemovals;

        public int LastCommittedUnit { get; private set; } = -1;

        public int LastCommittedLayer => _job == null || LastCommittedUnit < 0
            ? -1
            : _job.Plan.GetUnit(LastCommittedUnit).Layer;

        public int GetClaimedUnit(long workerId)
        {
            Claim claim = FindClaim(workerId);
            return claim?.Unit ?? -1;
        }

        public void Start(LandscapeJob job)
        {
            _job = job ?? throw new ArgumentNullException(nameof(job));
            _unitOwner = new int[job.UnitCount];
            for (int i = 0; i < _unitOwner.Length; i++)
            {
                _unitOwner[i] = -1;
            }

            _claims.Clear();
            _unitDirtPaid = new bool[job.UnitCount];
            _passTouchCount = 0;
            _jobTouchCount = 0;
            _lastPass = job.Plan.CurrentPass;
            UnitCommitCount = 0;
            LastCommittedUnit = -1;
            _treeRemovals = 0;
        }

        public bool CanStart(long workerId)
        {
            return _job != null && !_job.Completed && _job.Plan.DoneCount < _job.Plan.UnitCount;
        }

        public bool TryGetWorkPoint(long workerId, out float x, out float z, out float radius)
        {
            x = 0f;
            z = 0f;
            radius = 0f;
            if (_job == null || _job.Completed)
            {
                return false;
            }

            Claim claim = FindClaim(workerId);
            if (claim != null && claim.Unit >= 0 && !_job.Plan.IsDone(claim.Unit))
            {
                WorkUnit held = _job.Plan.GetUnit(claim.Unit);
                x = held.WorldX;
                z = held.WorldZ;
                radius = 4f;
                return true;
            }

            int unit = FindNearestUnclaimedUnit();
            if (unit < 0)
            {
                return false;
            }

            claim ??= AddClaim(workerId);
            claim.Unit = unit;
            claim.ProgressGameMinutes = 0f;
            _unitOwner[unit] = _claims.IndexOf(claim);
            WorkUnit chosen = _job.Plan.GetUnit(unit);
            x = chosen.WorldX;
            z = chosen.WorldZ;
            radius = 4f;
            return true;
        }

        public LandscapeWorkStep Tick(long workerId, float dtWorkGameMinutes, float realDtSeconds,
                                      float rain01, float nowGameHour)
        {
            if (_job == null || _job.Completed)
            {
                return LandscapeWorkStep.Completed;
            }

            EnsureTreesCleared();
            Claim claim = EnsureClaim(workerId);
            if (claim == null)
            {
                return LandscapeWorkStep.Retarget;
            }

            ToolInfo tool = _context.Tools != null ? _context.Tools.Get(workerId) : ToolInfo.Hands;
            if (_job.RequiresBreakTool && !tool.HasBreak)
            {
                return LandscapeWorkStep.BlockedNeedsBreakTool;
            }

            if (NeedsDirt(claim) && !TakeDirt(claim))
            {
                return LandscapeWorkStep.BlockedNeedsDirt;
            }

            float rate = ToolRate(tool, rain01);
            float required = RequiredGameMinutes(claim.Unit);
            float work = dtWorkGameMinutes > 0f ? dtWorkGameMinutes * rate : 0f;
            claim.ProgressGameMinutes += work;
            ContributeNoise(workerId, claim, tool, realDtSeconds);
            ConsumeWear(workerId, claim, dtWorkGameMinutes);
            if (claim.ProgressGameMinutes + 1e-4f < required)
            {
                return LandscapeWorkStep.Continue;
            }

            int unitIndex = claim.Unit;
            CommitUnit(claim, tool, nowGameHour);
            LastCommittedUnit = unitIndex;
            UnitCommitCount++;
            if (_job.Plan.DoneCount >= _job.Plan.UnitCount)
            {
                AdvancePass();
                FinalizeJob();
                return LandscapeWorkStep.Completed;
            }

            AdvancePass();
            return LandscapeWorkStep.Retarget;
        }

        public void OnInterrupted(long workerId)
        {
            Claim claim = FindClaim(workerId);
            if (claim == null)
            {
                return;
            }

            // Nothing was written for a partial unit. Release the unit so any
            // worker (including a replacement) can claim it next.
            claim.ProgressGameMinutes = 0f;
            if (claim.Unit >= 0 && claim.Unit < _unitOwner.Length)
            {
                _unitOwner[claim.Unit] = -1;
                claim.Unit = -1;
            }
        }

        public void OnCompleted()
        {
            if (_job == null)
            {
                return;
            }

            AdvancePass();
            FinalizeJob();
        }

        private Claim EnsureClaim(long workerId)
        {
            Claim claim = FindClaim(workerId);
            if (claim != null && claim.Unit >= 0 && !_job.Plan.IsDone(claim.Unit))
            {
                return claim;
            }

            return TryGetWorkPoint(workerId, out _, out _, out _) ? FindClaim(workerId) : null;
        }

        private Claim FindClaim(long workerId)
        {
            for (int i = 0; i < _claims.Count; i++)
            {
                if (_claims[i].WorkerId == workerId)
                {
                    return _claims[i];
                }
            }

            return null;
        }

        private Claim AddClaim(long workerId)
        {
            var claim = new Claim { WorkerId = workerId };
            _claims.Add(claim);
            return claim;
        }

        private int FindNearestUnclaimedUnit()
        {
            int pass = _job.Plan.CurrentPass;
            if (pass < 0)
            {
                return -1;
            }

            float centreX = _job.Brush.CentreX;
            float centreZ = _job.Brush.CentreZ;
            int best = -1;
            double bestDistance = double.MaxValue;
            for (int u = 0; u < _job.Plan.UnitCount; u++)
            {
                if (_job.Plan.IsDone(u) || _unitOwner[u] >= 0)
                {
                    continue;
                }

                WorkUnit unit = _job.Plan.GetUnit(u);
                if (unit.Layer != pass)
                {
                    continue;
                }

                double dx = unit.WorldX - centreX;
                double dz = unit.WorldZ - centreZ;
                double distance = dx * dx + dz * dz;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = u;
                }
            }

            if (best >= 0)
            {
                return best;
            }

            for (int u = 0; u < _job.Plan.UnitCount; u++)
            {
                if (!_job.Plan.IsDone(u) && _unitOwner[u] < 0)
                {
                    return u;
                }
            }

            return -1;
        }

        private float RequiredGameMinutes(int unit)
        {
            VolumeResult volume = _job.Plan.MeasureUnit(unit);
            float stone = _job.RequiresBreakTool ? 1f : 0f;
            return WorkRates.WorkAmountGameMinutes(volume.CutM3, volume.FillM3, _job.Op, stone);
        }

        private static float ToolRate(in ToolInfo tool, float rain01)
        {
            int digTier = tool.HasDig ? tool.DigTier : -1;
            float rate = WorkRates.ToolMultiplier(digTier) * WorkRates.QualityMultiplier(tool.Quality);
            rate *= WorkRates.WeatherMultiplier(rain01);
            return rate > 0.0001f ? rate : 0.0001f;
        }

        private bool NeedsDirt(Claim claim)
        {
            if (claim.Unit < 0 || _unitDirtPaid[claim.Unit]) return false;
            if (_job.Op != LandscapeOp.Raise && _job.Op != LandscapeOp.Flatten) return false;
            VolumeResult volume = _job.Plan.MeasureUnit(claim.Unit);
            return volume.FillM3 > 0f;
        }

        private bool TakeDirt(Claim claim)
        {
            if (_unitDirtPaid[claim.Unit])
            {
                return true;
            }

            if (_context.Material == null)
            {
                _unitDirtPaid[claim.Unit] = true;
                return true;
            }

            VolumeResult volume = _job.Plan.MeasureUnit(claim.Unit);
            double wanted = (double)volume.FillM3 * LandscapeConstants.DirtUnitsPerCubicMeter +
                            _job.DirtTakeCarry;
            int units = (int)Math.Floor(wanted + 1e-6);
            WorkUnit unit = _job.Plan.GetUnit(claim.Unit);
            if (units > 0 && !_context.Material.TryTakeDirt(unit.WorldX, unit.WorldZ, units))
            {
                return false;
            }

            _job.DirtTakeCarry = wanted - units;
            _job.DirtTakenUnits += units;
            _unitDirtPaid[claim.Unit] = true;
            return true;
        }

        /// <summary>One durability use per worked game-hour (PLAN §8.2); wear amounts are ours.</summary>
        private void ConsumeWear(long workerId, Claim claim, float workedGameMinutes)
        {
            if (!(_context.Tools is IWorkerToolWear wear) || workedGameMinutes <= 0f)
            {
                return;
            }

            claim.WearGameMinutes += workedGameMinutes;
            while (claim.WearGameMinutes >= 60f)
            {
                claim.WearGameMinutes -= 60f;
                wear.Wear(workerId, 1);
            }
        }

        private void ContributeNoise(long workerId, Claim claim, in ToolInfo tool, float realDtSeconds)
        {
            if (_context.Noise == null || realDtSeconds <= 0f)
            {
                return;
            }

            claim.NoiseAccumulator += realDtSeconds;
            if (!claim.NoisePulsed)
            {
                EmitNoise(workerId, claim, tool);
                claim.NoisePulsed = true;
                claim.NoiseAccumulator = 0f;
                return;
            }

            if (claim.NoiseAccumulator < NoiseIntervalSeconds)
            {
                return;
            }

            claim.NoiseAccumulator -= NoiseIntervalSeconds;
            EmitNoise(workerId, claim, tool);
        }

        private void EmitNoise(long workerId, Claim claim, in ToolInfo tool)
        {
            WorkUnit unit = _job.Plan.GetUnit(claim.Unit);
            float y = LandscapeSurfaceIO.TrySampleHeight(_context.Surfaces, unit.WorldX, unit.WorldZ,
                                                         out float height)
                ? height
                : 0f;
            _context.Noise.Emit(unit.WorldX, y, unit.WorldZ, NoiseRadius(tool, _job.RequiresBreakTool),
                                workerId);
        }

        public static float NoiseRadius(in ToolInfo tool, bool stone)
        {
            if (stone && tool.HasBreak)
            {
                return 25f;
            }

            return tool.HasDig ? 12f : 6f;
        }

        private void EnsureTreesCleared()
        {
            if (_job.TreesCleared)
            {
                return;
            }

            _job.TreesCleared = true;
            WorldRectXZ brushRect = WorldRectXZ.FromBrush(_job.Brush);
            int x0 = _job.Plan.OriginX;
            int z0 = _job.Plan.OriginZ;
            TileSpan span = WorldSampleGrid.GetTileSpan(x0, z0, _job.Plan.Width, _job.Plan.Height);
            for (int i = 0; i < span.Count; i++)
            {
                TileLocalRect rect = span[i];
                if (!_context.Surfaces.TryGet(rect.TileX, rect.TileZ, out ITerrainTileSurface surface))
                {
                    continue;
                }

                float tileMinX = rect.TileX * LandscapeConstants.TileSizeMeters;
                float tileMinZ = rect.TileZ * LandscapeConstants.TileSizeMeters;
                var tileRect = new WorldRectXZ(tileMinX, tileMinZ,
                                               tileMinX + LandscapeConstants.TileSizeMeters,
                                               tileMinZ + LandscapeConstants.TileSizeMeters);
                WorldRectXZ overlap = brushRect.Intersect(tileRect);
                if (overlap.Width <= 0f || overlap.Height <= 0f)
                {
                    continue;
                }

                _treeRemovals += surface.RemoveTreesInside(overlap);
            }
        }

        private void AdvancePass()
        {
            int pass = _job.Plan.CurrentPass;
            if (pass == _lastPass)
            {
                return;
            }

            EmitPassRebake();
            _passTouchCount = 0;
            _lastPass = pass;
        }

        private void FinalizeJob()
        {
            if (_job.Completed)
            {
                return;
            }

            _context.Queue?.Flush();
            EmitFinalRebake();
            _job.Completed = true;
        }
    }
}
