// Haul handler: reserve stock at a source store, carry it in the worker's bag, deliver it to a
// destination store, and repeat per trip until the job quantity is delivered. Every store, weight
// and nearest-store query comes from IHaulStoreResolver, so this file has no Unity dependency.
// Trip phases, reservations and transfers live in HaulJobHandler.Trips.cs.
using System;
using Zombera.Inventory;
using JobOwnerKind = Zombera.Jobs.OwnerKind;

namespace Zombera.Jobs.Handlers
{
    public sealed partial class HaulJobHandler : IJobWorkHandler
    {
        public const float ArrivalRadius = 1.5f;

        private const int MaxTrips = 8;
        private const int MaxJobs = 16;

        private readonly IHaulStoreResolver _resolver;
        private readonly HaulTrip[] _trips = new HaulTrip[MaxTrips];
        private readonly HaulJobState[] _jobs = new HaulJobState[MaxJobs];

        // One transfer journal for every leg; Clear() before each use keeps a warm trip at 0 bytes.
        private readonly ItemTransaction _transaction = new();

        public HaulJobHandler(IHaulStoreResolver resolver)
        {
            _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
            for (var i = 0; i < _trips.Length; i++)
            {
                _trips[i] = new HaulTrip();
            }

            for (var i = 0; i < _jobs.Length; i++)
            {
                _jobs[i] = new HaulJobState();
            }
        }

        public bool CanStart(in IJobWorker worker, in JobView job)
        {
            if (!HaulJobArgs.TryRead(in job, out var args) ||
                !_resolver.TryGetWorkerBag(worker.WorkerId, out var bag) ||
                !ResolveSource(in args, job.Position, out var source, out _))
            {
                return false;
            }

            var unitWeight = _resolver.UnitWeightKg(args.DefId);
            if (unitWeight <= 0f || _resolver.FreeKg(worker.WorkerId) < unitWeight)
            {
                return false;
            }

            return bag.CanAdd(args.DefId, 1) &&
                   CanReserveByDefId(source) &&
                   HasVisibleStock(source, args.DefId, ReservationKey(worker.WorkerId));
        }

        public WorkResult Tick(in IJobWorker worker, in JobView job, float dtWork)
        {
            var trip = FindTrip(worker.WorkerId, job.Id.Value);
            if (trip == null)
            {
                return BeginTrip(worker.WorkerId, in job);
            }

            return trip.Phase == HaulPhase.ToSource
                ? LoadAtSource(trip)
                : DeliverAtDestination(trip, in job);
        }

        public void OnInterrupted(in IJobWorker worker, in JobView job, InterruptReason reason)
        {
            var trip = FindTrip(worker.WorkerId, job.Id.Value);
            if (trip == null)
            {
                ReleaseJobIfUnused(job.Id.Value);
                return;
            }

            var jobId = trip.JobId;
            ReleaseReservation(trip);
            if (trip.Phase == HaulPhase.ToDestination)
            {
                DropCarried(trip);
            }

            trip.Reset();
            ReleaseJobIfUnused(jobId);
        }

        public void OnCompleted(in JobView job)
        {
            var state = FindJob(job.Id.Value);
            if (state != null)
            {
                ReleaseJob(state);
            }
        }

        public bool TryGetWorkPoint(in IJobWorker worker, in JobView job, out JobVec2 point, out float radius)
        {
            radius = job.Radius > 0f ? job.Radius : ArrivalRadius;
            var trip = FindTrip(worker.WorkerId, job.Id.Value);
            if (trip == null)
            {
                point = job.Position;
                return true;
            }

            point = trip.Phase == HaulPhase.ToSource ? trip.SourcePosition : trip.DestinationPosition;
            return true;
        }

        private HaulTrip FindTrip(long workerId, long jobId)
        {
            for (var i = 0; i < _trips.Length; i++)
            {
                var trip = _trips[i];
                if (trip.Active && trip.WorkerId == workerId && trip.JobId == jobId)
                {
                    return trip;
                }
            }

            return null;
        }

        private HaulJobState FindJob(long jobId)
        {
            for (var i = 0; i < _jobs.Length; i++)
            {
                var state = _jobs[i];
                if (state.Active && state.JobId == jobId)
                {
                    return state;
                }
            }

            return null;
        }

        private HaulTrip TakeFreeTrip()
        {
            for (var i = 0; i < _trips.Length; i++)
            {
                if (!_trips[i].Active)
                {
                    return _trips[i];
                }
            }

            return null;
        }

        private HaulJobState TakeFreeJob()
        {
            for (var i = 0; i < _jobs.Length; i++)
            {
                if (!_jobs[i].Active)
                {
                    return _jobs[i];
                }
            }

            return null;
        }

        private int InFlight(long jobId)
        {
            var total = 0;
            for (var i = 0; i < _trips.Length; i++)
            {
                var trip = _trips[i];
                if (trip.Active && trip.JobId == jobId)
                {
                    total += trip.Quantity;
                }
            }

            return total;
        }

        private void ReleaseJob(HaulJobState state)
        {
            for (var i = 0; i < _trips.Length; i++)
            {
                var trip = _trips[i];
                if (!trip.Active || trip.JobId != state.JobId)
                {
                    continue;
                }

                ReleaseReservation(trip);
                if (trip.Phase == HaulPhase.ToDestination)
                {
                    DropCarried(trip);
                }

                trip.Reset();
            }

            state.Reset();
        }

        private void ReleaseJobIfUnused(long jobId)
        {
            for (var i = 0; i < _trips.Length; i++)
            {
                if (_trips[i].Active && _trips[i].JobId == jobId)
                {
                    return;
                }
            }

            var state = FindJob(jobId);
            state?.Reset();
        }

        private static long ReservationKey(long workerId) => OwnerKey.Pack(JobOwnerKind.Board, workerId);
    }
}
