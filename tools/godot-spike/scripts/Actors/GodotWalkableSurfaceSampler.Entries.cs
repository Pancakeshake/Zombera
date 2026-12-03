// Pedestrian and vehicle elevation query the profiles currently rendered by the city.
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotWalkableSurfaceSampler
    {
        internal bool TryGetEntryAccessY(float x, float z, bool vehicleOnly, out float y)
        {
            y = 0f;
            return _hostMain?.Subsystems?.WorldBuilder is ZomberaSceneBuilder world &&
                   world.BuildingKits?.TryGetEntryAccessY(x, z, vehicleOnly, out y) == true;
        }

        internal bool TryGarageCollision(int building, Godot.Vector2 position, float yaw, Godot.Vector3 size, out bool blocked)
        {
            blocked = false;
            var active = _hostMain?.EnterableBuildings?.ActiveProxies;
            if (active == null) return false;
            for (int i=0; i<active.Count; i++)
            {
                var proxy = active[i];
                if (proxy.BuildingIndex != building || proxy.Perimeter == null) continue;
                return proxy.Perimeter.TryGarageCollision(proxy,position,yaw,size.X*0.5f,size.Z*0.5f,size.Y,out blocked);
            }
            return false;
        }

        private bool TryGetOpenBayFloor(float x, float z, out float height)
        {
            height = 0f;
            var active = _hostMain?.EnterableBuildings?.ActiveProxies;
            if (active == null) return false;
            for (int i=0; i<active.Count; i++)
            {
                var proxy = active[i];
                if (proxy.Perimeter?.TryGarageFloor(proxy,new(x,z),out height) == true) return true;
            }
            return false;
        }

        internal bool IsPavedFootSupport(float x, float z, float y) =>
            TryGetEntryAccessY(x, z, false, out _) || TryGetOpenBayFloor(x, z, out _)
            || TrySampleStripTopY(x, z, 0.06f, y - 0.20f, y + 0.35f, true, out _)
            || TrySampleApronTopY(x, z, y - 0.20f, y + 0.35f, out _);

        internal float SamplePlayerGroundY(WorldTerrainSampler terrain, float x, float z) =>
            TryGetEntryAccessY(x, z, false, out float y) ? y : SampleGroundY(terrain, x, z);
    }
}
