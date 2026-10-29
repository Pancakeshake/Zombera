using Zombera.World.Crowd;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Adapts the crowd's <see cref="CivilianCrowdCatalog" /> to the pure planner's body interface. The
    ///     catalog is the same 16 pedestrian bodies the crowd spawns, so a person's deterministic body index is
    ///     also the prefab the crowd will use for its twin zombie.
    /// </summary>
    public sealed class CrowdBodyCatalog : IPopulationBodyCatalog
    {
        private readonly CivilianCrowdCatalog _catalog;

        public CrowdBodyCatalog(CivilianCrowdCatalog catalog)
        {
            _catalog = catalog;
        }

        public int Count => _catalog != null ? _catalog.Count : 0;

        public string BodyIdAt(int index)
        {
            return _catalog != null ? _catalog.BodyIdAt(index) : null;
        }

        public int IndexOfBodyId(string bodyId)
        {
            return _catalog != null ? _catalog.IndexOfBodyId(bodyId) : -1;
        }
    }
}
