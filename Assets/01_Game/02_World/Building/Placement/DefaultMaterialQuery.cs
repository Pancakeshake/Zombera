// IMaterialQuery default: says YES to every cost until Inventory is live (PLAN §5.3 #9 is a port).
using Zombera.Building;

namespace Zombera.World.Placement
{
    /// <summary>
    /// The default material port for B2a. It answers <see cref="Has"/> with <c>true</c> for every cost
    /// because Inventory storage (builder bag + <c>BaseStorageNetwork.StoresNear</c>) is NOT implemented
    /// yet - the B2a brief says so explicitly. Replace it, never edit the validator, once Inventory I0-I3
    /// has landed; the reason code <see cref="PlacementReason.NoMaterials"/> stays reachable then.
    /// </summary>
    public sealed class DefaultMaterialQuery : IMaterialQuery
    {
        /// <summary>Always true: no inventory exists to say otherwise in B2a.</summary>
        public bool Has(ItemCost[] cost) => true;
    }
}
