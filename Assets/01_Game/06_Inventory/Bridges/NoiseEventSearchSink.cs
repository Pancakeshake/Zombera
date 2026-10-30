using UnityEngine;
using Zombera.Core;

namespace Zombera.Inventory.Bridges
{
    /// <summary>
    /// Publishes a searching unit's noise on the existing <see cref="CoreEventBus" /> as a
    /// <see cref="NoiseEvent" />. The core already limits the cadence to one event per second
    /// (<see cref="ContainerSearchTuning.NoiseIntervalSeconds" />), so this sink does not re-throttle.
    /// NoiseManager is deliberately not used (Stealth owns hearing through PerceptionService).
    /// </summary>
    public sealed class NoiseEventSearchSink : ISearchNoiseSink
    {
        public void Publish(WorldPoint p, float radiusM, object source)
        {
            CoreEventBus.PublishGlobal(new NoiseEvent
            {
                Position = new Vector3(p.X, p.Y, p.Z),
                Radius = radiusM,
                NoiseType = NoiseType.Generic,
                Source = InventoryActorResolver.ResolveGameObject(source)
            });
        }
    }
}
