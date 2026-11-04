// C6 trap noise bridge: one place that turns the pure TrapNoisePlan into the ONE NoiseEvent shape
// Stealth consumes, with the trap GameObject as Source so a lure stays anonymous.
using UnityEngine;
using Zombera.Core;
using Zombera.Crafting;

namespace Zombera.Inventory.Crafting
{
    public static class TrapNoisePublisher
    {
        /// <summary>Pure payload build; exposed so an EditMode test can assert the enum and Source.</summary>
        public static NoiseEvent Build(in TrapNoisePlan plan, GameObject source)
        {
            return new NoiseEvent
            {
                Position = new Vector3(plan.X, plan.Y, plan.Z),
                Radius = plan.Radius,
                NoiseType = NoiseType.Trap,
                Source = source
            };
        }

        public static void Publish(in TrapNoisePlan plan, GameObject source)
        {
            CoreEventBus.PublishGlobal(Build(plan, source));
        }
    }
}
