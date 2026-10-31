// Port seam between the Unity-free construction handlers and the running game (PLAN §6.2-§6.3, §8.2).
// The owner host implements it: record lookup, the atomic material take/refund and the completion
// effects all live behind this interface, so the handlers never touch Unity, Inventory or the scene.

namespace Zombera.Building
{
    /// <summary>
    /// Everything a construction handler needs from the host. Implementations must treat every call
    /// as a cheap in-memory operation: the board calls <c>CanStart</c> on each pick pass.
    /// </summary>
    public interface IConstructionJobContext
    {
        /// <summary>Catalogue row by def id (the record only stores the id).</summary>
        bool TryGetDef(string defId, out BuildPieceDef def);

        /// <summary>The live record for a structure; the handler writes progress/consumed back into it.</summary>
        bool TryGetRecord(long structureId, out StructureRecord record);

        /// <summary>World-space piece pose, used for the footprint-ring work point and the noise origin.</summary>
        bool TryGetWorldPose(long structureId, out Vec3 groundPosition, out float yawDegrees);

        /// <summary>Non-destructive all-or-nothing check across the builder bag and nearby storage.</summary>
        bool CanConsume(long workerId, long structureId, ItemCost[] cost);

        /// <summary>Atomic all-or-nothing take; true only when every line was removed.</summary>
        bool TryConsume(long workerId, long structureId, ItemCost[] cost);

        /// <summary>Returns refunded materials to nearby storage (builder bag last).</summary>
        bool Refund(long workerId, long structureId, ItemCost[] refund);

        /// <summary>Persists the record's progress/consumed/reserved fields.</summary>
        void StoreRecord(StructureRecord record);

        /// <summary>Applies the completed job's world effects (NavMesh, container, perception, station).</summary>
        void ApplyCompletion(StructureRecord record, ConstructionJobType jobType, long workerId);

        /// <summary>One work tick landed; the host publishes the rate-limited noise pulse.</summary>
        void OnWorkTicked(long workerId, long structureId, ConstructionJobType jobType);
    }
}
