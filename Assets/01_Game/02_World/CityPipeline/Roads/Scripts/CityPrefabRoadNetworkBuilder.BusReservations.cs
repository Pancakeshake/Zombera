using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    // A pipeline-scoped filter for late city content placement.
    public sealed partial class CityPrefabRoadNetworkBuilder
    {
        internal RegionalBusReservations BusReservations { get; set; }
    }
}
