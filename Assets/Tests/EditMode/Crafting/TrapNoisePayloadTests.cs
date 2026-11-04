// C6 Unity-only payload proof: the pure plan's type name is the real NoiseType member, and the runtime
// factory puts the trap GameObject in Source. Excluded from the offline host (no Unity types there).
#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using Zombera.Core;
using Zombera.Crafting;
using Zombera.Inventory.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    public sealed class TrapNoisePayloadTests
    {
        [Test]
        public void PlanTypeNameMatchesTheNoiseEnum()
        {
            Assert.That(TrapCatalog.TrapNoiseTypeName, Is.EqualTo(NoiseType.Trap.ToString()));
        }

        [Test]
        public void PayloadCarriesTrapRadiusAndTheTrapSource()
        {
            TrapDefinition spike;
            Assert.That(TrapCatalog.TryGet(TrapCatalog.Spike, out spike), Is.True);
            var plan = TrapNoiseRules.PlanFor(spike, "trap:3", 4f, 5f, 6f);
            var source = new GameObject("TrapTestSource");
            try
            {
                var payload = TrapNoisePublisher.Build(plan, source);
                Assert.That(payload.NoiseType, Is.EqualTo(NoiseType.Trap));
                Assert.That(payload.Radius, Is.EqualTo(TrapTuning.SpikeNoiseRadius));
                Assert.That(payload.Position, Is.EqualTo(new Vector3(4f, 5f, 6f)));
                Assert.That(payload.Source, Is.SameAs(source));
            }
            finally
            {
                Object.DestroyImmediate(source);
            }
        }
    }
}
#endif
