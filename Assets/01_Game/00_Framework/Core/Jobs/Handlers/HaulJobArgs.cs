// The haul job's parameter bag: JobSpec.RequiredItems carries defId, quantity, source key,
// destination key and filter tag so the spec survives a save/restore unchanged.
using System;
using System.Globalization;
using JobOwnerKind = Zombera.Jobs.OwnerKind;

namespace Zombera.Jobs.Handlers
{
    public readonly struct HaulArgs
    {
        public HaulArgs(string defId, int quantity, string sourceKey, string destinationKey, string filterTag)
        {
            DefId = defId;
            Quantity = quantity;
            SourceKey = sourceKey;
            DestinationKey = destinationKey;
            FilterTag = filterTag;
        }

        public string DefId { get; }
        public int Quantity { get; }
        public string SourceKey { get; }
        public string DestinationKey { get; }
        public string FilterTag { get; }
    }

    public static class HaulJobArgs
    {
        public const string TypeId = "haul";
        public const string ColumnId = JobColumns.Haul;
        public const string SkillKey = "strength";

        // Two handling legs per trip (load at the source, unload at the destination), one game-minute each.
        public const float TripWorkMinutes = 2f;

        // Empty source/destination keys mean "resolve it" (source: at the job; destination: from the source).
        public const string AnyStore = "";

        private const int DefIndex = 0;
        private const int QuantityIndex = 1;
        private const int SourceIndex = 2;
        private const int DestinationIndex = 3;
        private const int FilterIndex = 4;

        public static JobSpec CreateJob(
            string defId,
            int quantity,
            JobVec2 position,
            float radius,
            string sourceKey,
            string destinationKey,
            string filterTag,
            int maxWorkers,
            int priorityBias)
        {
            return new JobSpec
            {
                TypeId = TypeId,
                ColumnId = ColumnId,
                Position = position,
                Radius = radius > 0f ? radius : 1.5f,
                WorkAmount = TripWorkMinutes,
                SkillKey = SkillKey,
                RequiredItems = Encode(defId, quantity, sourceKey, destinationKey, filterTag),
                OwnerKind = (byte)JobOwnerKind.Board,
                OwnerId = 0L,
                MaxWorkers = maxWorkers < 1 ? 1 : (maxWorkers > 8 ? 8 : maxWorkers),
                Noise = NoiseClass.Normal,
                Outdoor = true,
                Repeat = false,
                HandlerAwardsXp = false,
                PriorityBias = priorityBias
            };
        }

        public static string[] Encode(
            string defId,
            int quantity,
            string sourceKey,
            string destinationKey,
            string filterTag)
        {
            return new[]
            {
                defId ?? string.Empty,
                quantity.ToString(CultureInfo.InvariantCulture),
                sourceKey ?? string.Empty,
                destinationKey ?? string.Empty,
                filterTag ?? string.Empty
            };
        }

        public static bool TryRead(in JobView job, out HaulArgs args)
        {
            args = default;
            var fields = job.RequiredItems;
            if (fields == null || fields.Length <= FilterIndex || string.IsNullOrEmpty(fields[DefIndex]))
            {
                return false;
            }

            if (!int.TryParse(fields[QuantityIndex], NumberStyles.Integer, CultureInfo.InvariantCulture, out var quantity) ||
                quantity <= 0)
            {
                return false;
            }

            args = new HaulArgs(fields[DefIndex], quantity, fields[SourceIndex] ?? string.Empty,
                fields[DestinationIndex] ?? string.Empty, fields[FilterIndex] ?? string.Empty);
            return true;
        }
    }
}
