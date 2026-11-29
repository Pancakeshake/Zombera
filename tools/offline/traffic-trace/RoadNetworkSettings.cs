namespace Zombera.World.Roads
{
    // The offline host reads the graph from JSON. These members satisfy optional Unity callers
    // in the linked road sources and are not accessed by the host.
    public sealed class RoadNetworkSettings
    {
        public float junctionStopLineOffsetMeters;
        public float ResolveWidthMeters(RoadClass roadClass) => throw new System.NotSupportedException();
    }

    public sealed class RoadNetworkRuntime
    {
        public System.Collections.Generic.List<RoadPolyline> Roads { get; }
    }
}
