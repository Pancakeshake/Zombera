using UnityEngine;

namespace Zombera.Vfx
{
    /// <summary>Read-only water question used by the surface resolver. Implemented by the water adapter.</summary>
    public interface IVfxWaterProbe
    {
        /// <summary>
        ///     True when a water body covers the point. <paramref name="surfaceHeight" /> is the displaced
        ///     surface and <paramref name="depth" /> is how far the point lies below it.
        /// </summary>
        bool TrySample(Vector3 point, out float surfaceHeight, out float depth);
    }
}
