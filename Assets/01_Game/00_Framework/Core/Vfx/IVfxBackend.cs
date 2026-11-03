using UnityEngine;

namespace Zombera.Vfx
{
    /// <summary>The runtime behind <see cref="VfxService" />. One director implements the whole surface.</summary>
    public interface IVfxBackend
    {
        bool PlayImpact(in VfxImpact impact);

        bool PlayOneShot(VfxKey key, Vector3 position, Quaternion rotation, VfxPriority priority, float scale);

        VfxHandle Acquire(
            VfxKey key,
            Vector3 position,
            Quaternion rotation,
            VfxPriority priority,
            IVfxGrantListener listener);

        void Move(VfxHandle handle, Vector3 position, Quaternion rotation);

        void SetScale(VfxHandle handle, float scale);

        void SetRate(VfxHandle handle, float rate01);

        void Release(VfxHandle handle, float fadeOutSeconds);

        bool IsVisible(VfxHandle handle);

        bool RequestLight(VfxHandle handle, VfxPriority priority);

        bool HasLight(VfxHandle handle);

        VfxKey Key(string id);
    }
}
