// Tuning constants for the structure layer (PLAN §5.2, §6.1, §8.4).
namespace Zombera.Building
{
    /// <summary>Numbers the structure layer owns; logic reads these instead of literals.</summary>
    public static class StructureTuning
    {
        /// <summary>Claim radius of a base around its claim flag (PLAN §5.2 / §8.4).</summary>
        public const float BaseClaimRadiusMeters = 25f;

        /// <summary>Workers an upgrade job may use: min(2, def.MaxWorkers) (PLAN §6.1).</summary>
        public const int UpgradeMaxWorkers = 2;

        /// <summary>Workers a deconstruct job may use (PLAN §6.1).</summary>
        public const int DeconstructMaxWorkers = 2;

        /// <summary>Upper bound accepted by the tile serializer for list lengths (corrupt-file guard).</summary>
        public const int MaxRecordsPerTile = 100000;
    }
}
