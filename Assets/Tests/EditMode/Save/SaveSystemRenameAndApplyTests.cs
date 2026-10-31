using System.IO;
using NUnit.Framework;

namespace Zombera.Tests.Save
{
    /// <summary>Rename used to lean on the shutdown flush to persist its metadata; it now writes it itself.</summary>
    public sealed class SaveSystemRenameAndApplyTests
    {
        private SaveFolderRig _rig;

        [SetUp]
        public void SetUp() => _rig = new SaveFolderRig();

        [TearDown]
        public void TearDown() => _rig.Dispose();

        [Test]
        public void Rename_PersistsTheNewName_AndKeepsTheOlderBackup()
        {
            _rig.SeedOldSlot("a");
            var system = _rig.NewInstance();
            system.GetAllSlotMetadata();

            system.RenameSave("a", "b");
            system.Shutdown();

            Assert.IsFalse(File.Exists(_rig.SavPath("a")));
            Assert.IsFalse(File.Exists(_rig.BakPath("a")));
            Assert.AreEqual("b", _rig.SlotNameOnDisk(_rig.SavPath("b")));
            Assert.AreEqual("a previous", _rig.SlotNameOnDisk(_rig.BakPath("b")));

            var reopened = _rig.NewInstance();
            Assert.IsTrue(reopened.TryLoadGameData("b", out var loaded));
            Assert.AreEqual("b", loaded.metadata.slotId);
        }

        [Test]
        public void Rename_WithoutAListRefresh_StillWorks()
        {
            _rig.SeedOldSlot("a");
            var system = _rig.NewInstance();

            system.RenameSave("a", "b");

            Assert.IsTrue(File.Exists(_rig.SavPath("b")));
            Assert.IsFalse(File.Exists(_rig.SavPath("a")));
        }

        [Test]
        public void Rename_FromAStaleInstance_KeepsTheNewestSave()
        {
            _rig.SeedOldSlot("a");
            var saver = _rig.NewInstance();
            var menu = _rig.NewInstance();
            menu.GetAllSlotMetadata();
            saver.SaveGameData("a", SaveFolderRig.Data("a", "x", 99f));
            SaveFolderRig.WaitForWrites(saver, "a");

            menu.RenameSave("a", "b");
            saver.Shutdown();
            menu.Shutdown();

            var reopened = _rig.NewInstance();
            Assert.IsTrue(reopened.TryLoadGameData("b", out var loaded));
            Assert.AreEqual(99f, loaded.metadata.playTimeSeconds);
            Assert.IsFalse(File.Exists(_rig.SavPath("a")), "the old slot must not be flushed back");
        }

        [Test]
        public void Rename_OntoAnExistingSlot_ChangesNothing()
        {
            _rig.SeedOldSlot("a");
            _rig.SeedOldSlot("b");
            var before = _rig.Snapshot();
            var system = _rig.NewInstance();
#if UNITY_5_3_OR_NEWER
            UnityEngine.TestTools.LogAssert.Expect(
                UnityEngine.LogType.Error,
                new System.Text.RegularExpressions.Regex("already exists"));
#endif

            system.RenameSave("a", "b");
            system.Shutdown();

            _rig.AssertUnchanged(before);
        }

#if !SAVE_BASELINE_RUN
        [Test]
        public void ApplySaveData_ForANamedSlot_DoesNotTouchTheLastSavedSlotsCache()
        {
            _rig.SeedOldSlot("b");
            var system = _rig.NewInstance();
            system.SaveGameData("a", SaveFolderRig.Data("a", "a's world"));
            SaveFolderRig.WaitForWrites(system, "a");

            Assert.IsTrue(system.TryLoadGameData("b", out var loaded));
            system.ApplySaveData("b", loaded);

            Assert.IsTrue(system.TryLoadGameData("a", out var stillA));
            Assert.AreEqual("a's world", stillA.metadata.slotName);
        }
#endif
    }
}
