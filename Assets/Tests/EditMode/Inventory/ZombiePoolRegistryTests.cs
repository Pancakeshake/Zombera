using NUnit.Framework;
using UnityEngine;
using Zombera.AI;
using Zombera.Systems;

namespace Zombera.Tests.Inventory
{
    /// <summary>
    ///     ZombieSpawner cannot reference ZombieManager (Zombera.AI does not reference Zombera.World), so the two
    ///     meet through the spawner's static pool-return event. This runs only in Unity; the offline population
    ///     harness does not compile either assembly.
    /// </summary>
    [TestFixture]
    public sealed class ZombiePoolRegistryTests
    {
        [Test]
        public void LiveZombieReturnedToPoolLeavesManagerActiveList()
        {
            var managerGo = new GameObject("ZombieManagerPoolTest");
            var spawnerGo = new GameObject("ZombieSpawnerPoolTest");
            var prefabGo = new GameObject("ZombiePrefabPoolTest");
            var zombieGo = new GameObject("ZombiePoolTest");
            ZombieManager manager = null;
            try
            {
                var spawner = spawnerGo.AddComponent<ZombieSpawner>();
                var prefab = prefabGo.AddComponent<ZombieController>();
                spawner.SetZombiePrefab(prefab);
                prefabGo.SetActive(false);

                manager = managerGo.AddComponent<ZombieManager>();
                manager.Initialize();

                var zombie = zombieGo.AddComponent<ZombieController>();
                manager.RegisterZombie(zombie);
                Assert.That(manager.ActiveZombieCount, Is.EqualTo(1), "the test zombie must start registered");

                spawner.ReturnToPool(zombie);

                Assert.That(manager.ActiveZombieCount, Is.Zero,
                    "a live zombie returned to the pool must leave the manager's active list");
                Assert.That(zombie.gameObject.activeSelf, Is.False);
            }
            finally
            {
                manager?.Shutdown();
                Object.DestroyImmediate(managerGo);
                Object.DestroyImmediate(spawnerGo);
                Object.DestroyImmediate(prefabGo);
                Object.DestroyImmediate(zombieGo);
            }
        }
    }
}
