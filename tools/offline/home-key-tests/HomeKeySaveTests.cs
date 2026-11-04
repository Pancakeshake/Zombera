// Save-side rules for the key migration: the version bump, the one-time pre-migration copy and the door-record
// rebind/drop. Pure sources only; no Unity.

using NUnit.Framework;
using Zombera.Core;
using Zombera.Interiors;

namespace Zombera.SaveTests
{
    [TestFixture]
    public sealed class HomeKeySaveTests
    {
        [Test]
        public void HouseBlock_IsVersionFour_AndCarriesMigrationMarkers()
        {
            Assert.That(HouseOwnershipSaveData.CurrentVersion, Is.EqualTo(4));
            var data = new HouseOwnershipSaveData();
            Assert.That(data.version, Is.EqualTo(4));
            Assert.That(data.migratedFrom, Is.Empty);
            Assert.That(data.migratedAt, Is.Empty);
        }

        [Test]
        public void PremigrationCopy_IsMadeOnce_AndNeverClobbered()
        {
            Assert.That(PremigrationBackupRules.Decide(true, true, false),
                Is.EqualTo(PremigrationBackupAction.Copy));
            Assert.That(PremigrationBackupRules.Decide(true, true, true),
                Is.EqualTo(PremigrationBackupAction.None));
            Assert.That(PremigrationBackupRules.Decide(true, false, false),
                Is.EqualTo(PremigrationBackupAction.None));
            Assert.That(PremigrationBackupRules.Decide(false, true, false),
                Is.EqualTo(PremigrationBackupAction.None));
            Assert.That(PremigrationBackupRules.AfterCopy(false),
                Is.EqualTo(PremigrationBackupAction.RefuseWrite));
        }

        [Test]
        public void DoorRebind_MovesEveryRecord_AndIsIdempotent()
        {
            var store = new HouseDoorStateStore();
            store.SetPendingOpen("old", 1, true);
            store.SetPendingBarricaded("old", 2, true);

            store.Rebind("old", "new");
            store.Rebind("old", "new");

            store.OnHouseRegistered(5, "new");
            Assert.That(store.IsOpen(5, 1), Is.True);
            Assert.That(store.IsBarricaded(5, 2), Is.True);
        }

        [Test]
        public void DoorDrop_RemovesOnlyTheNamedRecord()
        {
            var store = new HouseDoorStateStore();
            store.SetPendingOpen("old", 1, true);
            store.SetPendingOpen("old", 4, true);

            store.Drop("old", 4);
            store.OnHouseRegistered(5, "old");

            Assert.That(store.IsOpen(5, 1), Is.True);
            Assert.That(store.IsOpen(5, 4), Is.False);
        }
    }
}
