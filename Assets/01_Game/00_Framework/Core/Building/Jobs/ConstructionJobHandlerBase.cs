// Shared engine for the four construction handlers (PLAN §6.1-§6.3). One ConstructionSite per live
// job tracks progress and the one-shot material take; progress and `consumed` are written back to the
// StructureRecord after every tick so an interrupt, a save round trip or a new worker resumes from
// exactly there. Skill is never re-applied here: dtWork already carries it from the board.
using System;
using System.Collections.Generic;
using Zombera.Jobs;

namespace Zombera.Building
{
    /// <summary>Base class of <c>build</c>, <c>upgrade</c>, <c>deconstruct</c> and <c>repair</c>.</summary>
    public abstract class ConstructionJobHandlerBase : IJobWorkHandler
    {
        private const int MaxLiveJobs = 64;
        private const float FallbackArrivalRadius = 1.5f;

        private readonly IConstructionJobContext _context;
        private readonly ConstructionJobPoster _poster;
        private readonly Dictionary<long, ActiveConstruction> _active = new(16);

        protected ConstructionJobHandlerBase(IConstructionJobContext context, ConstructionJobPoster poster)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _poster = poster ?? throw new ArgumentNullException(nameof(poster));
        }

        /// <summary>Which of the four jobs this handler serves.</summary>
        public abstract ConstructionJobType JobType { get; }

        /// <summary>The board type id this handler is registered under.</summary>
        public abstract string TypeId { get; }

        public bool CanStart(in IJobWorker worker, in JobView job)
        {
            if (!_context.TryGetRecord(job.OwnerId, out var record) ||
                !_context.TryGetDef(record.DefId, out var def) ||
                !TryResolveTiers(record, def, out var currentTier, out var targetTier))
            {
                return false;
            }

            if (record.Consumed)
            {
                return true; // a resumed job already paid on the first tick
            }

            var cost = ConstructionJobRules.ReservedMaterials(JobType, def, currentTier, targetTier, record.Hp);
            return cost.Length == 0 || _context.CanConsume(worker.WorkerId, job.OwnerId, cost);
        }

        public WorkResult Tick(in IJobWorker worker, in JobView job, float dtWork)
        {
            var active = Resolve(job.Id.Value, job.OwnerId, worker.WorkerId);
            if (active == null)
            {
                return WorkResult.Blocked;
            }

            // The take belongs to whoever ticks now: a worker blocked on a shortfall can hand the job
            // to another builder, and that builder's bag must pay (PLAN §6.3).
            active.MaterialPort.WorkerId = worker.WorkerId;
            var result = active.Site.AddWork(dtWork);
            SaveProgress(active);

            switch (result)
            {
                case WorkTickResult.Completed:
                    Complete(job.Id.Value, active, worker.WorkerId);
                    return WorkResult.Done;
                case WorkTickResult.Progressed:
                    _context.OnWorkTicked(worker.WorkerId, job.OwnerId, JobType);
                    return WorkResult.Continue;
                case WorkTickResult.Blocked:
                    return WorkResult.Blocked;
                case WorkTickResult.Cancelled:
                case WorkTickResult.AlreadyComplete:
                    _active.Remove(job.Id.Value);
                    return WorkResult.Done;
                default:
                    return WorkResult.Continue;
            }
        }

        /// <summary>An interrupt keeps both progress and the consumed flag; a new worker resumes here.</summary>
        public void OnInterrupted(in IJobWorker worker, in JobView job, InterruptReason reason)
        {
            if (_active.TryGetValue(job.Id.Value, out var active))
            {
                active.Site.Interrupt();
                SaveProgress(active);
            }
        }

        public void OnCompleted(in JobView job)
        {
            _active.Remove(job.Id.Value);
            _poster.Release(job.OwnerId, JobType);
        }

