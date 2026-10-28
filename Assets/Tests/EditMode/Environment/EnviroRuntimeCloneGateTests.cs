// EnviroRuntimeCloneGateTests.cs
// The runtime fog clones must run their lifecycle once per Enviro manager instance. These tests
// pin the Unity-free gate the backend uses so a 1000-tick same-id run cannot re-clone.

using NUnit.Framework;
using Zombera.World.Enviro;

namespace Zombera.Tests.EditMode.Environment
{
    public sealed class EnviroRuntimeCloneGateTests
    {
        [Test]
        public void NeedsCreate_IsTrueExactlyOnce_ForTheSameId()
        {
            var gate = new RuntimeCloneGate();
            var created = 0;

            for (var i = 0; i < 1000; i++)
            {
                if (gate.NeedsCreate(42))
                    created++;
            }

            Assert.AreEqual(1, created);
            Assert.IsTrue(gate.IsCurrent(42));
        }

        [Test]
        public void NeedsCreate_IsTrueAgain_AfterTheIdChanges()
        {
            var gate = new RuntimeCloneGate();
            var created = 0;
            for (var i = 0; i < 1000; i++)
            {
                if (gate.NeedsCreate(42))
                    created++;
            }

            Assert.IsTrue(gate.NeedsCreate(43), "first tick of a new manager must create");
            created++;
            for (var i = 0; i < 1000; i++)
            {
                if (gate.NeedsCreate(43))
                    created++;
            }

            Assert.AreEqual(2, created);
            Assert.IsFalse(gate.IsCurrent(42));
            Assert.IsTrue(gate.IsCurrent(43));
        }

        [Test]
        public void IsCurrent_OnlyMatchesTheMarkedId()
        {
            var gate = new RuntimeCloneGate();

            Assert.IsFalse(gate.IsCurrent(1), "a fresh gate has no current id");
            Assert.IsTrue(gate.NeedsCreate(1));
            Assert.IsTrue(gate.IsCurrent(1));
            Assert.IsFalse(gate.IsCurrent(2));
            Assert.IsTrue(gate.NeedsCreate(2));
            Assert.IsFalse(gate.IsCurrent(1));
            Assert.IsTrue(gate.IsCurrent(2));
        }

        [Test]
        public void Reset_RequiresOneMoreCreate()
        {
            var gate = new RuntimeCloneGate();
            Assert.IsTrue(gate.NeedsCreate(7));
            Assert.IsFalse(gate.NeedsCreate(7));

            gate.Reset();

            Assert.IsFalse(gate.IsCurrent(7));
            Assert.IsTrue(gate.NeedsCreate(7));
            Assert.IsFalse(gate.NeedsCreate(7));
        }
    }
}
