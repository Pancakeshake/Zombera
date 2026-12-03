// Mounted vehicles use the actual body dimensions and open/closed sectional leaves at garage thresholds.
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotMountedDrivingController
    {
        private GodotWalkableSurfaceSampler _garageSampler;

        private bool ResolveGarageAperture(int building, ref float x, ref float z, float prevX, float prevZ,
            ref float nx, ref float nz, ref bool hit)
        {
            if (_isHorse || _garageSampler == null) return false;
            var size = _cachedVehicleLocalAabb.Size;
            if (!_garageSampler.TryGarageCollision(building, new(x,z), _yawRad, size, out var blocked)) return false;
            if (!blocked) return true;
            var normal = new Vector2(prevX-x,prevZ-z).Normalized();
            nx += normal.X; nz += normal.Y; x = prevX; z = prevZ; hit = true;
            return true;
        }
    }
}
