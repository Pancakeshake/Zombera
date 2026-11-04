// Shared doubles for the offline farm job tests: a worker, in-memory stores, a posting port and a clock.
using System;
using System.Collections.Generic;
using System.Globalization;
using Zombera.Farming;
using Zombera.Jobs;

namespace Zombera.Tests.EditMode.Farming
{
    internal sealed class FarmWorker : IJobWorker
    {
        private readonly Dictionary<string, int> _levels = new Dictionary<string, int>(StringComparer.Ordinal);

        public FarmWorker(long workerId, string saveKey)
        {
            WorkerId = workerId;
            SaveKey = saveKey ?? string.Empty;
        }

        public long WorkerId { get; }

        public string SaveKey { get; }

        public JobVec2 Position { get; set; }

        public bool IsPlayerLeader { get; set; }

        public bool EligibleNow { get; set; } = true;

        public bool IsHeldForCombat { get; set; }

        public bool IsAtWorkPoint { get; set; }

        public bool IsSleeping { get; set; }

        public bool IsInBed { get; set; }

        public float BodyWorkMultiplier => 1f;

        public FarmWorker WithLevel(string skillKey, int level)
        {
            _levels[skillKey] = level;
            return this;
        }

        public int LevelOf(string skillKey)
        {
            int level;
            return !string.IsNullOrEmpty(skillKey) && _levels.TryGetValue(skillKey, out level) ? level : 0;
        }

        public bool CanUseColumn(string columnId)
        {
            return true;
        }
    }

    internal sealed class MemoryFarmStores : IFarmStores
    {
        private readonly Dictionary<string, int> _counts = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly HashSet<string> _unknown = new HashSet<string>(StringComparer.Ordinal);

        public bool RefuseAdds;

        public bool RefuseTakes;

        public void MarkUnknown(string itemId)
        {
            _unknown.Add(itemId);
        }

        public bool IsKnownItem(string itemId)
        {
            return !string.IsNullOrEmpty(itemId) && !_unknown.Contains(itemId);
        }

        public void Set(string itemId, int qty)
        {
            if (qty <= 0)
            {
                _counts.Remove(itemId);
                return;
            }

            _counts[itemId] = qty;
        }

        public int Count(string itemId)
        {
            int qty;
            return !string.IsNullOrEmpty(itemId) && _counts.TryGetValue(itemId, out qty) ? qty : 0;
        }

        public bool CanTake(string itemId, int qty)
        {
            return !RefuseTakes && qty > 0 && Count(itemId) >= qty;
        }

        public bool TryTake(string itemId, int qty)
        {
            if (!CanTake(itemId, qty))
            {
                return false;
            }

            var remaining = Count(itemId) - qty;
            Set(itemId, remaining);
            return true;
        }

        public bool TryAdd(string itemId, int qty)
        {
            if (RefuseAdds || qty <= 0 || string.IsNullOrEmpty(itemId))
            {
                return false;
            }

            _counts[itemId] = Count(itemId) + qty;
            return true;
        }
    }

    internal readonly struct FarmPost
    {
        public FarmPost(long plotId, string typeId, float workMinutes)
        {
            PlotId = plotId;
            TypeId = typeId;
            WorkMinutes = workMinutes;
        }

        public long PlotId { get; }

        public string TypeId { get; }

        public float WorkMinutes { get; }
    }

    internal sealed class RecordingFarmPosting : IFarmJobPosting
    {
        private readonly HashSet<string> _open = new HashSet<string>(StringComparer.Ordinal);

        public readonly List<FarmPost> Posts = new List<FarmPost>();

        public bool HasOpenJob(long plotId, string typeId)
        {
            return _open.Contains(Key(plotId, typeId));
        }

        public void Post(long plotId, string typeId, float workMinutes)
        {
            _open.Add(Key(plotId, typeId));
            Posts.Add(new FarmPost(plotId, typeId, workMinutes));
        }

        public void Close(long plotId, string typeId)
        {
            _open.Remove(Key(plotId, typeId));
        }

        public int CountOf(long plotId, string typeId)
        {
            var count = 0;
            for (var i = 0; i < Posts.Count; i++)
            {
                if (Posts[i].PlotId == plotId && Posts[i].TypeId == typeId)
                {
                    count++;
                }
            }

            return count;
        }

        private static string Key(long plotId, string typeId)
        {
            return plotId.ToString(CultureInfo.InvariantCulture) + "|" + typeId;
        }
    }

    internal sealed class FarmClock
    {
        public double Hours;

        public double Now()
        {
            return Hours;
        }
    }

    internal static class FarmJobTestKit
    {
        public static JobPolicyContext Context()
        {
            return new JobPolicyContext
            {
                Hour = 12f,
                IsNight = false,
                Posture = ThreatPosture.Calm
            };
        }

        public static List<IJobWorker> Roster(params IJobWorker[] workers)
        {
            return new List<IJobWorker>(workers);
        }

        // The Farm column lands with Squad Jobs; the board only needs a live column to schedule against here.
        public static JobSpec PlotJob(string typeId, long ownerId, float workAmount, string skillKey)
        {
            return new JobSpec
            {
                TypeId = typeId,
                ColumnId = JobColumns.Construct,
                Position = new JobVec2(0f, 0f),
                Radius = 2f,
                WorkAmount = workAmount,
                SkillKey = skillKey,
                MaxWorkers = 1,
                Noise = NoiseClass.Quiet,
                OwnerKind = (byte)OwnerKind.Structure,
                OwnerId = ownerId
            };
        }

        public static JobSpec ItemJob(string typeId, long ownerId, float workAmount, string skillKey, string[] requiredItems)
        {
            var spec = PlotJob(typeId, ownerId, workAmount, skillKey);
            spec.RequiredItems = requiredItems;
            return spec;
        }

        public static void GrantColumn(JobBoard board, IJobWorker worker)
        {
            var profile = board.Profiles.GetOrCreate(worker.WorkerId, worker.SaveKey);
            profile.SetByPlayer(JobColumns.ConstructIndex, 2);
            board.NotifyProfileChanged(worker.WorkerId);
        }

        public static void Claim(JobBoard board, IJobWorker worker)
        {
            var context = Context();
            if (!board.TryClaimNext(worker, in context, out _))
            {
                throw new InvalidOperationException("The test worker could not claim a farm job.");
            }
        }

        public static CropDef Crop(CropCatalog catalog, string cropId)
        {
            CropDef def;
            if (!catalog.TryGet(cropId, out def))
            {
                throw new InvalidOperationException("Missing crop " + cropId);
            }

            return def;
        }
    }
}
