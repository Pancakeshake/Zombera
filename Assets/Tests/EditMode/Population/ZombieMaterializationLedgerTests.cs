using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Zombera.Systems;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    /// <summary>O5 ledger and spawn contracts with the O6 materialization cap configured to 260.
    /// The outbreak lab's cap_core_contract gate runs the same cap and ledger assertions headless.</summary>
    [TestFixture]
    public sealed class ZombieMaterializationLedgerTests
    {
        private static readonly object Body = new();
        private int _savedCap;

        [SetUp]
        public void SetUp()
        {
            _savedCap = ZombieCap.HardCap;
            ZombieCap.Configure(260);
        }

        [TearDown]
        public void TearDown() => ZombieCap.Configure(_savedCap);

        [Test]
        public void BudgetAboveTheCapIsClampedTo260()
        {
            Assert.That(ZombieCap.ClampBudget(400), Is.EqualTo(ZombieCap.HardCap));
            Assert.That(ZombieCap.ClampBudget(-5), Is.Zero);
        }

        [Test]
        public void GrantNeverPassesTheCapOrGoesNegative()
        {
            Assert.That(ZombieCap.Grant(258, 10, 400), Is.EqualTo(2));
            Assert.That(ZombieCap.Grant(300, 1, 260), Is.Zero, "an over-full world grants nothing");
            Assert.That(ZombieCap.Grant(10, -3, 260), Is.Zero);
        }

        [Test]
        public void LastSlotIsGrantedAndTheFullCapRefuses()
        {
            var ledger = new ZombieMaterializationLedger<object>();
            Assert.That(ledger.CanMaterialize(7, 259), Is.True);
            Assert.That(ledger.CanMaterialize(7, 260), Is.False);
            Assert.That(ledger.CanMaterialize(-1, 0), Is.False, "negative ids are not people");
        }

        [Test]
        public void PersonWithALiveBodyIsRefusedASecondOne()
        {
            var ledger = new ZombieMaterializationLedger<object>();
            Assert.That(ledger.MarkLive(7, Body), Is.True);
            Assert.That(ledger.MarkLive(7, new object()), Is.False);
            Assert.That(ledger.CanMaterialize(7, 0), Is.False);
            Assert.That(ledger.Count, Is.EqualTo(1));
        }

        [Test]
        public void KillOrUnloadReleasesOnlyTheRecordedBody()
        {
            var ledger = new ZombieMaterializationLedger<object>();
            ledger.MarkLive(7, Body);
            Assert.That(ledger.Release(7, new object()), Is.False, "a recycled body must not free a newer one");
            Assert.That(ledger.Release(7, Body), Is.True);
            Assert.That(ledger.CanMaterialize(7, 0), Is.True);
            Assert.That(ledger.Release(7), Is.False);
        }

        [Test]
        public void GrantSpawnsClampsASerializedBudgetAboveTheCap()
        {
            Assert.That(GrantSpawns(maxManaged: 1000, dynamic: false, wanted: 1000), Is.EqualTo(ZombieCap.HardCap));
            Assert.That(GrantSpawns(maxManaged: 400, dynamic: true, wanted: 1000), Is.EqualTo(ZombieCap.HardCap));
            Assert.That(GrantSpawns(maxManaged: 1000, dynamic: false, wanted: 5), Is.EqualTo(5));
            Assert.That(GrantSpawns(maxManaged: 1000, dynamic: false, wanted: -1), Is.Zero);
        }

        private static int GrantSpawns(int maxManaged, bool dynamic, int wanted)
        {
            var go = new GameObject("ZombieManagerCapTest");
            try
            {
                var manager = go.AddComponent<ZombieManager>();
                var serialized = new SerializedObject(manager);
                serialized.FindProperty("maxManagedZombies").intValue = maxManaged;
                serialized.FindProperty("maxManagedZombiesHardCap").intValue = maxManaged;
                serialized.FindProperty("enableDynamicSpawnBudget").boolValue = dynamic;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                // shortcut: reflection because Zombera.World does not build offline (no UMA refs), so this assembly
                // compiles against a live snapshot without GrantSpawns; call it directly once O5 has landed.
                var grantSpawns = typeof(ZombieManager).GetMethod("GrantSpawns");
                Assert.That(grantSpawns, Is.Not.Null, "ZombieManager.GrantSpawns(int) is missing");
                return (int)grantSpawns.Invoke(manager, new object[] { wanted });
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
