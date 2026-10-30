// Scavenge handler: one Inventory ContainerSearch per active claim from a small preallocated pool.
// Tick drives the search (board game-minutes converted to the real seconds ContainerSearch expects);
// on completion the looted stacks move into the worker's bag and any overflow stays in the container.
// The search duration is scaled so it ends exactly when the board's 2-game-minute Progress01 reaches 1;
// Inventory still owns the timer, the loot roll and the noise/theft reports.
using System;
using System.Collections.Generic;
using Zombera.Inventory;

namespace Zombera.Jobs.Handlers
{
    public sealed class ScavengeJobHandler : IJobWorkHandler
    {
        // DayNightController's 1200 real seconds per 24-hour game day, inverted: 1 game-minute = 0.8333 s.
        public const float RealSecondsPerGameMinute = 1200f / 1440f;

        private const int PoolSize = 4;

        private readonly IScavengeSearchSource _source;
        private readonly ScavengeClaim[] _claims = new ScavengeClaim[PoolSize];
        private readonly List<ItemInstance> _lootBuffer = new(16);

        // Reused for every looted stack; Clear() before each use keeps warm moves at 0 bytes.
        private readonly ItemTransaction _transaction = new();

        public ScavengeJobHandler(IScavengeSearchSource source)
        {
            _source = source ?? throw new ArgumentNullException(nameof(source));
            for (var i = 0; i < _claims.Length; i++)
            {
                _claims[i] = new ScavengeClaim();
            }
        }

        public bool CanStart(in IJobWorker worker, in JobView job)
        {
            if (!ScavengeJobArgs.TryGetContainerId(in job, out var containerId) ||
                !_source.TryGetStore(containerId, out _) ||
                !_source.TryGetWorkerBag(worker.WorkerId, out _))
            {
                return false;
            }

            return Find(worker.WorkerId, job.Id.Value) != null || FindFree() != null;
        }

        public WorkResult Tick(in IJobWorker worker, in JobView job, float dtWork)
        {
            var claim = Find(worker.WorkerId, job.Id.Value);
            if (claim == null)
            {
                claim = BeginClaim(worker.WorkerId, in job);
                if (claim == null)
                {
                    return WorkResult.Blocked;
                }
            }

            if (claim.AwaitingDone)
            {
                claim.Reset();
                return WorkResult.Done;
            }

            if (claim.Search.Tick(dtWork * RealSecondsPerGameMinute, out _))
            {
                return WorkResult.Continue;
            }

            // Let this tick's progress land on 1 before ending the job on the next tick.
            MoveLoot(claim, worker.WorkerId);
            claim.AwaitingDone = true;
            return WorkResult.Continue;
        }

        public void OnInterrupted(in IJobWorker worker, in JobView job, InterruptReason reason)
        {
            var claim = Find(worker.WorkerId, job.Id.Value);
            claim?.Reset();
        }

        public void OnCompleted(in JobView job)
        {
            for (var i = 0; i < _claims.Length; i++)
            {
                if (_claims[i].Active && _claims[i].JobId == job.Id.Value)
                {
                    _claims[i].Reset();
                }
            }
        }

        public bool TryGetWorkPoint(in IJobWorker worker, in JobView job, out JobVec2 point, out float radius)
        {
            point = job.Position;
            radius = job.Radius > 0f ? job.Radius : ScavengeJobArgs.ArrivalRadius;
            return true;
        }

        // ---------------------------------------------------------------- claims

        private ScavengeClaim BeginClaim(long workerId, in JobView job)
        {
            if (!ScavengeJobArgs.TryGetContainerId(in job, out var containerId) ||
                !_source.TryGetWorkerBag(workerId, out _))
            {
                return null;
            }

            var claim = FindFree();
            if (claim == null)
            {
                return null;
            }

            var baseSeconds = _source.BaseSearchSeconds(containerId);
            var multiplier = DurationMultiplierFor(baseSeconds);
            claim.Search ??= _source.CreateSearch();
            claim.Search.ScavengingLevel = 1; // the board already applied skill speed to dtWork
            if (!claim.Search.Begin(_source.UnitIdOf(workerId), containerId, multiplier))
            {
                return null;
            }

            claim.Active = true;
            claim.AwaitingDone = false;
            claim.WorkerId = workerId;
            claim.JobId = job.Id.Value;
            claim.ContainerId = containerId;
            return claim;
        }

        // Progress01 = sum(dtWork)/WorkAmount and dtWork already carries the worker's skill, so search
        // length = WorkAmount * g; multiplier = that / (base * factor(1)) keeps skill out of the search.
        public static float DurationMultiplierFor(float baseSearchSeconds)
        {
            var scaled = baseSearchSeconds * ContainerSearchTuning.ScavengingFactor(1);
            if (scaled <= 0f)
            {
                return 1f;
            }

            var multiplier = ScavengeJobArgs.DisplayWorkMinutes * RealSecondsPerGameMinute / scaled;
            if (multiplier < 0.1f)
            {
                return 0.1f;
            }

            return multiplier > 10f ? 10f : multiplier;
        }

        private ScavengeClaim Find(long workerId, long jobId)
        {
            for (var i = 0; i < _claims.Length; i++)
            {
                var claim = _claims[i];
                if (claim.Active && claim.WorkerId == workerId && claim.JobId == jobId)
                {
                    return claim;
                }
            }

            return null;
        }

        private ScavengeClaim FindFree()
        {
            for (var i = 0; i < _claims.Length; i++)
            {
                if (!_claims[i].Active)
                {
                    return _claims[i];
                }
            }

            return null;
        }

        private void MoveLoot(ScavengeClaim claim, long workerId)
        {
            if (!claim.Search.Complete().Completed ||
                !_source.TryGetStore(claim.ContainerId, out var container) ||
                !_source.TryGetWorkerBag(workerId, out var bag))
            {
                return;
            }

            _lootBuffer.Clear();
            container.CopyInstances(_lootBuffer);
            for (var i = 0; i < _lootBuffer.Count; i++)
            {
                var item = _lootBuffer[i];
                if (bag.CanAdd(item, item.Quantity))
                {
                    Move(container, bag, item);
                }
            }
        }

        private ItemTransactionResult Move(IItemStore from, IItemStore to, ItemInstance item)
        {
            var transaction = _transaction;
            transaction.Clear();
            transaction.AddInstance(from, to, item.InstanceId, item.Quantity);
            return ItemTransactions.TryApply(transaction, out _);
        }
    }

    internal sealed class ScavengeClaim
    {
        public bool Active;
        public long WorkerId;
        public long JobId;
        public string ContainerId;
        public ContainerSearch Search;
        public bool AwaitingDone;

        public void Reset()
        {
            if (Search != null && Search.IsRunning)
            {
                Search.Cancel();
            }

            Active = false;
            AwaitingDone = false;
            WorkerId = 0L;
            JobId = 0L;
            ContainerId = null;
        }
    }
}
