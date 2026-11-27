namespace Zombera.World.CityPipeline.WorldBuilder.State
{
    // Queries the live trading post without handing out mutable canonical state.
    public sealed partial class WorldStateManager
    {
        public bool TryCopyRegionalPost(WorldEntityId id, out PoiState post)
        {
            post = null;
            if (!TryGetEntityEntry(id, WorldEntityKind.Poi, out var entry))
                return false;

            var pois = GetPartition(entry.OwnerTile)?.pois;
            if (pois == null || entry.RecordIndex < 0 || entry.RecordIndex >= pois.Count)
                return false;

            var source = pois[entry.RecordIndex];
            if (source == null || source.archetypeId != nameof(RegionalSiteKind.TradingPost))
                return false;
            post = WorldStateCloner.Clone(source);
            return true;
        }
    }
}
