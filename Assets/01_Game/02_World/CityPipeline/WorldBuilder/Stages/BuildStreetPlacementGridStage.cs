using System.Collections;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>
    ///     Rasterises the layered street-placement grid once per city hub. Wraps
    ///     <see cref="CityPrefabRoadNetworkBuilder.BuildStreetPlacementGrid" />, which logs the cell
    ///     count, retained/dense MB and raster milliseconds the same way the road cache does.
    /// </summary>
    public sealed class BuildStreetPlacementGridStage : WorldBuildStageBase
    {
        public BuildStreetPlacementGridStage() : base(WorldBuildStageId.BuildStreetPlacementGrid)
        {
        }

        public override IEnumerator Execute(WorldBuildContext context) =>
            CityBuilderStageUtility.RunSync(context, Descriptor.Id, b => b.BuildStreetPlacementGrid());
    }
}
