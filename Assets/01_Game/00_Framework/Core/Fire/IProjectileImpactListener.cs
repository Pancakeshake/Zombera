// Scope: F1a fire core - the impact seam a pooled projectile calls before it despawns or sticks.
// This seam names UnityEngine types, so the standalone Unity-free core test project (which links
// every file in this folder) only sees it in a Unity build.
#if UNITY_5_3_OR_NEWER
namespace Zombera.Core
{
    /// <summary>
    ///     Implemented by a component on or under a projectile prefab. Projectile.cs (owned elsewhere)
    ///     resolves it once and calls <see cref="OnProjectileImpact" /> from its single impact funnel,
    ///     before the projectile despawns or sticks, so the receiver must copy the point and own any
    ///     state it spawns.
    /// </summary>
    public interface IProjectileImpactListener
    {
        void OnProjectileImpact(UnityEngine.Vector3 point, UnityEngine.Vector3 normal, UnityEngine.GameObject owner);
    }
}
#endif
