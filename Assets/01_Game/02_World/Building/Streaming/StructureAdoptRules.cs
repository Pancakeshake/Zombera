// StructureAdoptRules.cs
// Scope: the Unity-free decision table for adopting an already-instantiated piece into the tile stream host.
// The host owns the engine work (reparenting, tile root, marker/gate lookup, footprint, break subscription);
// only the rules that can be checked without a scene live here, so they can be tested offline.
//
// Idempotency is by StructureId: a second adoption of the same id is "already adopted", never a duplicate.
using System;
using Zombera.Building;

namespace Zombera.World.Building.Streaming
{
    /// <summary>What the stream host should do with a piece handed to it by the placement commit.</summary>
    public enum StructureAdoptOutcome
    {
        Adopt = 0,
        NoRecord = 1,
        Ghost = 2,
        NoStructureId = 3,
        NoRoot = 4,
        AlreadyAdopted = 5
    }

    /// <summary>The pure part of adoption: eligibility and the HP write-back claim.</summary>
    public static class StructureAdoptRules
    {
        /// <summary>
        ///     Decides whether a piece can be adopted. A ghost row is never instantiated, an id-less record
        ///     cannot be tracked, and an id already in the host's table must not be adopted twice.
        /// </summary>
        public static StructureAdoptOutcome Decide(StructureRecord record, bool hasRoot, bool alreadyAdopted)
        {
            if (record == null) return StructureAdoptOutcome.NoRecord;
            if (record.State == StructureState.Ghost) return StructureAdoptOutcome.Ghost;
            if (record.StructureId.Value == 0L) return StructureAdoptOutcome.NoStructureId;
            if (alreadyAdopted) return StructureAdoptOutcome.AlreadyAdopted;
            if (!hasRoot) return StructureAdoptOutcome.NoRoot;
            return StructureAdoptOutcome.Adopt;
        }

        /// <summary>
        ///     True only when the live health really carries the record's saved value, so a later tile
        ///     write-back cannot replace good saved HP with a prefab default. A non-positive record is
        ///     never claimed: the write-back would turn it into 0 / Broken without evidence.
        /// </summary>
        public static bool HpMatchesRecord(float currentHp, float recordHp)
        {
            if (recordHp <= 0.01f) return false;
            return Math.Abs(currentHp - recordHp) <= 0.01f;
        }
    }
}
