using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    /// <summary>Shipped acquisition path: every anchor handle goes through <see cref="VfxService" />.</summary>
    public sealed class VfxServiceAnchorBackend : IAmbientVfxAnchorBackend
    {
        public VfxKey Key(string keyId) => VfxService.Key(keyId);

        public bool TryAcquire(
            VfxKey key,
            Vector3 position,
            Quaternion rotation,
            VfxPriority priority,
            out VfxHandle handle)
        {
            handle = VfxService.Acquire(key, position, rotation, priority);
            return handle.IsValid;
        }

        public void Release(VfxHandle handle, float fadeOutSeconds) =>
            VfxService.Release(handle, fadeOutSeconds);
    }
}
