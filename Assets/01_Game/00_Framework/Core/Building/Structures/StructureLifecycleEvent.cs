// Generic structure lifecycle event (B3): the plain placed/removed signal other assemblies subscribe to.
//
// NO FEATURE LOGIC LIVES HERE - no water, no power, no station rules. A subscriber decides what "placed"
// means for it; this type only reports that a record is registered as a live, complete piece (build
// completion, or a save/tile load) and that a record was deleted. Streaming a piece out is NOT a removal:
// the record survives in the tile cache. A tile that streams BACK IN registers the same record again, so
// Placed is NOT a once-per-session signal - subscribers must register by StructureId idempotently.
using System;

namespace Zombera.Building
{
    /// <summary>What happened to a structure record.</summary>
    public enum StructureLifecycleChange : byte
    {
        /// <summary>A record is live and complete again (build completion, save load, or tile re-stream).</summary>
        Placed = 0,

        /// <summary>A record was deleted (deconstruct). Streaming out is not a removal.</summary>
        Removed = 1
    }

    /// <summary>One lifecycle transition, carrying the id and the catalogue def id.</summary>
    public readonly struct StructureLifecycleEvent
    {
        public readonly StructureId StructureId;
        public readonly string DefId;
        public readonly StructureLifecycleChange Change;

        public StructureLifecycleEvent(StructureId structureId, string defId, StructureLifecycleChange change)
        {
            if (string.IsNullOrEmpty(defId))
            {
                throw new ArgumentException("A lifecycle event needs a def id.", nameof(defId));
            }

            StructureId = structureId;
            DefId = defId;
            Change = change;
        }

        /// <summary>The raw id, for hosts and save code that work in longs.</summary>
        public long StructureIdValue => StructureId.Value;

        public bool IsPlaced => Change == StructureLifecycleChange.Placed;

        public bool IsRemoved => Change == StructureLifecycleChange.Removed;

        public override string ToString() => Change + " " + DefId + "#" + StructureId.Value;
    }

    /// <summary>
    ///     The static publisher. Hosts call <see cref="RaisePlaced"/> / <see cref="RaiseRemoved"/>; other
    ///     assemblies subscribe to <see cref="Changed"/>. Subscribers own their own subscription - nothing
    ///     here clears the event between sessions.
    /// </summary>
    public static class StructureLifecycle
    {
        /// <summary>
        ///     Raised for every placed/removed transition. Placed REPEATS when a tile streams back in: the
        ///     same <see cref="StructureId"/> is registered again. Subscribe once for the lifetime you need
        ///     and keep your own registration keyed by <see cref="StructureLifecycleEvent.StructureIdValue"/>
        ///     idempotent; do not treat Placed as a once-per-session edge.
        /// </summary>
        public static event Action<StructureLifecycleEvent> Changed;

        public static void RaisePlaced(StructureId structureId, string defId) =>
            Raise(new StructureLifecycleEvent(structureId, defId, StructureLifecycleChange.Placed));

        public static void RaiseRemoved(StructureId structureId, string defId) =>
            Raise(new StructureLifecycleEvent(structureId, defId, StructureLifecycleChange.Removed));

        public static void Raise(in StructureLifecycleEvent lifecycleEvent) =>
            Changed?.Invoke(lifecycleEvent);
    }
}
