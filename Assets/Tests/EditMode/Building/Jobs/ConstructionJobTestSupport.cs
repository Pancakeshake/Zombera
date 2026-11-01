// Fakes for the construction handler tests: a catalogue/record context and a squad worker.
// The context records every material take, refund and completion so the tests can assert the
// exactly-once rules without an inventory, a scene or a JobBoard.
using System;
using System.Collections.Generic;
using Zombera.Building;
using Zombera.Jobs;

namespace Zombera.Tests.Building
{
    internal sealed class FakeConstructionContext : IConstructionJobContext
    {
        internal readonly Dictionary<long, StructureRecord> Records = new();
        internal readonly Dictionary<string, BuildPieceDef> Defs = new(StringComparer.Ordinal);
        internal readonly List<ItemCost[]> Consumed = new();
        internal readonly List<ItemCost[]> Refunds = new();
        internal readonly List<ConstructionJobType> Completed = new();

        /// <summary>Workers whose own bag has a shortfall even when the base stock is full.</summary>
        internal readonly HashSet<long> WorkersWithoutMaterials = new();
        internal readonly List<long> ConsumeWorkerIds = new();
        internal readonly List<long> RefundWorkerIds = new();

        internal bool MaterialsAvailable = true;
        internal bool HasPose = true;
        internal Vec3 Pose = Vec3.Zero;
        internal float PoseYawDegrees { get; set; }

        internal int ConsumeCalls;
        internal int CanConsumeCalls;
        internal int RefundCalls;
        internal int TickNoiseCalls;
        internal int StoreCalls;

        internal void Add(StructureRecord record, BuildPieceDef def)
        {
            Records[record.StructureId.Value] = record;
            Defs[def.Id] = def;
        }

        public bool TryGetDef(string defId, out BuildPieceDef def) => Defs.TryGetValue(defId ?? string.Empty, out def);

        public bool TryGetRecord(long structureId, out StructureRecord record) =>
            Records.TryGetValue(structureId, out record);

        public bool TryGetWorldPose(long structureId, out Vec3 groundPosition, out float yawDegrees)
        {
            groundPosition = Pose;
            yawDegrees = PoseYawDegrees;
            return HasPose;
        }

        public bool CanConsume(long workerId, long structureId, ItemCost[] cost)
        {
            CanConsumeCalls++;
            return cost == null || cost.Length == 0 || HasMaterials(workerId);
        }

        public bool TryConsume(long workerId, long structureId, ItemCost[] cost)
        {
            ConsumeCalls++;
            ConsumeWorkerIds.Add(workerId);
            if (cost != null && cost.Length > 0 && !HasMaterials(workerId))
            {
                return false;
            }

            Consumed.Add(cost ?? Array.Empty<ItemCost>());
            return true;
        }

        public bool Refund(long workerId, long structureId, ItemCost[] refund)
        {
            RefundCalls++;
            RefundWorkerIds.Add(workerId);
            Refunds.Add(refund ?? Array.Empty<ItemCost>());
            return true;
        }

        private bool HasMaterials(long workerId) =>
            MaterialsAvailable && !WorkersWithoutMaterials.Contains(workerId);

        public void StoreRecord(StructureRecord record) => StoreCalls++;

        public void ApplyCompletion(StructureRecord record, ConstructionJobType jobType, long workerId) =>
            Completed.Add(jobType);

        public void OnWorkTicked(long workerId, long structureId, ConstructionJobType jobType) => TickNoiseCalls++;
    }

    internal sealed class FakeWorker : IJobWorker
    {
        internal FakeWorker(long workerId, JobVec2 position)
        {
            WorkerId = workerId;
            Position = position;
        }

        public long WorkerId { get; }

        public string SaveKey => "worker:" + WorkerId;

        public JobVec2 Position { get; }

        public bool IsPlayerLeader => false;

        public bool EligibleNow => true;

        public bool IsHeldForCombat => false;

        public bool IsAtWorkPoint => true;

        public bool IsSleeping => false;

        public bool IsInBed => false;

        public int LevelOf(string skillKey) => 0;

        public float BodyWorkMultiplier => 1f;

        public bool CanUseColumn(string columnId) => true;
    }

    internal static class ConstructionJobTestData
    {
        internal static StructureRecord Record(
            long structureId,
            string defId,
            byte tier,
            StructureState state,
            float hp,
            float progress = 0f,
            bool consumed = false) =>
            new(
                new StructureId(structureId),
                defId,
                tier,
                new Vec3(10f, 0f, 20f),
                0f,
                hp,
                state,
                progress,
                consumed,
                Array.Empty<ItemCost>(),
                null,
                null,
                null,
                false);

        internal static JobView Job(long jobId, long structureId, string typeId, float workAmount, JobVec2 position) =>
            new(
                new JobId(jobId),
                JobState.InProgress,
                0f,
                position,
                2.1f,
                typeId,
                workAmount,
                OwnerKind.Structure,
                structureId,
                null);
    }
}
