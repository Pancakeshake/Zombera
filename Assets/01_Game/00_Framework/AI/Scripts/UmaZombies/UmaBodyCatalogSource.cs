// UmaBodyCatalogSource.cs
// Pure provenance of the zombie body catalogue one spawner uses. The spawner records which inputs it
// has and this resolver states the order: a serialized catalogue beats one forwarded by ZombieManager,
// which beats the catalogue loaded from Resources.

namespace Zombera.AI
{
    /// <summary>Where a <see cref="ZombieSpawner" /> got its body catalogue.</summary>
    public enum UmaBodyCatalogSource
    {
        None,
        Serialized,
        Forwarded,
        Resources
    }

    /// <summary>Precedence rule for the catalogue sources; no Unity API so it is directly testable.</summary>
    public static class UmaBodyCatalogSourceResolver
    {
        /// <summary>Selects the winning source; <paramref name="resourcesFound" /> only matters last.</summary>
        public static UmaBodyCatalogSource Resolve(bool hasSerialized, bool hasForwarded, bool resourcesFound)
        {
            if (hasSerialized) return UmaBodyCatalogSource.Serialized;
            if (hasForwarded) return UmaBodyCatalogSource.Forwarded;

            return resourcesFound ? UmaBodyCatalogSource.Resources : UmaBodyCatalogSource.None;
        }
    }
}
