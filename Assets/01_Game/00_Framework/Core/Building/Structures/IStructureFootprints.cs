// Port Landscaping reads to test structure footprints without knowing the registry (PLAN §10.2).
namespace Zombera.Building
{
    /// <summary>
    /// Read-only footprint query. <c>StructureRegistryModel</c> implements it so Landscaping can
    /// reject a dig/flatten that would overlap a live player structure.
    /// </summary>
    public interface IStructureFootprints
    {
        /// <summary>True when any registered footprint other than <paramref name="excludeId"/> overlaps.</summary>
        bool Overlaps(Footprint2D footprint, StructureId excludeId);
    }
}
