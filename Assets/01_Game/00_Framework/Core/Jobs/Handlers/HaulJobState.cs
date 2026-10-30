// Per-claim and per-job state the haul handler pools so a Tick never allocates.
using Zombera.Inventory;

namespace Zombera.Jobs.Handlers
{
    internal enum HaulPhase
    {
        ToSource = 0,
        ToDestination = 1
    }

    internal sealed class HaulTrip
    {
        public bool Active;
        public long WorkerId;
        public long JobId;
        public HaulPhase Phase;
        public IItemStore Bag;
        public IItemStore Source;
        public IItemStore Destination;
        public string DefId;
        public string FilterTag;
        public JobVec2 SourcePosition;
        public JobVec2 DestinationPosition;
        public int Quantity;
        public long ReservationId;
        public HaulJobState Job;

        public void Begin(long workerId, HaulJobState job, IItemStore bag, int quantity, long reservationId)
        {
            Active = true;
            WorkerId = workerId;
            JobId = job.JobId;
            Phase = HaulPhase.ToSource;
            Job = job;
            Bag = bag;
            Source = job.Source;
            Destination = job.Destination;
            DefId = job.DefId;
            FilterTag = job.FilterTag;
            SourcePosition = job.SourcePosition;
            DestinationPosition = job.DestinationPosition;
            Quantity = quantity;
            ReservationId = reservationId;
        }

        public void Reset()
        {
            Active = false;
            WorkerId = 0L;
            JobId = 0L;
            Phase = HaulPhase.ToSource;
            Bag = null;
            Source = null;
            Destination = null;
            DefId = null;
            FilterTag = null;
            SourcePosition = default;
            DestinationPosition = default;
            Quantity = 0;
            ReservationId = 0L;
            Job = null;
        }
    }

    internal sealed class HaulJobState
    {
        public bool Active;
        public long JobId;
        public string DefId;
        public string FilterTag;
        public IItemStore Source;
        public IItemStore Destination;
        public JobVec2 SourcePosition;
        public JobVec2 DestinationPosition;
        public float UnitWeightKg;
        public int Target;
        public int Delivered;

        public void Begin(
            long jobId,
            in HaulArgs args,
            IItemStore source,
            IItemStore destination,
            JobVec2 sourcePosition,
            JobVec2 destinationPosition,
            float unitWeightKg)
        {
            Active = true;
            JobId = jobId;
            DefId = args.DefId;
            FilterTag = args.FilterTag;
            Source = source;
            Destination = destination;
            SourcePosition = sourcePosition;
            DestinationPosition = destinationPosition;
            UnitWeightKg = unitWeightKg;
            Target = args.Quantity;
            Delivered = 0;
        }

        public void Reset()
        {
            Active = false;
            JobId = 0L;
            DefId = null;
            FilterTag = null;
            Source = null;
            Destination = null;
            SourcePosition = default;
            DestinationPosition = default;
            UnitWeightKg = 0f;
            Target = 0;
            Delivered = 0;
        }
    }
}
