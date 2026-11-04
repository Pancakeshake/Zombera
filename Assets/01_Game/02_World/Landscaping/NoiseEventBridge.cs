// Landscape noise -> CoreEventBus. Switch to NoiseType.Work when that shared
// append lands; until then Generic is the agreed placeholder (only radius matters).
using UnityEngine;
using Zombera.Core;
using Zombera.Landscaping;

namespace Zombera.World.Landscaping
{
    public sealed class NoiseEventBridge : ILandscapeNoisePort
    {
        private readonly GameObject _source;

        public NoiseEventBridge(GameObject source = null)
        {
            _source = source;
        }

        public void Emit(float x, float y, float z, float radius, long workerId)
        {
            CoreEventBus.PublishGlobal(new NoiseEvent
            {
                Position = new Vector3(x, y, z),
                Radius = radius,
                NoiseType = NoiseType.Generic,
                Source = _source,
            });
        }
    }
}
