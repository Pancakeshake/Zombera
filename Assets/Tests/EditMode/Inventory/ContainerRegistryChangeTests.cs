using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class ContainerRegistryChangeTests
    {
        [Test]
        public void Changed_RaisesRegisteredUnregisteredDestroyedInOrder()
        {
            var registry = new ContainerRegistry();
            var changes = new List<ContainerRegistryChange>();
            registry.Changed += changes.Add;

            registry.Register(Record("first"));
            registry.Unregister("first");
            registry.Register(Record("second"));
            Assert.IsTrue(registry.Destroy("second", true));

            Assert.AreEqual(4, changes.Count);
            Assert.AreEqual(ContainerRegistryChangeKind.Registered, changes[0].Kind);
            Assert.AreEqual("first", changes[0].ContainerId);
            Assert.AreEqual(ContainerRegistryChangeKind.Unregistered, changes[1].Kind);
            Assert.AreEqual("first", changes[1].ContainerId);
            Assert.AreEqual(ContainerRegistryChangeKind.Registered, changes[2].Kind);
            Assert.AreEqual(ContainerRegistryChangeKind.Destroyed, changes[3].Kind);
            Assert.AreEqual("second", changes[3].ContainerId);
        }

        [Test]
        public void Changed_UnknownIdsRaiseNothing()
        {
            var registry = new ContainerRegistry();
            var count = 0;
            registry.Changed += _ => count++;

            registry.Unregister("missing");
            Assert.IsFalse(registry.Destroy("missing", true));

            Assert.AreEqual(0, count);
        }

        [Test]
        public void Changed_ThrowingHandlerCannotCorruptRegistryOrBlockOthers()
        {
            var registry = new ContainerRegistry();
            var seen = new List<ContainerRegistryChange>();
            registry.Changed += _ => throw new InvalidOperationException("handler boom");
            registry.Changed += seen.Add;

            Assert.DoesNotThrow(() => registry.Register(Record("first")));
            Assert.IsTrue(registry.TryGet("first", out _));
            Assert.AreEqual(1, seen.Count);

            Assert.DoesNotThrow(() => registry.Destroy("first", true));
            Assert.IsFalse(registry.TryGet("first", out _));
            Assert.AreEqual(2, seen.Count);
        }

        private static ContainerRecord Record(string id)
        {
            var catalog = ContainerFixtures.BuildCatalog();
            return ContainerFixtures.Record(
                id,
                ContainerKind.Crate,
                ItemOwner.None,
                50f,
                Array.Empty<string>(),
                catalog,
                new ItemInstanceIdAllocator(),
                0f,
                0f);
        }
    }
}
