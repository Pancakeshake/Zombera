using System.IO;
using NUnit.Framework;
#if UNITY_5_3_OR_NEWER
using UnityEngine.TestTools;
#endif

namespace Zombera.Tests.Save
{
    /// <summary>Shutdown writes only what the player saved and the disk does not have yet.</summary>
    public sealed class SaveSystemShutdownWriteTests
    {
        private SaveFolderRig _rig;

        [SetUp]
        public void SetUp() => _rig = new SaveFolderRig();

        [TearDown]
        public void TearDown() => _rig.Dispose();

        [Test]
        public void ReadingTheSaveList_ThenShutdown_WritesNothing()
        {
            _rig.SeedOldSlot("a");
            _rig.SeedOldSlot("b");
            _rig.SeedOldSlot("c");
            var before = _rig.Snapshot();

            var system = _rig.NewInstance();
            Assert.AreEqual(3, system.GetAllSlotMetadata().Count);
            system.Shutdown();

            _rig.AssertUnchanged(before);
        }

        [Test]
        public void LoadingAnOldSlot_MigratesInMemory_ButLeavesTheFileAlone()
        {
            _rig.SeedOldSlot("old");
            var before = _rig.Snapshot();

            var system = _rig.NewInstance();
            Assert.IsTrue(system.TryLoadGameData("old", out var loaded));
            Assert.AreEqual("old current", loaded.metadata.slotName);
            system.Shutdown();

            _rig.AssertUnchanged(before);
            Assert.AreEqual(5, _rig.SaveVersionOnDisk(_rig.SavPath("old")));
        }

        [Test]
        public void SavingOneSlot_LeavesEveryOtherSlotAlone()
        {
            _rig.SeedOldSlot("saved");
            _rig.SeedOldSlot("other");
            var system = _rig.NewInstance();
            system.GetAllSlotMetadata();
            var otherSav = File.ReadAllBytes(_rig.SavPath("other"));
            var otherBak = File.ReadAllBytes(_rig.BakPath("other"));
            var otherWriteTime = File.GetLastWriteTimeUtc(_rig.SavPath("other"));

            system.SaveGameData("saved", SaveFolderRig.Data("saved", "fresh"));
            system.Shutdown();

            Assert.AreEqual("fresh", _rig.SlotNameOnDisk(_rig.SavPath("saved")));
            Assert.AreEqual("saved current", _rig.SlotNameOnDisk(_rig.BakPath("saved")));
            CollectionAssert.AreEqual(otherSav, File.ReadAllBytes(_rig.SavPath("other")));
            CollectionAssert.AreEqual(otherBak, File.ReadAllBytes(_rig.BakPath("other")));
            Assert.AreEqual(otherWriteTime, File.GetLastWriteTimeUtc(_rig.SavPath("other")));
        }

        [Test]
        public void ACompletedSave_IsNotWrittenAgainAtShutdown()
        {
            var system = _rig.NewInstance();
            system.SaveGameData("a", SaveFolderRig.Data("a"));
            SaveFolderRig.WaitForWrites(system, "a");
            var before = _rig.Snapshot();

            system.Shutdown();

            _rig.AssertUnchanged(before);
            Assert.IsFalse(File.Exists(_rig.BakPath("a")), "a second write would have rotated a .bak in");
        }

        [Test]
        public void AFailedBackgroundWrite_IsRetriedAtShutdown()
        {
#if UNITY_5_3_OR_NEWER
            LogAssert.ignoreFailingMessages = true;
#endif
            var blocker = _rig.SavPath("a") + ".tmp";
            Directory.CreateDirectory(blocker);
            var system = _rig.NewInstance();

            system.SaveGameData("a", SaveFolderRig.Data("a", "unsaved progress"));
            SaveFolderRig.WaitForWrites(system, "a");
            Assert.IsFalse(File.Exists(_rig.SavPath("a")), "the blocker should have failed the write");

            Directory.Delete(blocker);
            system.Shutdown();

            Assert.AreEqual("unsaved progress", _rig.SlotNameOnDisk(_rig.SavPath("a")));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AStaleCopyInASecondInstance_CannotOverwriteANewerSave(bool staleInstanceShutsDownLast)
        {
            _rig.SeedOldSlot("a");
            var saver = _rig.NewInstance();
            var menu = _rig.NewInstance();
            menu.GetAllSlotMetadata();

            saver.SaveGameData("a", SaveFolderRig.Data("a", "newer"));
            SaveFolderRig.WaitForWrites(saver, "a");

            (staleInstanceShutsDownLast ? saver : menu).Shutdown();
            (staleInstanceShutsDownLast ? menu : saver).Shutdown();

            Assert.AreEqual("newer", _rig.SlotNameOnDisk(_rig.SavPath("a")));
        }

        [Test]
        public void ApplyingAnotherSlotsData_DoesNotWriteItIntoTheLastSavedSlot()
        {
            var system = _rig.NewInstance();
            system.SaveGameData("a", SaveFolderRig.Data("a", "a's world"));
            SaveFolderRig.WaitForWrites(system, "a");

            system.ApplySaveData(SaveFolderRig.Data("b", "b's world"));
            system.Shutdown();

            Assert.AreEqual("a's world", _rig.SlotNameOnDisk(_rig.SavPath("a")));
        }
    }
}
