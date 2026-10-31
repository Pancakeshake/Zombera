// PORT (Crafting): PLAN §6.6 registers a completed station with Crafting's StationRegistry, bumps its
// tier on upgrade and unregisters it on destroy. That registry does not exist in this tree, so the
// construction host calls this one-line seam instead; B3+ supplies the real implementation through
// ConstructionWorkHost.SetStationPort. Until then the null port is a no-op and the piece is still a
// valid, completed structure.
using Zombera.Building;

namespace Zombera.World.Building.Construction
{
    /// <summary>Station registration seam awaited from Crafting's <c>StationRegistry</c>.</summary>
    public interface IStructureStationPort
    {
        /// <summary>On complete: register(stationId, stationTypeId, tier, position, ownerBaseId | none).</summary>
        void Register(StructureRecord record, BuildPieceDef def);

        /// <summary>On upgrade: set the registered station's tier.</summary>
        void SetTier(StructureRecord record);

        /// <summary>On destroy / tile unload: unregister the station.</summary>
        void Unregister(StructureRecord record);
    }

    /// <summary>No-op station port used until Crafting's registry is in the tree.</summary>
    public sealed class NullStructureStationPort : IStructureStationPort
    {
        public static readonly NullStructureStationPort Instance = new();

        private NullStructureStationPort()
        {
        }

        public void Register(StructureRecord record, BuildPieceDef def)
        {
        }

        public void SetTier(StructureRecord record)
        {
        }

        public void Unregister(StructureRecord record)
        {
        }
    }
}
