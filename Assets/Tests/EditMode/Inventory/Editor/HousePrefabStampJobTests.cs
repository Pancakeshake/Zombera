using NUnit.Framework;
using UnityEngine;
using Zombera.Editor;
using Zombera.Inventory;
using Zombera.Props;

namespace Zombera.Tests.Inventory
{
    /// <summary>
    ///     The home-prefab stamp job's per-prop half: the container component is added once and only for a
    ///     kind the table maps, and storage-looking names that did not map are reported.
    /// </summary>
    public sealed class HousePrefabStampJobTests
    {
        private GameObject _prop;

        [SetUp]
        public void SetUp()
        {
            _prop = new GameObject("Wardrobe_194x89x254");
        }

        [TearDown]
        public void TearDown()
        {
            if (_prop != null) Object.DestroyImmediate(_prop);
        }

        [Test]
        public void EnsureContainerOn_AddsOneComponent_AndTheSecondCallIsANoOp()
        {
            _prop.AddComponent<HousePropTag>().Configure(
                12, 0, "Bedroom", HousePropRole.Storage, "Wardrobe", 0f);

            Assert.IsTrue(HousePrefabStampJob.EnsureContainerOn(_prop, out var kind));
            Assert.AreEqual(ContainerKind.Wardrobe, kind);
            Assert.AreEqual(1, _prop.GetComponents<ContainerBehaviour>().Length);

            Assert.IsTrue(HousePrefabStampJob.EnsureContainerOn(_prop, out kind));
            Assert.AreEqual(1, _prop.GetComponents<ContainerBehaviour>().Length,
                "a second stamp added a duplicate container component");
        }

        [Test]
        public void EnsureContainerOn_LeavesANonContainerPropAlone()
        {
            _prop.AddComponent<HousePropTag>().Configure(
                4, 0, "Bedroom", HousePropRole.Sleeping, string.Empty, 0f);

            Assert.IsFalse(HousePrefabStampJob.EnsureContainerOn(_prop, out var kind));
            Assert.AreEqual(ContainerKind.None, kind);
            Assert.AreEqual(0, _prop.GetComponents<ContainerBehaviour>().Length);
        }

        [Test]
        public void LooksLikeStorage_FlagsUnmappedStorageFurnitureOnly()
        {
            Assert.IsTrue(HousePrefabStampJob.LooksLikeStorage("DrawerUnit_120x60"));
            Assert.IsTrue(HousePrefabStampJob.LooksLikeStorage("Old_Cupboard_Kitchen"));
            Assert.IsFalse(HousePrefabStampJob.LooksLikeStorage("Bed_Test"));
            Assert.IsFalse(HousePrefabStampJob.LooksLikeStorage(null));
        }
    }
}
