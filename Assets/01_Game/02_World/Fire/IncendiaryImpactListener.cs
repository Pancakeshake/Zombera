// Scope: F1a world fire - the projectile impact receiver that turns an incendiary hit into a fire.
using UnityEngine;
using Zombera.Core;

namespace Zombera.World.Fire
{
    /// <summary>
    ///     Sits on an incendiary projectile prefab. The projectile's single impact funnel calls
    ///     <see cref="OnProjectileImpact" /> before it despawns, so the fire it spawns owns its own state
    ///     and never parents to the pooled projectile.
    /// </summary>
    public sealed class IncendiaryImpactListener : MonoBehaviour, IProjectileImpactListener
    {
        [SerializeField] private string _presetKey = "molotov";

        public void OnProjectileImpact(Vector3 point, Vector3 normal, GameObject owner)
        {
            var fire = FireDirector.SpawnAt(_presetKey, point, owner);

            CoreEventBus.PublishGlobal(new NoiseEvent
            {
                Position = point,
                Radius = 20f,
                NoiseType = NoiseType.Fire,
                Source = fire != null ? fire.gameObject : gameObject,
            });
        }
    }
}
