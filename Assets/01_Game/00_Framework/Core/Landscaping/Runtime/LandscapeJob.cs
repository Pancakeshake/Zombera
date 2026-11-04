// A posted landscaping job: fixed limits, the planned target delta, committed
// totals and the per-worker XP totals. Capture/Restore round-trips through the
// plain LandscapeJobState DTO so an in-progress job survives save/load.
using System;

namespace Zombera.Landscaping
{
    public sealed class LandscapeJob
    {
        public long JobId;
        public LandscapeOp Op;
        public BrushShape Brush;
        public OpParams Params;
        public JobPlan Plan;
        public LandscapeLimits Limits;
        public bool RequiresBreakTool;
        public SurfaceFamily Family;
        public float DistanceToWater;
        public float NominalCutM3;
        public float NominalFillM3;
        public float WorkAmountGameMinutes;
        public float[] TargetDelta;
        public YieldAccumulator Yield;
        public int SpoilUnits;
        public double DirtTakeCarry;
        public int DirtTakenUnits;
        public float CommittedCutM3;
        public float CommittedFillM3;
        public bool TreesCleared;
        public bool Completed;
        public long[] XpWorkers;
        public float[] XpTotals;

        public int UnitCount => Plan.UnitCount;

        public float TotalXp
        {
            get
            {
                if (XpTotals == null)
                {
                    return 0f;
                }

                float total = 0f;
                for (int i = 0; i < XpTotals.Length; i++)
                {
                    total += XpTotals[i];
                }

                return total;
            }
        }

        public static LandscapeJob Create(long jobId, LandscapeOrder order, in LandscapeLimits limits,
                                          ITerrainSurfaceSource surfaces)
        {
            if (order == null)
            {
                throw new ArgumentNullException(nameof(order));
            }

            BrushShape brush = LandscapeSampling.SnapNarrowAxis(order.Brush);
            JobPlan plan = LandscapeSampling.BuildPlan(order.Op, order.Params, brush, surfaces,
                                                       out float[] target, out float cut,
                                                       out float fill);
            float stone = order.Stone ? 1f : 0f;
            return new LandscapeJob
            {
                JobId = jobId,
                Op = order.Op,
                Brush = brush,
                Params = order.Params,
                Plan = plan,
                Limits = limits,
                RequiresBreakTool = order.Stone,
                Family = order.Family,
                DistanceToWater = order.DistanceToWater,
                NominalCutM3 = cut,
                NominalFillM3 = fill,
                WorkAmountGameMinutes = WorkRates.WorkAmountGameMinutes(cut, fill, order.Op, stone),
                TargetDelta = target,
            };
        }

        public void AddXp(long workerId, float xp)
        {
            if (XpWorkers == null)
            {
                XpWorkers = new long[1];
                XpTotals = new float[1];
                XpWorkers[0] = workerId;
                XpTotals[0] = xp;
                return;
            }

            for (int i = 0; i < XpWorkers.Length; i++)
            {
                if (XpWorkers[i] == workerId)
                {
                    XpTotals[i] += xp;
                    return;
                }
            }

            int grown = XpWorkers.Length;
            Array.Resize(ref XpWorkers, grown + 1);
            Array.Resize(ref XpTotals, grown + 1);
            XpWorkers[grown] = workerId;
            XpTotals[grown] = xp;
        }

        public float GetXpTotal(long workerId)
        {
            if (XpWorkers == null)
            {
                return 0f;
            }

            for (int i = 0; i < XpWorkers.Length; i++)
            {
                if (XpWorkers[i] == workerId)
                {
                    return XpTotals[i];
                }
            }

            return 0f;
        }

        public LandscapeJobState CaptureBase()
        {
            var state = new LandscapeJobState
            {
                jobId = JobId,
                op = (int)Op,
                brushKind = (int)Brush.Kind,
                brushCentreX = Brush.CentreX,
                brushCentreZ = Brush.CentreZ,
                brushRadius = Brush.Radius,
                brushWidth = Brush.Width,
                brushHeight = Brush.Height,
                brushYaw = Brush.YawDegrees,
                brushFalloff = Brush.FalloffMeters,
                paramAmount = Params.Amount,
                paramTargetHeight = Params.TargetHeight,
                paramStrength = Params.Strength,
                limitMaxDepth = Limits.MaxDepth,
                limitMaxHeight = Limits.MaxHeight,
                limitMaxVolume = Limits.MaxVolume,
                limitMaxBrushSide = Limits.MaxBrushSide,
                limitEased = Limits.Eased01,
                planOriginX = Plan.OriginX,
                planOriginZ = Plan.OriginZ,
                planWidth = Plan.Width,
                planHeight = Plan.Height,
                planTargetDelta = Copy(TargetDelta),
                doneUnits = CaptureDoneUnits(),
                requiresBreakTool = RequiresBreakTool,
                surfaceFamily = (int)Family,
                distanceToWater = DistanceToWater,
                nominalCutM3 = NominalCutM3,
                nominalFillM3 = NominalFillM3,
                workAmountGameMinutes = WorkAmountGameMinutes,
                treesCleared = TreesCleared,
                completed = Completed,
                committedCutM3 = CommittedCutM3,
                committedFillM3 = CommittedFillM3,
                spoilUnits = SpoilUnits,
                dirtTakeCarry = DirtTakeCarry,
                dirtTakenUnits = DirtTakenUnits,
                xpWorkers = Copy(XpWorkers),
                xpTotals = Copy(XpTotals),
            };
            Yield.GetCarry(out state.yieldDirtCarry, out state.yieldStoneCarry, out state.yieldClayCarry);
            state.yieldDirtUnits = Yield.DirtUnits;
            state.yieldStoneUnits = Yield.StoneUnits;
            state.yieldClayUnits = Yield.ClayUnits;
            return state;
        }

