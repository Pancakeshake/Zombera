// FindNearbyEnemies / FindNearbyAllies filter inside the grid walk now. These pin the result, order
// included, to the old collect-then-RemoveAt filter over a mixed-role population spread across cells.
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Factions;
using Zombera.Systems;

namespace Zombera.Tests.StealthHost
{
    [TestFixture]
    public sealed class UnitManagerNearbyFilterTests
    {
        private static readonly UnitRole[] Roles =
        {
            UnitRole.Player, UnitRole.SquadMember, UnitRole.Survivor, UnitRole.Enemy, UnitRole.Zombie, UnitRole.Bandit
        };

        private readonly List<GameObject> _objects = new();
        private readonly List<Unit> _units = new();
        private UnitManager _manager;

        [SetUp]
        public void SetUp()
        {
            var managerObject = new GameObject("UnitManagerNearbyFilterTests");
            _objects.Add(managerObject);
            _manager = managerObject.AddComponent<UnitManager>();

            for (var i = 0; i < 49; i++)
            {
                var go = new GameObject("Unit" + i);
                _objects.Add(go);
                go.transform.position = new Vector3((i % 7) * 4f, 0f, (i / 7) * 4f);
                var unit = go.AddComponent<Unit>();
                unit.SetRole(Roles[i % Roles.Length]);
                _manager.RegisterUnit(unit);
                _units.Add(unit);
            }
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var go in _objects) Object.DestroyImmediate(go);
            _objects.Clear();
            _units.Clear();
        }

        [TestCase(5f)]
        [TestCase(25f)]
        public void EnemiesMatchTheOldRemoveAtFilter(float radius)
        {
            var found = 0;
            foreach (var source in _units)
            {
                var expected = OldFilter(source, radius, hostile: true);
                var actual = _manager.FindNearbyEnemies(source, radius, new List<Unit>());
                CollectionAssert.AreEqual(expected, actual);
                found += actual.Count;
            }

            Assert.That(found, Is.GreaterThan(0), "the population must contain hostile pairs");
        }

        [TestCase(5f)]
        [TestCase(25f)]
        public void AlliesMatchTheOldRemoveAtFilter(float radius)
        {
            var found = 0;
            foreach (var source in _units)
            {
                var expected = OldFilter(source, radius, hostile: false);
                var actual = _manager.FindNearbyAllies(source, radius, new List<Unit>());
                CollectionAssert.AreEqual(expected, actual);
                found += actual.Count;
            }

            Assert.That(found, Is.GreaterThan(0), "the population must contain allied pairs");
        }

        [Test]
        public void NullSourceClearsAndReusesTheBuffer()
        {
            var buffer = new List<Unit> { _units[0] };
            Assert.That(_manager.FindNearbyEnemies(null, 50f, buffer), Is.SameAs(buffer).And.Empty);
            buffer.Add(_units[0]);
            Assert.That(_manager.FindNearbyAllies(null, 50f, buffer), Is.SameAs(buffer).And.Empty);
        }

        // The pre-fix body of FindNearbyEnemies / FindNearbyAllies, verbatim apart from the hostile switch.
        private List<Unit> OldFilter(Unit source, float radius, bool hostile)
        {
            var nearby = _manager.FindNearbyUnits(source.transform.position, radius, new List<Unit>());
            for (var i = nearby.Count - 1; i >= 0; i--)
            {
                var candidate = nearby[i];
                if (candidate == null || candidate == source || FactionManager.AreUnitsHostile(source, candidate) != hostile)
                    nearby.RemoveAt(i);
            }

            return nearby;
        }
    }
}
