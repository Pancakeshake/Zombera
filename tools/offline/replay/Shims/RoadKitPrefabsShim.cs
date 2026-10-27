// The real JunctionRegistry.Detect only needs one constant from RoadKitPrefabs, whose real file pulls in
// UnityEditor. This shim supplies just the junction footprint so the replay can call the real detector.
namespace Zombera.World.Roads
{
    internal static class RoadKitPrefabs
    {
        public const float JunctionFootprintMeters = 14f;
    }
}
