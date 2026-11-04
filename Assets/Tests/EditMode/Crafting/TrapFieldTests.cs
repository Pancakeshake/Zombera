// C6 trap proof: the four shipped defIds, one-shot/fuse table, the throttled noise payload mirror and the
// additive trap-field save shape. The real NoiseEvent mapping is asserted in the lab and in Unity only.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    public sealed class TrapFieldTests
    {
        [Test]
        public void CatalogMatchesThePlanTable()
        {
            AssertTrap(TrapCatalog.TincanAlarm, true, true, false);
            AssertTrap(TrapCatalog.Firecracker, true, false, true);
            AssertTrap(TrapCatalog.BottleNoisemaker, true, true, false);
            AssertTrap(TrapCatalog.Spike, false, true, false);
            Assert.That(TrapCatalog.IsTrap("weapon_katana"), Is.False);
        }

        [Test]
        public void NoisePlanCarriesTrapTypeAndTheTrapId()
        {
            TrapDefinition spike;
            Assert.That(TrapCatalog.TryGet(TrapCatalog.Spike, out spike), Is.True);
            var plan = TrapNoiseRules.PlanFor(spike, "trap:7", 1f, 2f, 3f);

            Assert.That(plan.NoiseTypeName, Is.EqualTo("Trap"));
            Assert.That(plan.Radius, Is.EqualTo(TrapTuning.SpikeNoiseRadius));
            Assert.That(plan.TrapId, Is.EqualTo("trap:7"));
            Assert.That(plan.X, Is.EqualTo(1f));
            Assert.That(plan.Y, Is.EqualTo(2f));
            Assert.That(plan.Z, Is.EqualTo(3f));
        }

        [Test]
        public void NoiseIsThrottledToAtLeastOneSecondPerSource()
        {
            Assert.That(TrapNoiseRules.CanPublish(0f, float.NegativeInfinity), Is.True);
            Assert.That(TrapNoiseRules.CanPublish(0.99f, 0f), Is.False);
            Assert.That(TrapNoiseRules.CanPublish(1f, 0f), Is.True);
            Assert.That(TrapNoiseRules.CanPublish(1.5f, 1f), Is.False);
        }

        [Test]
        public void TrapFieldRoundtripKeepsIdsAndNeverReusesAConsumedId()
        {
            var field = new TrapField();
            var first = field.Add(TrapCatalog.TincanAlarm, 1f, 2f, 3f, 45f);
            var second = field.Add(TrapCatalog.Spike, 4f, 5f, 6f, 90f);
            Assert.That(field.Count, Is.EqualTo(2));
            Assert.That(field.Remove(first.trapId), Is.True);

            var state = field.Capture();
            Assert.That(state.traps.Count, Is.EqualTo(1));
            Assert.That(state.traps[0].trapId, Is.EqualTo(second.trapId));

            var restored = new TrapField();
            restored.Load(state);
            Assert.That(restored.Count, Is.EqualTo(1));
            var third = restored.Add(TrapCatalog.Firecracker, 7f, 8f, 9f, 0f);
            Assert.That(third.trapId, Is.Not.EqualTo(first.trapId));
            Assert.That(third.trapId, Is.Not.EqualTo(second.trapId));
        }

        [Test]
        public void CraftingWorldStateCarriesTheTrapAndPropFieldsAdditively()
        {
            var state = new CraftingWorldState();
            Assert.That(state.traps, Is.Not.Null);
            Assert.That(state.traps.traps, Is.Not.Null);
            Assert.That(state.salvagedProps, Is.Not.Null);
            Assert.That(state.salvagedProps.props, Is.Not.Null);

            state.traps.traps.Add(new DeployedTrapState
            {
                trapId = "trap:1",
                defId = TrapCatalog.Spike,
                x = 1f,
                y = 0f,
                z = 2f,
                yaw = 30f
            });
            var field = new TrapField();
            field.Load(state.traps);
            Assert.That(field.Count, Is.EqualTo(1));
        }

        private static void AssertTrap(string defId, bool oneShot, bool trigger, bool fuse)
        {
            TrapDefinition definition;
            Assert.That(TrapCatalog.TryGet(defId, out definition), Is.True, defId);
            Assert.That(definition.OneShot, Is.EqualTo(oneShot), defId);
            Assert.That(definition.UsesTrigger, Is.EqualTo(trigger), defId);
            Assert.That(definition.UsesFuse, Is.EqualTo(fuse), defId);
            Assert.That(definition.DefId, Is.EqualTo(defId));
        }
    }
}
