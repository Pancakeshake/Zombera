// RuntimeSaveId + RuntimeSaveRegistry: a spawned object gets a stable 32-char id, registering is keyed by
// that id, SetId moves the registration, and destroying the component removes it.
using System;
using NUnit.Framework;
using UnityEngine;
using Zombera.Systems;

namespace Zombera.Logic.WantedFactionSave
{
    [TestFixture]
    public sealed class RuntimeSaveIdTests
    {
        [SetUp]
        public void SetUp()
        {
            RuntimeSaveRegistry.Clear();
            Debug.Warnings.Clear();
        }

        [TearDown]
        public void TearDown() => RuntimeSaveRegistry.Clear();

        [Test]
        public void Awake_GeneratesAStableGuidAndRegistersTheComponent()
        {
            var component = NewComponent();

            PrivateAccess.Invoke(component, "Awake");

            Assert.AreEqual(32, component.Id.Length);
            Assert.IsTrue(Guid.TryParseExact(component.Id, "N", out _));
            Assert.AreSame(component, RuntimeSaveRegistry.Get(component.Id));
        }

        [Test]
        public void Awake_WithAnAuthoredId_KeepsIt()
        {
            var component = NewComponent();
            component.SetId("authored.id");

            PrivateAccess.Invoke(component, "Awake");

            Assert.AreEqual("authored.id", component.Id);
            Assert.AreSame(component, RuntimeSaveRegistry.Get("authored.id"));
        }

        [Test]
        public void Awake_OnTwoComponents_GeneratesDifferentIds()
        {
            var first = NewComponent();
            var second = NewComponent();

            PrivateAccess.Invoke(first, "Awake");
            PrivateAccess.Invoke(second, "Awake");

            Assert.AreNotEqual(first.Id, second.Id);
        }

        [Test]
        public void SetId_MovesTheRegistrationFromTheOldIdToTheNewOne()
        {
            var component = NewComponent();
            PrivateAccess.Invoke(component, "Awake");
            var oldId = component.Id;

            component.SetId("restored.id");

            Assert.AreEqual("restored.id", component.Id);
            Assert.IsNull(RuntimeSaveRegistry.Get(oldId));
            Assert.AreSame(component, RuntimeSaveRegistry.Get("restored.id"));
        }

        [Test]
        public void OnDestroy_UnregistersTheComponent()
        {
            var component = NewComponent();
            PrivateAccess.Invoke(component, "Awake");
            var id = component.Id;

            PrivateAccess.Invoke(component, "OnDestroy");

            Assert.IsNull(RuntimeSaveRegistry.Get(id));
        }

        [Test]
        public void DuplicateId_LastRegistrationWinsAndWarns()
        {
            var first = NewComponent();
            var second = NewComponent();

            first.SetId("duplicate.id");
            second.SetId("duplicate.id");

            Assert.AreSame(second, RuntimeSaveRegistry.Get("duplicate.id"));
            Assert.IsTrue(Debug.Warnings.Exists(w => w.Contains("Duplicate ID")));
        }

        [Test]
        public void Registry_NullOrEmptyLookupsAreNull()
        {
            Assert.IsNull(RuntimeSaveRegistry.Get(null));
            Assert.IsNull(RuntimeSaveRegistry.Get(string.Empty));
            Assert.IsNull(RuntimeSaveRegistry.Get("   "));
        }

        [Test]
        public void Registry_ClearRemovesEveryRegistration()
        {
            var component = NewComponent();
            PrivateAccess.Invoke(component, "Awake");
            var id = component.Id;

            RuntimeSaveRegistry.Clear();

            Assert.IsNull(RuntimeSaveRegistry.Get(id));
        }

        private static RuntimeSaveId NewComponent() => new GameObject("runtime-save-id").AddComponent<RuntimeSaveId>();
    }
}