        /// <summary>
        /// Drops a live entry for a job that stopped being ticked (a released solo hold, or a job
        /// cancelled and re-posted under a new id). Progress and the consumed flag are already on the
        /// record because every tick saves them; the next tick resolves a fresh site from there.
        /// </summary>
        public void ForgetActive(JobId jobId)
        {
            if (!jobId.IsNone)
            {
                _active.Remove(jobId.Value);
            }
        }

        public bool TryGetWorkPoint(in IJobWorker worker, in JobView job, out JobVec2 point, out float radius)
        {
            point = job.Position;
            radius = job.Radius > 0f ? job.Radius : FallbackArrivalRadius;

            if (!_context.TryGetRecord(job.OwnerId, out var record) ||
                !_context.TryGetDef(record.DefId, out var def) ||
                !_context.TryGetWorldPose(job.OwnerId, out var centre, out var yawDegrees))
            {
                // No pose: the spec position is already a ring point, and the board keeps it.
                return false;
            }

            radius = ConstructionWorkPoint.Radius(def);
            point = ConstructionWorkPoint.NearestRingPoint(def, centre, yawDegrees, worker.Position);
            return true;
        }

        /// <summary>
        /// Cancels a job and returns the §4.5 refund: 100% below 10% progress, else 50% rounded down.
        /// Nothing was taken before the first tick, so a job cancelled at progress 0 refunds nothing.
        /// </summary>
        public ItemCost[] Cancel(long jobId, long structureId, long workerId)
        {
            var active = _active.TryGetValue(jobId, out var existing)
                ? existing
                : Resolve(jobId, structureId, workerId);

            _active.Remove(jobId);
            _poster.Release(structureId, JobType);

            if (active == null || active.Site.IsCancelled)
            {
                return Array.Empty<ItemCost>();
            }

            var refund = active.Site.Cancel();
            if (!active.Site.Consumed)
            {
                refund = Array.Empty<ItemCost>();
            }

            if (refund.Length > 0)
            {
                _context.Refund(workerId, structureId, refund);
            }

            active.Record.Progress = 0f;
            active.Record.Consumed = false;
            active.Record.ReservedMaterials = Array.Empty<ItemCost>();
            _context.StoreRecord(active.Record);
            return refund;
        }

        private void Complete(long jobId, ActiveConstruction active, long workerId)
        {
            var record = active.Record;
            var def = active.Def;

            record.Progress = 1f;
            record.Consumed = active.Site.Consumed;
            record.ReservedMaterials = Array.Empty<ItemCost>();

            switch (JobType)
            {
                case ConstructionJobType.Build:
                    ApplyBuildComplete(record, def);
                    break;
                case ConstructionJobType.Upgrade:
                    ApplyUpgradeComplete(record, def, active.Site.TargetTier);
                    break;
                case ConstructionJobType.Deconstruct:
                    ApplyDeconstructComplete(record, def, workerId);
                    break;
                case ConstructionJobType.Repair:
                    ApplyRepairComplete(record, def);
                    break;
            }

            _active.Remove(jobId);
            _poster.Release(record.StructureId.Value, JobType);
            _context.StoreRecord(record);
            _context.ApplyCompletion(record, JobType, workerId);
        }

        private static void ApplyBuildComplete(StructureRecord record, BuildPieceDef def)
        {
            record.State = StructureState.Complete;
            record.Hp = def.MaxHpAt(record.Tier);
        }

        private static void ApplyUpgradeComplete(StructureRecord record, BuildPieceDef def, int targetTier)
        {
            var health = new StructureHealthModel(record.Hp, def.MaxHpAt(record.Tier), record.Tier);
            health.UpgradeTo(def, targetTier);
            record.Tier = (byte)targetTier;
            record.Hp = health.Hp;
            record.State = StructureState.Complete;
        }

        private static void ApplyRepairComplete(StructureRecord record, BuildPieceDef def)
        {
            var health = new StructureHealthModel(record.Hp, def.MaxHpAt(record.Tier), record.Tier);
            if (health.IsBroken)
            {
                health.RestoreFromBroken();
                record.State = StructureState.Complete;
            }
            else
            {
                health.SetHp(health.MaxHp);
            }

            record.Hp = health.Hp;
        }

