using UnityEngine;

namespace Zombera.Vfx
{
    /// <summary>Allocation-free footstep hook implemented by the VFX director.</summary>
    public interface IFootstepListener
    {
        /// <summary><paramref name="ground" /> may be null when the caller only knows a point.</summary>
        void OnFootstep(Vector3 position, Collider ground, bool zombie);
    }
}
