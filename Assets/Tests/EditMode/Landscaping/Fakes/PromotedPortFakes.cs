// Extra recording ports for the L2b promoted-adapter tests. Kept apart from LandscapeFakes so the
// L2 fakes stay untouched where they already prove their own behaviour.
using System;
using Zombera.Jobs;
using Zombera.Landscaping;

namespace Zombera.Tests.Landscaping.Fakes
{
    /// <summary>The minimum live IJobWorker facts the real JobBoard needs to claim and tick.</summary>
    public sealed class TestJobWorker : IJobWorker
    {
        public TestJobWorker(long workerId, float x, float z)
        {
            WorkerId = workerId;
            SaveKey = "worker-" + workerId;
            Position = new JobVec2(x, z);
        }

        public long WorkerId { get; }
        public string SaveKey { get; }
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

    /// <summary>A lot whose owner is either the player or a third party, for the witness rule.</summary>
    public sealed class PlayerAwareLandQuery : IForeignLandQuery
    {
        public bool HasLot;
        public bool PlayerOwned;
        public float MinX;
        public float MaxX;
        public float MinZ;
        public float MaxZ;
        public long OwnerKey = 42L;

        public void SetLot(float minX, float maxX, float minZ, float maxZ, bool playerOwned)
        {
            HasLot = true;
            PlayerOwned = playerOwned;
            MinX = minX;
            MaxX = maxX;
            MinZ = minZ;
            MaxZ = maxZ;
        }

        public bool TryGetForeignOwner(float x, float z, out long ownerKey)
        {
            ownerKey = OwnerKey;
            if (!HasLot || PlayerOwned || x < MinX || x > MaxX || z < MinZ || z > MaxZ)
            {
                return false;
            }

            return true;
        }
    }

    /// <summary>Accepts a bounded total, then returns the shortfall to the handler's spill counter.</summary>
    public sealed class CappedMaterialPort : ILandscapeMaterialPort
    {
        public int Capacity;
        public int Accepted;
        public int DepositCalls;
        public int TryTakeCalls;

        public int Deposit(float siteX, float siteZ, MaterialKind kind, int units)
        {
            DepositCalls++;
            int room = Math.Max(0, Capacity - Accepted);
            int take = units < room ? units : room;
            Accepted += take;
            return take;
        }

        public bool TryTakeDirt(float siteX, float siteZ, int units)
        {
            TryTakeCalls++;
            return false;
        }
    }
}
