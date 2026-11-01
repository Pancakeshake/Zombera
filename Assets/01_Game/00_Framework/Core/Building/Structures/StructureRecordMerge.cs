// Save-time merge rule: a live PlayerStructure marker carries identity/pose but not the job state
// (state/progress/consumed), which lives on the tile-cache StructureRecord. The save provider used to
// write every live marker as Complete, turning a half-built site into a free finished piece. This rule
// copies only the durable job fields from the cached record, so the live pose/health still wins.
namespace Zombera.Building
{
    /// <summary>Pure copy rule used by the save provider when a live marker is re-serialized.</summary>
    public static class StructureRecordMerge
    {
        /// <summary>
        /// Copies the cached record's job state onto <paramref name="live"/>. A null cache entry is a
        /// no-op: a marker the cache never saw keeps whatever the caller built (today, Complete).
        /// A cached Broken piece stays Broken; a save must never revive it as Complete.
        /// </summary>
        public static void CarryJobState(StructureRecord cached, StructureRecord live)
        {
            if (cached == null || live == null)
            {
                return;
            }

            live.State = cached.State;
            live.Progress = cached.Progress;
            live.Consumed = cached.Consumed;
            live.ReservedMaterials = cached.ReservedMaterials;
            live.ContainerId = cached.ContainerId;
            live.StationId = cached.StationId;
            live.Opened = cached.Opened;
        }
    }
}
