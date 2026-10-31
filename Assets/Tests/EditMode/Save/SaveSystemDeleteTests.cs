using System.IO;
using NUnit.Framework;

namespace Zombera.Tests.Save
{
    /// <summary>A deleted slot stays deleted, whichever SaveSystem instance deleted it.</summary>
    public sealed class SaveSystemDeleteTests
    {
        private SaveFolderRig _rig;

        [SetUp]
        public void SetUp() => _rig = new SaveFolderRig();

        [TearDown]
        public void TearDown() => _rig.Dispose();

        private void AssertSlotGone(string slotId)
        {
            Assert.IsFalse(File.Exists(_rig.SavPath(slotId)), slotId + ".sav came back");
            Assert.IsFalse(File.Exists(_rig.BakPath(slotId)), slotId + ".sav.bak came back");
        }

        [Test]
        public void DeleteOnTheSavingInstance_StaysGoneAfterShutdown()
        {
            var system = _rig.NewInstance();
            system.SaveGameData("a", SaveFolderRig.Data("a"));
            SaveFolderRig.WaitForWrites(system, "a");

            system.DeleteSave("a");
            system.Shutdown();

            AssertSlotGone("a");
        }

        /// <summary>
        ///     The 2026-10-31 fault: SaveManager saves through one instance, the caller deletes through
        ///     FindFirstObjectByType, which can return the other one. Boot.unity carries both.
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void DeleteOnASecondInstance_StaysGoneAfterShutdown(bool saverShutsDownFirst)
        {
            _rig.SeedOldSlot("other");
            var saver = _rig.NewInstance();
            var deleter = _rig.NewInstance();
            saver.SaveGameData("probe", SaveFolderRig.Data("probe"));
            SaveFolderRig.WaitForWrites(saver, "probe");
            Assert.IsTrue(saver.TryLoadGameData("probe", out _));

            deleter.DeleteSave("probe");
            AssertSlotGone("probe");
            deleter.GetAllSlotMetadata();

            (saverShutsDownFirst ? saver : deleter).Shutdown();
            (saverShutsDownFirst ? deleter : saver).Shutdown();

            AssertSlotGone("probe");
        }

        [Test]
        public void DeleteOnASecondInstance_RemovesTheSlotFromTheSavingInstanceToo()
        {
            var saver = _rig.NewInstance();
            var deleter = _rig.NewInstance();
            saver.SaveGameData("probe", SaveFolderRig.Data("probe"));
            SaveFolderRig.WaitForWrites(saver, "probe");

            deleter.DeleteSave("probe");

            Assert.IsFalse(saver.TryLoadGameData("probe", out _));
            CollectionAssert.DoesNotContain(saver.GetAvailableSlotIds(), "probe");

            saver.SaveGameData("kept", SaveFolderRig.Data("kept"));
            SaveFolderRig.WaitForWrites(saver, "kept");
            StringAssert.DoesNotContain("probe", File.ReadAllText(Path.Combine(_rig.Folder, "index.json")));
        }

        [Test]
        public void DeleteWhileASaveIsInFlight_StaysGone()
        {
            var saver = _rig.NewInstance();
            var deleter = _rig.NewInstance();

            for (var i = 0; i < 25; i++)
            {
                var slotId = "slot" + i;
                saver.SaveGameData(slotId, SaveFolderRig.Data(slotId));
                deleter.DeleteSave(slotId);
            }

            saver.Shutdown();
            deleter.Shutdown();

            for (var i = 0; i < 25; i++)
                AssertSlotGone("slot" + i);
        }

        [Test]
        public void ApplySaveData_WithAStaleCurrentSlot_CannotBringADeletedSlotBack()
        {
            var system = _rig.NewInstance();
            system.SaveGameData("a", SaveFolderRig.Data("a"));
            SaveFolderRig.WaitForWrites(system, "a");
            system.DeleteSave("a");

            system.ApplySaveData(SaveFolderRig.Data("a"));

            CollectionAssert.DoesNotContain(system.GetAvailableSlotIds(), "a");
            system.Shutdown();
            AssertSlotGone("a");
        }

        [Test]
        public void LoadGame_OfADeletedSlot_DoesNotCreateAnEmptySave()
        {
            var system = _rig.NewInstance();
            system.SaveGameData("a", SaveFolderRig.Data("a"));
            SaveFolderRig.WaitForWrites(system, "a");
            system.DeleteSave("a");

            system.LoadGame("a");
            system.Shutdown();

            AssertSlotGone("a");
        }

#if !SAVE_BASELINE_RUN
        [Test]
        public void DeleteOnASecondInstance_RaisesSlotRemovedOnTheSavingInstance()
        {
            var saver = _rig.NewInstance();
            var deleter = _rig.NewInstance();
            string removed = null;
            saver.SlotRemoved += slotId => removed = slotId;

            deleter.DeleteSave("a");

            Assert.AreEqual("a", removed);
        }

        [Test]
        public void RenameOnASecondInstance_RaisesSlotRemovedForTheOldName()
        {
            _rig.SeedOldSlot("a");
            var saver = _rig.NewInstance();
            var renamer = _rig.NewInstance();
            string removed = null;
            saver.SlotRemoved += slotId => removed = slotId;

            renamer.RenameSave("a", "b");

            Assert.AreEqual("a", removed);
        }
#endif

        [Test]
        public void SavingAgainAfterDelete_CreatesTheSlot()
        {
            var system = _rig.NewInstance();
            system.SaveGameData("a", SaveFolderRig.Data("a", "first"));
            SaveFolderRig.WaitForWrites(system, "a");
            system.DeleteSave("a");

            system.SaveGameData("a", SaveFolderRig.Data("a", "second"));
            system.Shutdown();

            Assert.AreEqual("second", _rig.SlotNameOnDisk(_rig.SavPath("a")));
        }
    }
}
