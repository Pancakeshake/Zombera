// Scavenge job spec shape: the container id travels in StationId (Inventory's ids are strings), so a
// save/restore keeps it without touching the job schema.
using JobOwnerKind = Zombera.Jobs.OwnerKind;

namespace Zombera.Jobs.Handlers
{
    public static class ScavengeJobArgs
    {
        public const string LootTypeId = "loot";
        public const string SearchTypeId = "search";
        public const string ColumnId = JobColumns.Scavenge;
        public const string SkillKey = "scavenging";

        // Board work for a search: the search duration is scaled to finish at this Progress01.
        public const float DisplayWorkMinutes = 2f;
        public const float ArrivalRadius = 1.5f;

        public static JobSpec CreateJob(
            string typeId,
            string containerId,
            JobVec2 position,
            float radius,
            long containerInstanceId,
            int priorityBias)
        {
            return new JobSpec
            {
                TypeId = string.IsNullOrEmpty(typeId) ? LootTypeId : typeId,
                ColumnId = ColumnId,
                Position = position,
                Radius = radius > 0f ? radius : ArrivalRadius,
                WorkAmount = DisplayWorkMinutes,
                SkillKey = SkillKey,
                StationId = containerId ?? string.Empty,
                OwnerKind = (byte)JobOwnerKind.Container,
                OwnerId = containerInstanceId,
                MaxWorkers = 1,
                Noise = NoiseClass.Normal,
                Outdoor = true,
                Repeat = false,
                HandlerAwardsXp = false,
                PriorityBias = priorityBias
            };
        }

        /// <summary>Stable non-zero owner id for a registry container that has no Unity instance id.</summary>
        public static long OwnerIdOf(string containerId)
        {
            if (string.IsNullOrEmpty(containerId))
            {
                return 1L;
            }

            unchecked
            {
                var hash = 1469598103934665603UL;
                for (var i = 0; i < containerId.Length; i++)
                {
                    hash ^= containerId[i];
                    hash *= 1099511628211UL;
                }

                var id = (long)(hash & 0x7FFFFFFFFFFFFFFFL);
                return id == 0L ? 1L : id;
            }
        }

        public static bool TryGetContainerId(in JobView job, out string containerId)
        {
            if (!string.IsNullOrEmpty(job.StationId))
            {
                containerId = job.StationId;
                return true;
            }

            var fields = job.RequiredItems;
            if (fields != null && fields.Length > 0 && !string.IsNullOrEmpty(fields[0]))
            {
                containerId = fields[0];
                return true;
            }

            containerId = null;
            return false;
        }
    }
}
