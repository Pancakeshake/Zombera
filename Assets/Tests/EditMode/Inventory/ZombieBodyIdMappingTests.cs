using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.AI;
using Zombera.World.Crowd;
using Zombera.World.Population;

namespace Zombera.Tests.Inventory
{
    /// <summary>
    ///     Guards the real baked catalogs: every civilian prefab id (the crowd catalog's <c>BodyIdAt</c>,
    ///     i.e. the prefab name "Civilian_&lt;race&gt;_&lt;seed&gt;") must map to a body id the zombie catalog
    ///     actually stores ("&lt;race&gt;_&lt;seed&gt;"). Unity-only: it loads the two Resources assets, so the
    ///     offline population harness never compiles this file. Not run in this task.
    /// </summary>
    [TestFixture]
    public sealed class ZombieBodyIdMappingTests
    {
        [Test]
        public void EveryCivilianBodyIdMapsToAZombieCatalogBodyId()
        {
            var civilians = CivilianCrowdCatalog.LoadFromResources();
            Assert.That(civilians, Is.Not.Null,
                "Resources/" + CivilianCrowdCatalog.ResourcesPath + " must load.");
            Assert.That(civilians.Count, Is.GreaterThan(0), "the civilian crowd catalog must not be empty.");

            var zombies = Resources.Load<UmaZombieBodyCatalog>(UmaZombieBodyCatalog.ResourcesName);
            Assert.That(zombies, Is.Not.Null,
                "Resources/" + UmaZombieBodyCatalog.ResourcesName + " must load.");
            Assert.That(zombies.Entries.Count, Is.GreaterThan(0), "the zombie body catalog must not be empty.");

            // ZombieBodySelector.FindBodyId compares ids ordinal-ignore-case, so the guard uses the same rule.
            var zombieIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < zombies.Entries.Count; i++)
            {
                var entry = zombies.Entries[i];
                if (entry != null && !string.IsNullOrEmpty(entry.bodyId)) zombieIds.Add(entry.bodyId);
            }

            Assert.That(zombieIds.Count, Is.GreaterThan(0), "at least one zombie entry must carry a body id.");

            var unmapped = new List<string>();
            for (var i = 0; i < civilians.Count; i++)
            {
                var civilianId = civilians.BodyIdAt(i);
                var zombieId = PopulationBodyIds.ToZombieBodyId(civilianId);
                if (zombieId != null && zombieIds.Contains(zombieId)) continue;

                unmapped.Add(civilianId + " -> " + (zombieId ?? "<null>"));
            }

            Assert.That(unmapped, Is.Empty,
                "civilian body ids with no zombie catalog match: " + string.Join(", ", unmapped));
        }
    }
}