        private void ApplyDeconstructComplete(StructureRecord record, BuildPieceDef def, long workerId)
        {
            var refund = DeconstructRefund.Compute(def, record.Tier);
            if (refund.Length > 0)
            {
                _context.Refund(workerId, record.StructureId.Value, refund);
            }

            record.Hp = 0f;
            record.State = StructureState.Broken;
        }

        // ---------------------------------------------------------------- state

        private ActiveConstruction Resolve(long jobId, long structureId, long workerId)
        {
            if (_active.TryGetValue(jobId, out var existing))
            {
                return existing;
            }

            if (!_context.TryGetRecord(structureId, out var record) ||
                !_context.TryGetDef(record.DefId, out var def) ||
                !TryResolveTiers(record, def, out var currentTier, out var targetTier) ||
                record.Progress >= 1f)
            {
                return null;
            }

            if (_active.Count >= MaxLiveJobs)
            {
                EvictLeastProgressed();
            }

            var materialPort = new ContextMaterialPort(_context, structureId, workerId);
            var site = new ConstructionSite(
                record.StructureId,
                def,
                JobType,
                currentTier,
                targetTier,
                record.Hp,
                materialPort);

            if (!site.TryRestoreProgress(record.Progress, record.Consumed))
            {
                return null;
            }

            var active = new ActiveConstruction(record, def, site, materialPort);
            _active[jobId] = active;
            return active;
        }

        private bool TryResolveTiers(StructureRecord record, BuildPieceDef def, out int currentTier, out int targetTier)
        {
            currentTier = record.Tier;
            targetTier = ConstructionJobSpec.TargetTierOf(JobType, record.Tier, def);
            if (!def.SupportsTier(currentTier))
            {
                return false;
            }

            return JobType != ConstructionJobType.Upgrade || targetTier > currentTier;
        }

        private void SaveProgress(ActiveConstruction active)
        {
            active.Record.Progress = active.Site.Progress;
            active.Record.Consumed = active.Site.Consumed;
            if (JobType == ConstructionJobType.Build)
            {
                active.Record.State = active.Site.State;
            }

            _context.StoreRecord(active.Record);
        }

        private void EvictLeastProgressed()
        {
            var found = false;
            var lowestKey = 0L;
            var lowestProgress = float.MaxValue;
            foreach (var pair in _active)
            {
                if (found && pair.Value.Site.Progress >= lowestProgress)
                {
                    continue;
                }

                found = true;
                lowestKey = pair.Key;
                lowestProgress = pair.Value.Site.Progress;
            }

            if (found)
            {
                _active.Remove(lowestKey);
            }
        }

        private sealed class ActiveConstruction
        {
            internal ActiveConstruction(
                StructureRecord record,
                BuildPieceDef def,
                ConstructionSite site,
                ContextMaterialPort materialPort)
            {
                Record = record;
                Def = def;
                Site = site;
                MaterialPort = materialPort;
            }

            internal StructureRecord Record { get; }
            internal BuildPieceDef Def { get; }
            internal ConstructionSite Site { get; }

            /// <summary>Kept so every tick can point the one-shot take at the worker ticking now.</summary>
            internal ContextMaterialPort MaterialPort { get; }
        }

        private sealed class ContextMaterialPort : IConstructionMaterialPort
        {
            private readonly IConstructionJobContext _context;
            private readonly long _structureId;

            internal ContextMaterialPort(IConstructionJobContext context, long structureId, long workerId)
            {
                _context = context;
                _structureId = structureId;
                WorkerId = workerId;
            }

            /// <summary>The worker whose bag pays for the first-tick take; retargeted on every tick.</summary>
            internal long WorkerId { get; set; }

            public bool TryConsume(ItemCost[] cost) => _context.TryConsume(WorkerId, _structureId, cost);
        }
    }
}
