// PopulationProxyGateTests.cs
// Scope: the single rule the T1 population proxy renderer asks before drawing a proxy - a null gate allows
// everything, a gate's answer is returned unchanged, the gate receives the PopulationProxy kind plus the exact
// person id and world position, and asking never calls Forget.
//
// The whole file is UNITY_EDITOR-guarded because tools/offline/popsim2d links every file in this folder into a
// plain .NET test project that does not compile Zombera.Visibility or Zombera.World.

#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using Zombera.Visibility;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    [TestFixture]
    public sealed class PopulationProxyGateTests
    {
        private sealed class FakeGate : IAgentVisualGate
        {
            public bool Result { get; set; }
            public AgentVisualKind LastKind { get; private set; }
            public int LastId { get; private set; }
            public Vector3 LastPos { get; private set; }
            public int IsVisibleCalls { get; private set; }
            public int ForgetCalls { get; private set; }

            public bool IsVisible(AgentVisualKind kind, int agentId, Vector3 worldPos)
            {
                LastKind = kind;
                LastId = agentId;
                LastPos = worldPos;
                IsVisibleCalls++;
                return Result;
            }

            public void Forget(AgentVisualKind kind, int agentId)
            {
                ForgetCalls++;
            }
        }

        [Test]
        public void NullGateAllowsEverything()
        {
            Assert.That(PopulationProxyGate.Allows(null, 123456, new Vector3(1.5f, -2.25f, 300f)), Is.True);
        }

        [Test]
        public void GateRefusingTheProxyHidesIt()
        {
            var gate = new FakeGate { Result = false };
            Assert.That(PopulationProxyGate.Allows(gate, 1, Vector3.zero), Is.False);
        }

        [Test]
        public void GateAllowingTheProxyLetsItDraw()
        {
            var gate = new FakeGate { Result = true };
            Assert.That(PopulationProxyGate.Allows(gate, 1, Vector3.zero), Is.True);
        }

        [Test]
        public void GateReceivesTheProxyKindIdAndPosition()
        {
            var gate = new FakeGate { Result = true };
            var position = new Vector3(1.5f, -2.25f, 300f);

            PopulationProxyGate.Allows(gate, 123456, position);

            Assert.That(gate.LastKind, Is.EqualTo(AgentVisualKind.PopulationProxy));
            Assert.That(gate.LastId, Is.EqualTo(123456));
            Assert.That(gate.LastPos, Is.EqualTo(position));
        }

        [Test]
        public void AllowsNeverCallsForget()
        {
            var gate = new FakeGate();

            gate.Result = false;
            PopulationProxyGate.Allows(gate, 1, Vector3.zero);
            PopulationProxyGate.Allows(gate, 2, Vector3.zero);
            gate.Result = true;
            PopulationProxyGate.Allows(gate, 3, Vector3.zero);
            PopulationProxyGate.Allows(gate, 4, Vector3.zero);

            Assert.That(gate.IsVisibleCalls, Is.EqualTo(4));
            Assert.That(gate.ForgetCalls, Is.EqualTo(0));
        }
    }
}
#endif
