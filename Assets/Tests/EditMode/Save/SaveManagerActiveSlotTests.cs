// Unity only: SaveManager pulls in most of the game, so the offline harness compiles this out.
#if UNITY_5_3_OR_NEWER
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.Core;
using Zombera.Systems;

namespace Zombera.Tests.Save
{
    /// <summary>Autosave targets ActiveSlotId, so removing that slot must clear it or autosave recreates the slot.</summary>
    public sealed class SaveManagerActiveSlotTests
    {
        private SaveFolderRig _rig;
        private GameObject _host;
        private SaveManager _manager;
        private SaveSystem _system;

        [SetUp]
        public void SetUp()
        {
            _rig = new SaveFolderRig();
            _system = _rig.NewInstance();
            _host = new GameObject("SaveManagerActiveSlotTests") { hideFlags = HideFlags.HideAndDontSave };
            _manager = _host.AddComponent<SaveManager>();

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(SaveManager).GetField("saveSystem", flags).SetValue(_manager, _system);
            typeof(SaveManager).GetMethod("SubscribeToSlotRemoval", flags).Invoke(_manager, null);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_host);
            _rig.Dispose();
        }

        [Test]
        public void DeletingTheActiveSlot_ClearsIt_EvenThroughASecondInstance()
        {
            _manager.SetActiveSlot("a");

            _rig.NewInstance().DeleteSave("a");

            Assert.IsNull(_manager.ActiveSlotId);
        }

        [Test]
        public void RenamingTheActiveSlot_ClearsIt()
        {
            _rig.SeedOldSlot("a");
            _manager.SetActiveSlot("a");

            _system.RenameSave("a", "b");

            Assert.IsNull(_manager.ActiveSlotId);
        }

        [Test]
        public void DeletingAnotherSlot_KeepsTheActiveSlot()
        {
            _manager.SetActiveSlot("a");

            _system.DeleteSave("other");

            Assert.AreEqual("a", _manager.ActiveSlotId);
        }
    }
}
#endif
