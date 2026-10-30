// Read-only projection of a job handed to work handlers and host code.
namespace Zombera.Jobs
{
    public readonly struct JobView
    {
        public JobId Id { get; }
        public JobState State { get; }
        public float Progress01 { get; }
        public JobVec2 Position { get; }
        public float Radius { get; }
        public string TypeId { get; }
        public float WorkAmount { get; }
        public OwnerKind OwnerKind { get; }
        public long OwnerId { get; }
        public string StationId { get; }

        // Owner-specific parameter bag (the haul handler encodes its def/source/destination here); may be null.
        public string[] RequiredItems { get; }

        public JobView(
            JobId id,
            JobState state,
            float progress01,
            JobVec2 position,
            float radius,
            string typeId,
            float workAmount)
            : this(id, state, progress01, position, radius, typeId, workAmount, OwnerKind.None, 0L, null, null)
        {
        }

        public JobView(
            JobId id,
            JobState state,
            float progress01,
            JobVec2 position,
            float radius,
            string typeId,
            float workAmount,
            OwnerKind ownerKind,
            long ownerId,
            string stationId,
            string[] requiredItems = null)
        {
            Id = id;
            State = state;
            Progress01 = progress01;
            Position = position;
            Radius = radius;
            TypeId = typeId;
            WorkAmount = workAmount;
            OwnerKind = ownerKind;
            OwnerId = ownerId;
            StationId = stationId;
            RequiredItems = requiredItems;
        }
    }
}
