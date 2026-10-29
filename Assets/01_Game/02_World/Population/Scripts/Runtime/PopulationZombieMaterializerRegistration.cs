using UnityEngine;
using Zombera.AI;

namespace Zombera.World.Population
{
    /// <summary>
    ///     STAGED adapter (tools/offline/population-apply/Runtime → A:\Zombera). It binds feat/uma-zombies'
    ///     <see cref="ZombieSpawner" /> into the population host. BeforeSceneLoad runs before
    ///     <see cref="PopulationService" />'s bootstrap poll, so the factory is in place before the first
    ///     Playing frame. Without this file the crowd materialiser keeps turned people as data.
    /// </summary>
    public static class PopulationZombieMaterializerRegistration
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            PopulationZombieMaterializerFactory.Factory = () =>
            {
                var spawner = Object.FindFirstObjectByType<ZombieSpawner>();
                return spawner != null ? new ZombiePopulationMaterializer(spawner) : null;
            };
        }
    }
}