        public static LandscapeJob Restore(LandscapeJobState state)
        {
            if (state == null)
            {
                throw new ArgumentNullException(nameof(state));
            }

            float[] target = Copy(state.planTargetDelta);
            JobPlan plan = JobPlanner.Build(state.planOriginX, state.planOriginZ, state.planWidth,
                                            state.planHeight, target);
            var job = new LandscapeJob
            {
                JobId = state.jobId,
                Op = (LandscapeOp)state.op,
                Brush = RestoreBrush(state),
                Params = new OpParams(state.paramAmount, state.paramTargetHeight, state.paramStrength),
                Plan = plan,
                Limits = new LandscapeLimits
                {
                    MaxDepth = state.limitMaxDepth,
                    MaxHeight = state.limitMaxHeight,
                    MaxVolume = state.limitMaxVolume,
                    MaxBrushSide = state.limitMaxBrushSide,
                    Eased01 = state.limitEased,
                },
                RequiresBreakTool = state.requiresBreakTool,
                Family = (SurfaceFamily)state.surfaceFamily,
                DistanceToWater = state.distanceToWater,
                NominalCutM3 = state.nominalCutM3,
                NominalFillM3 = state.nominalFillM3,
                WorkAmountGameMinutes = state.workAmountGameMinutes,
                TargetDelta = target,
                TreesCleared = state.treesCleared,
                Completed = state.completed,
                CommittedCutM3 = state.committedCutM3,
                CommittedFillM3 = state.committedFillM3,
                SpoilUnits = state.spoilUnits,
                DirtTakeCarry = state.dirtTakeCarry,
                DirtTakenUnits = state.dirtTakenUnits,
                XpWorkers = Copy(state.xpWorkers),
                XpTotals = Copy(state.xpTotals),
            };
            job.Yield.SetCarry(state.yieldDirtCarry, state.yieldStoneCarry, state.yieldClayCarry);
            job.Yield.DirtUnits = state.yieldDirtUnits;
            job.Yield.StoneUnits = state.yieldStoneUnits;
            job.Yield.ClayUnits = state.yieldClayUnits;
            RestoreDoneUnits(job, state.doneUnits);
            return job;
        }

        private static BrushShape RestoreBrush(LandscapeJobState state)
        {
            if ((BrushKind)state.brushKind == BrushKind.Circle)
            {
                return BrushShape.Circle(state.brushCentreX, state.brushCentreZ, state.brushRadius,
                                         state.brushFalloff);
            }

            return BrushShape.Rect(state.brushCentreX, state.brushCentreZ, state.brushWidth,
                                   state.brushHeight, state.brushYaw, state.brushFalloff);
        }

        private int[] CaptureDoneUnits()
        {
            int done = Plan.DoneCount;
            var units = new int[done];
            int cursor = 0;
            for (int i = 0; i < Plan.UnitCount; i++)
            {
                if (Plan.IsDone(i))
                {
                    units[cursor++] = i;
                }
            }

            return units;
        }

        private static void RestoreDoneUnits(LandscapeJob job, int[] doneUnits)
        {
            if (doneUnits == null)
            {
                return;
            }

            for (int i = 0; i < doneUnits.Length; i++)
            {
                int unit = doneUnits[i];
                if (unit >= 0 && unit < job.Plan.UnitCount)
                {
                    job.Plan.MarkDone(unit);
                }
            }
        }

        private static float[] Copy(float[] source)
        {
            if (source == null)
            {
                return null;
            }

            var copy = new float[source.Length];
            Array.Copy(source, copy, source.Length);
            return copy;
        }

        private static long[] Copy(long[] source)
        {
            if (source == null)
            {
                return null;
            }

            var copy = new long[source.Length];
            Array.Copy(source, copy, source.Length);
            return copy;
        }
    }
}
