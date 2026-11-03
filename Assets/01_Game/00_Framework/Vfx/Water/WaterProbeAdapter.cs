using UnityEngine;
using Zombera.World.Ocean;

namespace Zombera.Vfx.Runtime
{
    /// <summary>Bridges the project water query registry to the Core probe seam.</summary>
    public sealed class WaterProbeAdapter : IVfxWaterProbe
    {
        public bool TrySample(Vector3 point, out float surfaceHeight, out float depth)
        {
            surfaceHeight = 0f;
            depth = 0f;

            var query = WorldWaterQueryRegistry.ResolveActive();
            if (query == null || !query.IsReady) return false;
            if (!query.TrySample(point, out var sample)) return false;

            surfaceHeight = sample.SurfacePoint.y;
            depth = sample.SubmersionDepth;
            return true;
        }
    }
}
