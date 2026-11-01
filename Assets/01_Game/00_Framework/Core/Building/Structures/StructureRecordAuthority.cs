// StructureRecordAuthority.cs
// Scope: how the construction host reconciles its own record table with the save cache's record
// instances after a save/load (or any route that replaces the cache's instances).
//
// READ AND WRITE ARE DIFFERENT QUESTIONS.
//   Resolve  - the cache is the load surface, so a differing cache instance WINS on read. Folding the
//              host's pre-load instance into it here would overwrite a loaded save with stale state.
//   Absorb   - a tick can still land on an old instance (ConstructionJobHandlerBase caches its
//              ActiveConstruction.Record by job id and JobBoard.Cancel does not notify the handler), so
//              the write path must fold that live job state into the cache instance and keep it.
// The cache record is what a save serialises and what the stream host re-reads.
namespace Zombera.Building
{
    /// <summary>Pure reconciliation of the host's live record with the cache tile's record.</summary>
    public static class StructureRecordAuthority
    {
        /// <summary>
        /// The instance a READ must use. A differing cache entry is authoritative because a save/load
        /// replaced it; the host's live instance is stale and must not overwrite the loaded data. A
        /// missing cache entry keeps the live instance.
        /// </summary>
        public static StructureRecord Resolve(StructureRecord live, StructureRecord cached)
        {
            return cached != null ? cached : live;
        }

        /// <summary>
        /// The instance a WRITE must keep. Folds <paramref name="live"/>'s job state into
        /// <paramref name="cached"/> and returns the cache instance. A tick can legitimately still hold a
        /// pre-reload instance, so this path must not discard its progress/consumed/state.
        /// </summary>
        public static StructureRecord Absorb(StructureRecord live, StructureRecord cached)
        {
            if (cached == null) return live;
            if (live == null || ReferenceEquals(live, cached)) return cached;

            StructureRecordMerge.CarryJobState(live, cached);
            return cached;
        }
    }
}
