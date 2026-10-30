// Persisted raid/siege state per base (PLAN §8.4).
namespace Zombera.Building
{
    /// <summary>
    /// One base's raid and siege state. Raid reservations stay with Population Sim; this record
    /// stores only the active raid id and the cooldown.
    /// </summary>
    public sealed class BaseRecord
    {
        public BaseId BaseId { get; set; }

        /// <summary>World position of the claim flag.</summary>
        public Vec3 ClaimPosition { get; set; }

        /// <summary>Claim radius; 25 m by default (PLAN §8.4).</summary>
        public float ClaimedRadius { get; set; }

        /// <summary>Absolute hour: <c>(day - 1) * 24 + hour</c>.</summary>
        public int LastEvaluatedGameHour { get; set; }

        /// <summary>Noise heat after decay.</summary>
        public float Heat { get; set; }

        /// <summary>Active raid id, 0 = none.</summary>
        public long ActiveRaidId { get; set; }

        /// <summary>Absolute hour before which no new raid may launch.</summary>
        public int RaidCooldownUntilGameHour { get; set; }

        public BaseRecord()
        {
            ClaimedRadius = StructureTuning.BaseClaimRadiusMeters;
        }

        public BaseRecord(BaseId baseId, Vec3 claimPosition)
        {
            BaseId = baseId;
            ClaimPosition = claimPosition;
            ClaimedRadius = StructureTuning.BaseClaimRadiusMeters;
        }

        public BaseRecord(
            BaseId baseId,
            Vec3 claimPosition,
            float claimedRadius,
            int lastEvaluatedGameHour,
            float heat,
            long activeRaidId,
            int raidCooldownUntilGameHour)
        {
            BaseId = baseId;
            ClaimPosition = claimPosition;
            ClaimedRadius = claimedRadius;
            LastEvaluatedGameHour = lastEvaluatedGameHour;
            Heat = heat;
            ActiveRaidId = activeRaidId;
            RaidCooldownUntilGameHour = raidCooldownUntilGameHour;
        }
    }
}
