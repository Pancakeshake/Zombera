// StructureBreakRules.cs
// Scope: the Unity-free exactly-once rules for a structure that is destroyed while its piece is live.
//
// WHY THE GUARD LIVES ON THE RECORD. StructureHealth.Die() raises Destroyed BEFORE the deferred
// Destroy(gameObject), so the stream host can react while the piece still exists. The handler can also be
// reached twice (a second Die call is suppressed by IsDestroyed, but a re-entered subscriber or a future
// damage path is not) and the NavMesh rebake must be requested once, not once per notification. The record
// is the save-cache entry: the same object the save provider serializes, so folding the transition here
// makes the guard and the persisted Broken state the same fact.
using System;

namespace Zombera.Building
{
    /// <summary>
    /// Save-state rules for a structure destroyed while it is live. Pure: no Unity types, so the
    /// exactly-once behaviour is testable without a scene.
    /// </summary>
    public static class StructureBreakRules
    {
        /// <summary>
        /// Marks <paramref name="record" /> Broken at 0 HP and returns true only on the first
        /// transition. That return value is the exactly-once guard the host uses to request a single
        /// NavMesh rebake, which is why an already-Broken record answers false.
        /// </summary>
        public static bool MarkBroken(StructureRecord record)
        {
            if (record == null || record.State == StructureState.Broken)
            {
                return false;
            }

            record.State = StructureState.Broken;
            record.Hp = 0f;
            return true;
        }

        /// <summary>
        /// Applies what is actually known when a tile streams out with no root to read: a killed piece
        /// is Broken; otherwise the record is left untouched, because it was not killed and the missing
        /// root says nothing new about it.
        /// </summary>
        public static void ApplyReleasedWithoutRoot(StructureRecord record, bool killed)
        {
            if (killed)
            {
                MarkBroken(record);
            }
        }
    }
}
