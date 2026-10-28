using System.Collections.Generic;
using UnityEngine;
using Zombera.AI;
using Zombera.Systems;

namespace Zombera.Audio
{
    /// <summary>
    ///     One shared active-zombie snapshot per frame. Both trackers poll at different rates, so without this
    ///     cache a 20 Hz footstep poll and a 4 Hz vocal poll would each copy the registry. The list is reused;
    ///     callers must not hold it across frames.
    /// </summary>
    public static class SfxZombieQuery
    {
        private const int InitialCapacity = 320;

        private static readonly List<ZombieController> Zombies = new(InitialCapacity);
        private static int _cachedFrame = -1;

        public static List<ZombieController> Get()
        {
            var frame = Time.frameCount;
            if (frame == _cachedFrame) return Zombies;
            _cachedFrame = frame;
            Zombies.Clear();
            var manager = ZombieManager.Instance;
            if (manager != null) manager.GetActiveZombies(Zombies);
            return Zombies;
        }

        /// <summary>Drops the frame cache; EditMode tests and session resets call this.</summary>
        public static void Reset()
        {
            _cachedFrame = -1;
            Zombies.Clear();
        }
    }
}
