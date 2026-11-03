// Scope: F1a world fire port - the VFX foundation seam, reached through FirePorts until its adapter lands.
using UnityEngine;
using Zombera.Fire;

namespace Zombera.World.Fire
{
    /// <summary>
    ///     Long-lived handle contract for one fire visual. The owner of the visual pool hides its
    ///     variant sets and distance LOD behind <see cref="Acquire" /> / <see cref="Release" />; a zero
    ///     handle always means "no visual right now".
    /// </summary>
    public interface IFireVisualPort
    {
        int Acquire(FireTier tier, Vector3 pos, Quaternion rot, FireVisualPriority priority);

        void Move(int h, Vector3 pos, Quaternion rot);

        void SetIntensity(int h, float intensity01);

        void Release(int h, float fadeSeconds);

        bool IsVisible(int h);
    }
}
